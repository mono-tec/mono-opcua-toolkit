using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Opc.Ua;
using MonoTec.OpcUa.Client;
using PcStatusMonitor;

string[] masterValues = Enumerable.Repeat("ABCDE", 1000).ToArray();
masterValues[999] = string.Empty;
var masterWrite = new OpcUaWriteRequest("i=1003", masterValues.AsSpan());
masterValues[0] = "XXXXX";
Check(masterWrite.Value.TypeInfo.BuiltInType == BuiltInType.String &&
    masterWrite.Value.TypeInfo.ValueRank == 1 &&
    masterWrite.Value.GetStringArray().Count == 1000 &&
    masterWrite.Value.GetStringArray()[0] == "ABCDE" &&
    masterWrite.Value.GetStringArray()[999] == string.Empty,
    "String[1000] write uses a one-dimensional owned snapshot");

using JsonDocument json = JsonDocument.Parse("{}");
MonitorItem Item(int bit, bool enabled = true, string type = "test") => new(type, bit, enabled, json.RootElement);
IPcStatusProbe[] probes = [new FakeProbe()];
Check(MonitorConfiguration.Bind([Item(15)], probes).Length == 1, "bit 15 is valid");
Expect<ArgumentException>(() => MonitorConfiguration.Bind([Item(0), Item(0, false)], probes));
Expect<ArgumentException>(() => MonitorConfiguration.Bind([Item(16)], probes));
Expect<ArgumentException>(() => MonitorConfiguration.Bind([Item(0, type: "unknown")], probes));
Expect<ArgumentException>(() => MonitorConfiguration.Bind(Enumerable.Range(0, 17).Select(bit => Item(bit)).ToArray(), probes));
Expect<JsonException>(() => JsonSerializer.Deserialize<MonitorItem>("""{"Type":"test","Bit":0,"Settings":{}}""", AppSettings.JsonOptions));

StatusWords words = await StatusWords.MeasureAsync([
    new MonitorPlan(0, true, () => new(ProbeState.On)),
    new MonitorPlan(1, true, () => throw new IOException()),
    new MonitorPlan(2, true, () => new(ProbeState.Off)),
    new MonitorPlan(3, false, () => throw new InvalidOperationException()),
    new MonitorPlan(15, true, () => new(ProbeState.On))
], (_, _) => { }, TimeSpan.FromSeconds(1), CancellationToken.None);
Check(words == new StatusWords(0x8001, 0x8007, 0x0002), "bit aggregation and failure isolation");
using var releaseProbe = new ManualResetEventSlim();
using var completedProbe = new ManualResetEventSlim();
try
{
    StatusWords timed = await StatusWords.MeasureAsync([
        new MonitorPlan(0, true, () => { releaseProbe.Wait(); completedProbe.Set(); return new(ProbeState.On); }),
        new MonitorPlan(1, true, () => new(ProbeState.On))
    ], (_, _) => { }, TimeSpan.FromMilliseconds(100), CancellationToken.None);
    Check(timed == new StatusWords(2, 3, 1), "monitor timeout preserves subsequent checks");
}
finally { releaseProbe.Set(); completedProbe.Wait(TimeSpan.FromSeconds(2)); }
Check(DriveMonitor.FromVolumeError(21).State == ProbeState.Off, "drive not ready is off");
Check(DriveMonitor.FromVolumeError(5).State == ProbeState.Error, "drive access denied is error");


using (var badDrive = JsonDocument.Parse("""{"DriveLetter":"E:"}"""))
{
    Expect<ArgumentException>(() => new DriveMonitor().Configure(badDrive.RootElement));
}

string testLogs = Path.Combine(Path.GetTempPath(), "MonoTec.PcStatusChecks", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(testLogs);
try
{
    string wizardDirectory = Path.Combine(testLogs, "logs \u65e5\u672c\u8a9e");
    string loggingFile = Path.Combine(testLogs, PcStatusLog.SettingsFileName);
    Check(PcStatusLog.ReadSettings(loggingFile) is null, "logging falls back when the installer file is absent");
    File.WriteAllText(loggingFile, JsonSerializer.Serialize(new PcStatusLogSettings(wizardDirectory, 15)));
    Check(PcStatusLog.ReadSettings(loggingFile) == new PcStatusLogSettings(wizardDirectory, 15),
        "installer log folder and retention settings take precedence");
    File.WriteAllText(loggingFile, JsonSerializer.Serialize(new PcStatusLogSettings(wizardDirectory, 0)));
    Expect<ArgumentException>(() => PcStatusLog.ReadSettings(loggingFile));
    File.WriteAllText(loggingFile, JsonSerializer.Serialize(new PcStatusLogSettings("relative", 30)));
    Expect<ArgumentException>(() => PcStatusLog.ReadSettings(loggingFile));
    Check(PcStatusLog.DefaultDirectory == Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "mono-tec", "PcStatusMonitor", "logs"),
        "default logs are under the PC Status Monitor ProgramData directory");
    DateTime day = DateTime.Now.Date;
    string expired = Path.Combine(testLogs, FormattableString.Invariant($"pc-status-{day.AddDays(-40):yyyyMMdd}.log"));
    string recent = Path.Combine(testLogs, FormattableString.Invariant($"pc-status-{day.AddDays(-5):yyyyMMdd}.log"));
    File.WriteAllText(expired, "expired");
    File.WriteAllText(recent, "recent");
    using (var logger = PcStatusLog.Create(testLogs, PcStatusLog.DefaultRetentionDays))
    {
        logger.Information("PC status log check.");
    }
    Check(Directory.EnumerateFiles(testLogs, "pc-status-*.log").Any(file =>
        File.ReadAllText(file).Contains("PC status log check.", StringComparison.Ordinal)), "daily log receives events");
    Check(File.Exists(recent) && !File.Exists(expired), "logs beyond 30 days are removed");
}
finally
{
    Directory.Delete(testLogs, recursive: true);
}

DateTimeField[] layout = ClockLayout.Bind(["Hour", "Year", "Month", "Day", "Minute", "Second", "Millisecond", "MondayOne"]);
ushort[] time = LocalClockWords.Encode(new DateTimeOffset(2026, 12, 27, 1, 2, 3, 456, TimeSpan.FromHours(9)), layout);
Check(time.SequenceEqual(new ushort[] { 1, 2026, 12, 27, 2, 3, 456, 7 }), "local fields and configured order");
Expect<ArgumentException>(() => ClockLayout.Bind(["Year"]));
Expect<ArgumentException>(() => ClockLayout.Bind(["0", "Month", "Day", "Hour", "Minute", "Second", "Millisecond", "Zero"]));

var hostServices = new ServiceCollection();
HostPlugins.Register(hostServices);
hostServices.AddSingleton<IPcStatusProbe, FakeProbe>();
using (var hostProvider = hostServices.BuildServiceProvider())
{
    var checks = hostProvider.GetServices<IPcStatusProbe>().Select(probe => probe.Type).ToArray();
    Check(checks.SequenceEqual(["WindowsServiceMonitor", "DriveMonitor", "test"]), "Host registers built-in and custom probe plugins through DI");
    var payload = await PcStatusPayload.CollectAsync(hostProvider.GetRequiredService<IPcTimePlugin>(),
        hostProvider.GetRequiredService<IPcStatusPlugin>(), layout, [Item(15)], (_, _) => { }, default);
    Check(payload.DateTime.Length == 8 && payload.Words == new StatusWords(0, 0x8000, 0),
        "Run Once gathers the registered time and status plugins into one payload");
}

string mutexName = $"PcStatusChecks-{Guid.NewGuid():N}";
using (var ownMutex = new Mutex(true, mutexName))
{
    int competing = -1;
    var competitor = new Thread(() => competing = RunOnceMutex.Run(mutexName, () => 0, () => 3));
    competitor.Start();
    Check(competitor.Join(TimeSpan.FromSeconds(5)), "competing mutex check completes");
    Check(competing == 3, "Run Once mutex rejects another thread while held");
    ownMutex.ReleaseMutex();
}
Check(RunOnceMutex.Run(mutexName, () => 7, () => 3) == 7, "Run Once releases mutex for the next execution");

if (OperatingSystem.IsWindows())
{
    using var missingServiceSettings = JsonDocument.Parse("""{"ServiceName":"MonoTec_NotInstalled_2E84B8F7"}""");
    Check(new WindowsServiceMonitor().Configure(missingServiceSettings.RootElement)().State == ProbeState.Error,
        "unknown Windows service is a monitor error");
    string? root = Path.GetPathRoot(AppContext.BaseDirectory);
    if (root is { Length: 3 } && root[1] == ':')
    {
        using var presentDrive = JsonDocument.Parse(JsonSerializer.Serialize(new { DriveLetter = root[..1] }));
        Check(new DriveMonitor().Configure(presentDrive.RootElement)().State == ProbeState.On,
            "the test application's Windows drive is available");
    }
}

foreach (bool current in new[] { true, false })
{
    var transport = new FakeTransport { Heartbeat = current };
    var reported = new List<(string Operation, OpcUaStatus Status)>();
    await Delivery.SendAsync(transport, time, words, CancellationToken.None,
        (operation, status) => reported.Add((operation, status)));
    Check(reported.Select(item => item.Operation).SequenceEqual(new[]
    {
        "Write auPcDateTime", "Write uPcStatus", "Write uPcStatusEnable", "Write uPcStatusError",
        "Read bPcHeartbeat", "Write bPcHeartbeat"
    }) && reported.All(item => item.Status.IsGood), "per-node OPC UA statuses are reported");
    Check(transport.Calls.SequenceEqual(new[] { "payload", "read", "write" }) && transport.Written == !current,
        "payload then read then opposite heartbeat");
}

foreach (var invalid in new[] { new OpcUaStatus(0x80000000), new OpcUaStatus(0x40000000) })
{
    for (int index = 0; index < 4; index++)
    {
        var partial = new FakeTransport();
        partial.Statuses[index] = invalid;
        await ExpectDeliveryFailure(partial);
        Check(partial.Calls.SequenceEqual(new[] { "payload" }), "partial payload leaves heartbeat alone");
    }
}

var badRead = new FakeTransport { ReadStatus = new(0x80000000) };
await ExpectDeliveryFailure(badRead);
Check(badRead.Calls.SequenceEqual(new[] { "payload", "read" }), "bad heartbeat read is not written");
var wrongType = new FakeTransport { Heartbeat = (ushort)1 };
await ExpectDeliveryFailure(wrongType);
Check(wrongType.Calls.SequenceEqual(new[] { "payload", "read" }), "non-Boolean heartbeat is not written");
var rejected = new FakeTransport { WriteStatus = new(0x80000000) };
await ExpectDeliveryFailure(rejected);
Check(rejected.Calls.Count(call => call == "write") == 1, "rejected heartbeat is not retried");
var lostReply = new FakeTransport { LoseWriteReply = true };
await ExpectDeliveryFailure(lostReply);
Check(lostReply.Calls.Count(call => call == "write") == 1, "unknown heartbeat outcome is not retried");
var incompleteResponse = new FakeTransport { Statuses = new OpcUaStatus[3] };
await ExpectDeliveryFailure(incompleteResponse);
Check(incompleteResponse.Calls.SequenceEqual(new[] { "payload" }), "incomplete payload response leaves heartbeat alone");

var encryptedUser = new OpcUaConnectionOptions
{
    EndpointUrl = "opc.tcp://localhost:4840",
    SecurityMode = "SignAndEncrypt",
    SecurityPolicy = "Basic256Sha256",
    AuthenticationMode = "UserName",
    UserName = "test-user",
    Password = "test-password-marker"
};
Uri discoveryUri = encryptedUser.Validate();
var none = Advertised(MessageSecurityMode.None, SecurityPolicies.None, UserTokenType.Anonymous);
var anonymous = Advertised(MessageSecurityMode.SignAndEncrypt, SecurityPolicies.Basic256Sha256, UserTokenType.Anonymous);
var wrongPolicy = Advertised(MessageSecurityMode.SignAndEncrypt, SecurityPolicies.Aes128_Sha256_RsaOaep, UserTokenType.UserName);
var wrongMode = Advertised(MessageSecurityMode.Sign, SecurityPolicies.Basic256Sha256, UserTokenType.UserName);
var encrypted = Advertised(MessageSecurityMode.SignAndEncrypt, SecurityPolicies.Basic256Sha256, UserTokenType.Anonymous, UserTokenType.UserName);
var config = new EndpointConfiguration();
Expect<OpcUaEndpointSelectionException>(() => OpcUaEndpointSelection.Select(
    new[] { none, anonymous, wrongPolicy, wrongMode }, discoveryUri, encryptedUser, config));
ConfiguredEndpoint selected = OpcUaEndpointSelection.Select(
    new[] { none, anonymous, wrongPolicy, wrongMode, encrypted }, discoveryUri, encryptedUser, config);
Check(selected.SelectedUserTokenPolicy?.TokenType == UserTokenType.UserName &&
    selected.SelectedUserTokenPolicyIndex == 1 && !selected.UpdateBeforeConnect,
    "exact encrypted username endpoint selected without a second endpoint selection");
Check(selected.Description.EndpointUrl == "opc.tcp://localhost:4840/plc" &&
    encrypted.EndpointUrl == "opc.tcp://advertised.example:4841/plc", "discovery address normalization leaves server metadata unchanged");
ConfiguredEndpoint anonymousMatch = OpcUaEndpointSelection.Select(
    new[] { none, anonymous }, discoveryUri, encryptedUser with { AuthenticationMode = "Anonymous" }, config);
Check(anonymousMatch.SelectedUserTokenPolicy?.TokenType == UserTokenType.Anonymous, "encrypted anonymous endpoint selected");
var advertisedLogs = new List<string>();
var urlWithCredentials = Advertised(MessageSecurityMode.None, SecurityPolicies.None, UserTokenType.Anonymous);
urlWithCredentials.EndpointUrl = "opc.tcp://other:test-password-marker@localhost:4840/plc";
OpcUaEndpointSelection.Report(new[] { urlWithCredentials, anonymous, encrypted }, advertisedLogs.Add);
Check(advertisedLogs.Count == 3 &&
    advertisedLogs.Any(line => line.Contains("SignAndEncrypt | Basic256Sha256 | Anonymous, UserName", StringComparison.Ordinal)) &&
    advertisedLogs.All(line => !line.Contains(encryptedUser.Password!, StringComparison.Ordinal)),
    "discovery list includes mismatches and excludes credentials");

string testPki = Path.Combine(Path.GetTempPath(), "MonoTec.PcStatusChecks", Guid.NewGuid().ToString("N"));
try
{
    var first = await LoadCertificateFilesAsync(testPki, encryptedUser);
    var second = await LoadCertificateFilesAsync(testPki, encryptedUser);
    Check(first.Length > 0 && first.SequenceEqual(second), "certificate generated and reused across service providers");
}
finally
{
    if (Directory.Exists(testPki))
        Directory.Delete(testPki, recursive: true);
}

Console.WriteLine("Passed PC status checks: configuration, monitoring, local clock, daily logs, delivery and OPC UA security.");

static EndpointDescription Advertised(MessageSecurityMode mode, string securityPolicy, params UserTokenType[] tokens) => new()
{
    EndpointUrl = "opc.tcp://advertised.example:4841/plc",
    SecurityMode = mode,
    SecurityPolicyUri = securityPolicy,
    TransportProfileUri = Profiles.UaTcpTransport,
    UserIdentityTokens = tokens.Select(type => new UserTokenPolicy { TokenType = type, PolicyId = type.ToString() }).ToArray()
};

static async Task<string[]> LoadCertificateFilesAsync(string directory, OpcUaConnectionOptions settings)
{
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddMonoTecOpcUaClient(settings, directory);
    await using ServiceProvider provider = services.BuildServiceProvider();
    var options = provider.GetRequiredService<Opc.Ua.Client.OpcUaClientOptions>();
    ApplicationConfiguration application = await options.ConfigurationProvider!.GetAsync(CancellationToken.None);
    Check(!application.SecurityConfiguration.AutoAcceptUntrustedCertificates, "server certificates are not accepted automatically");
    string ownStore = application.SecurityConfiguration.ApplicationCertificates[0].StorePath!;
    string relativeStore = Path.GetRelativePath(directory, ownStore);
    Check(!Path.IsPathRooted(relativeStore) && !relativeStore.StartsWith("..", StringComparison.Ordinal), "application certificate store is below the configured PKI root");
    Check(Directory.Exists(ownStore), $"certificate store directory was generated ({relativeStore})");
    Check(Directory.EnumerateFiles(Path.Combine(ownStore, "private"), "*.pfx").Any(), "private key is stored under selected PKI root");
    string trustedStore = application.SecurityConfiguration.TrustedPeerCertificates.StorePath!;
    Check(Path.GetRelativePath(directory, trustedStore) == "trusted", "trusted peer certificates use the ProgramData PKI root");
    return Directory.EnumerateFiles(Path.Combine(ownStore, "certs"), "*.der")
        .Select(path => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))))
        .Order(StringComparer.Ordinal).ToArray();
}


async Task ExpectDeliveryFailure(FakeTransport transport)
{
    try { await Delivery.SendAsync(transport, time, words, CancellationToken.None); }
    catch (DeliveryException) { return; }
    throw new InvalidOperationException("Expected delivery failure.");
}

static void Check(bool result, string name)
{
    if (!result) throw new InvalidOperationException($"Failed: {name}");
}

static void Expect<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}

internal sealed class FakeProbe : IPcStatusProbe
{
    public string Type => "test";
    public Func<ProbeResult> Configure(JsonElement settings) => () => new(ProbeState.Off);
}

internal sealed class FakeTransport : IPcTransport
{
    public List<string> Calls { get; } = [];
    public OpcUaStatus[] Statuses { get; init; } = new OpcUaStatus[4];
    public object Heartbeat { get; init; } = false;
    public OpcUaStatus ReadStatus { get; init; }
    public OpcUaStatus WriteStatus { get; init; }
    public bool? Written { get; private set; }
    public bool LoseWriteReply { get; init; }

    public Task<IReadOnlyList<OpcUaStatus>> WritePayloadAsync(ushort[] dateTime, StatusWords words, CancellationToken token)
    {
        Calls.Add("payload");
        return Task.FromResult<IReadOnlyList<OpcUaStatus>>(Statuses);
    }

    public Task<OpcUaReadResult> ReadHeartbeatAsync(CancellationToken token)
    {
        Calls.Add("read");
        return Task.FromResult(new OpcUaReadResult(Heartbeat, ReadStatus, null, null));
    }

    public Task<OpcUaStatus> WriteHeartbeatAsync(bool value, CancellationToken token)
    {
        Calls.Add("write");
        Written = value;
        return LoseWriteReply ? Task.FromException<OpcUaStatus>(new TimeoutException()) : Task.FromResult(WriteStatus);
    }
}
