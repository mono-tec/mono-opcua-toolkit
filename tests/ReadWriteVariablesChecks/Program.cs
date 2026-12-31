using System.Reflection;
using MonoTec.OpcUa.Client;
using Opc.Ua;
using ReadWriteVariables;

const uint Bad = 0x80000000;
const uint Uncertain = 0x40000000;
var settings = new Settings
{
    Connection = new OpcUaConnectionOptions { EndpointUrl = "opc.tcp://localhost:4840" },
    Nodes = Settings.Names.ToDictionary(name => name, name => $"nsu=urn:example:checks;s={name}"),
    TestValues = new TestValues { DateTime = [2026, 12, 28, 12, 34, 56, 7, 8], Status = 1, Enable = 3, Error = 2 }
};
settings.Validate();
ExpectArgument(() => (settings with { EnableWrites = true, TestValues = null }).Validate());
ExpectArgument(() => (settings with
{
    Nodes = new(settings.Nodes!) { [Settings.StatusName] = settings.Nodes![Settings.EnableName] }
}).Validate());

var readOnly = new FakeSession(settings);
await Run(readOnly, settings);
Check(readOnly.Calls.SequenceEqual(new[] { "read", "read", "read", "read", "read", "batch-read" }),
    "read-only executes single and batch reads without writes");

var writable = settings with { EnableWrites = true };
var batch = new FakeSession(writable);
await Run(batch, writable);
Check(batch.Calls.Where(call => call != "access").Skip(6).SequenceEqual(new[] { "batch-write", "batch-read", "read", "heartbeat-write", "read" }),
    "batch writes and readback precede the heartbeat");

var single = writable with { UseBatchWrite = false };
var individual = new FakeSession(single) { InitialHeartbeat = true };
await Run(individual, single);
Check(individual.Calls.Count(x => x == "write") == 4 && individual.Calls.Count(x => x == "heartbeat-write") == 1,
    "single mode writes all four values before toggling");

foreach (uint badStatus in new[] { Bad, Uncertain })
{
    var failed = new FakeSession(writable) { PayloadStatus = new(badStatus) };
    await ExpectFailed(failed, writable);
    Check(!failed.Calls.Contains("heartbeat-write"), "unsuccessful payload leaves heartbeat unchanged");
}
var earlyFailure = new FakeSession(single) { PayloadStatus = new(Bad) };
await ExpectFailed(earlyFailure, single);
Check(earlyFailure.Calls.Count(x => x == "write") == 1 && !earlyFailure.Calls.Contains("heartbeat-write"),
    "a failed single write stops subsequent writes");
var mismatch = new FakeSession(writable) { Mismatch = true };
await ExpectFailed(mismatch, writable);
Check(!mismatch.Calls.Contains("heartbeat-write"), "readback mismatch leaves heartbeat unchanged");
var wrongType = new FakeSession(writable) { WrongType = true };
await ExpectFailed(wrongType, writable);
Check(!wrongType.Calls.Any(x => x.Contains("write", StringComparison.Ordinal)), "unexpected data type blocks all writes");
var lostReply = new FakeSession(writable) { LoseHeartbeatReply = true };
await ExpectFailed(lostReply, writable);
Check(lostReply.Calls.Count(x => x == "heartbeat-write") == 1, "unknown toggle outcome is not retried");
var readOnlyPc = new FakeSession(writable) { ReadOnlyNode = writable.Nodes![Settings.ErrorName] };
await ExpectFailed(readOnlyPc, writable);
Check(!readOnlyPc.Calls.Any(call => call.Contains("write")), "preflight blocks writes to a read-only PC node");

const string masterRoot = "nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUa";
var master = new MasterSettings
{
    Nodes = new()
    {
        ["Values"] = masterRoot + "Receive.stMasterImport.asValues",
        ["Count"] = masterRoot + "Receive.stMasterImport.uCount",
        ["Request"] = masterRoot + "Receive.stMasterImport.bUpdateRequest",
        ["Complete"] = masterRoot + "Send.stMasterImport.bUpdateComplete",
        ["Status"] = masterRoot + "Send.stMasterImport.uUpdateStatus"
    },
    EnableArrayWrite = true,
    TestValues = ["ABCDE", "XYZ01"]
};
var masterOnly = settings with { Nodes = null, Master = master };
masterOnly.Validate();
var masterRead = new MasterFake(master);
await Verification.RunAsync(masterRead, masterOnly, new StepLog(TextWriter.Null));
Check(masterRead.Writes.Count == 0 && masterRead.Reads.SetEquals(master.Nodes.Values), "read-only master defaults");

var disabledArray = masterOnly with { EnableWrites = true, Master = master with { EnableArrayWrite = false } };
var explicitlyDisabled = new MasterFake(master);
await Verification.RunAsync(explicitlyDisabled, disabledArray, new StepLog(TextWriter.Null));
Check(explicitlyDisabled.Writes.Count == 0, "global writes do not enable a master array write");

var masterWrite = masterOnly with { EnableWrites = true };
masterWrite.Validate();
var mock = new MasterFake(master);
await Verification.RunAsync(mock, masterWrite, new StepLog(TextWriter.Null));
Check(mock.Writes.SequenceEqual([master.Nodes["Values"]]) && mock.Payload is { Length: 1000 } &&
    mock.Payload.Take(2).SequenceEqual(master.TestValues) && mock.Payload.Skip(2).All(string.IsNullOrEmpty),
    "1000-element write contains only the configured array, with the rest cleared");

foreach (var failure in new[] { new MasterFake(master) { Busy = true }, new MasterFake(master) { ReadOnly = true } })
{
    await ExpectMasterFailure(failure, masterWrite);
    Check(failure.Writes.Count == 0, "busy or read-only master never writes");
}
var mismatchMaster = new MasterFake(master) { Mismatch = true };
await ExpectMasterFailure(mismatchMaster, masterWrite);
Check(mismatchMaster.Writes.SequenceEqual([master.Nodes["Values"]]), "master readback mismatch reports failure without requesting an update");
var badMaster = new MasterFake(master) { BadWrite = true };
await ExpectMasterFailure(badMaster, masterWrite);
Check(badMaster.Writes.SequenceEqual([master.Nodes["Values"]]), "bad array write reports failure without requesting an update");

var configuredSample = System.Text.Json.JsonSerializer.Deserialize<Settings>(
    File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "settings.structure.example.json")))!;
configuredSample.Validate();
Check(!configuredSample.EnableWrites && !configuredSample.Master!.EnableArrayWrite &&
    configuredSample.Nodes![Settings.DateTimeName].EndsWith(".stPcMonitor.auDateTime", StringComparison.Ordinal),
    "structure sample is read-only");

var structuredPc = configuredSample with { Master = null, EnableWrites = true };
var structuredSession = new FakeSession(structuredPc);
structuredPc.Validate();
await Run(structuredSession, structuredPc);
Check(structuredSession.Calls.Contains("heartbeat-write"), "configured structure PC members support write and readback");

Console.WriteLine("Passed ReadWriteVariables checks: legacy PC, authorization, structure members and isolated master array.");

static async Task ExpectMasterFailure(MasterFake fake, Settings configuration)
{
    try { await Verification.RunAsync(fake, configuration, new StepLog(TextWriter.Null)); }
    catch (VerificationException) { return; }
    throw new InvalidOperationException("Expected master verification failure.");
}

static Task Run(FakeSession session, Settings configuration) =>
    Verification.RunAsync(session, configuration, new StepLog(TextWriter.Null));

static async Task ExpectFailed(FakeSession session, Settings configuration)
{
    try { await Run(session, configuration); }
    catch (VerificationException) { return; }
    throw new InvalidOperationException("Expected verification failure.");
}

static void ExpectArgument(Action action)
{
    try { action(); }
    catch (ArgumentException) { return; }
    throw new InvalidOperationException("Expected settings validation failure.");
}

static void Check(bool passed, string description)
{
    if (!passed) throw new InvalidOperationException(description);
}

internal sealed class FakeSession(Settings settings) : IVariableSession
{
    private bool? writtenHeartbeat;
    public bool InitialHeartbeat { get; init; }
    public List<string> Calls { get; } = [];
    public OpcUaStatus PayloadStatus { get; init; }
    public bool Mismatch { get; init; }
    public bool WrongType { get; init; }
    public bool LoseHeartbeatReply { get; init; }
    public string? ReadOnlyNode { get; init; }

    public Task<(byte? Access, OpcUaStatus Status)> ReadUserAccessAsync(string nodeId)
    {
        Calls.Add("access");
        return Task.FromResult< (byte?, OpcUaStatus)>((nodeId == ReadOnlyNode ? (byte)1 : (byte)3, default));
    }

    public Task<OpcUaReadResult> ReadAsync(string node)
    {
        Calls.Add("read");
        return Task.FromResult(Result(node));
    }

    public Task<IReadOnlyList<OpcUaReadResult>> ReadManyAsync(IReadOnlyList<string> nodes)
    {
        Calls.Add("batch-read");
        return Task.FromResult<IReadOnlyList<OpcUaReadResult>>(nodes.Select(Result).ToArray());
    }

    public Task<IReadOnlyList<OpcUaStatus>> WriteManyAsync(IReadOnlyList<OpcUaWriteRequest> requests)
    {
        Calls.Add("batch-write");
        var statuses = new OpcUaStatus[requests.Count];
        statuses[^1] = PayloadStatus;
        return Task.FromResult<IReadOnlyList<OpcUaStatus>>(statuses);
    }

    public Task<OpcUaStatus> WriteAsync(OpcUaWriteRequest request)
    {
        Calls.Add("write");
        return Task.FromResult(PayloadStatus);
    }

    public Task<OpcUaStatus> WriteHeartbeatAsync(string nodeId, bool value)
    {
        if (nodeId != settings.Nodes![Settings.HeartbeatName]) throw new ArgumentException("Wrong Heartbeat node.");
        Calls.Add("heartbeat-write");
        writtenHeartbeat = value;
        if (LoseHeartbeatReply) return Task.FromException<OpcUaStatus>(new TimeoutException());
        return Task.FromResult(new OpcUaStatus(0));
    }

    private OpcUaReadResult Result(string node)
    {
        var values = settings.TestValues!;
        object value = node switch
        {
            _ when node == settings.Nodes![Settings.DateTimeName] => values.DateTime,
            _ when node == settings.Nodes![Settings.HeartbeatName] => writtenHeartbeat ?? InitialHeartbeat,
            _ when node == settings.Nodes![Settings.EnableName] => values.Enable,
            _ when node == settings.Nodes![Settings.ErrorName] => values.Error,
            _ when WrongType => "invalid",
            _ when Mismatch => (ushort)99,
            _ => values.Status
        };
        return new OpcUaReadResult(value, new OpcUaStatus(0), null, null);
    }
}


internal sealed class MasterFake(MasterSettings master) : IVariableSession
{
    public HashSet<string> Reads { get; } = [];
    public List<string> Writes { get; } = [];
    public bool Busy { get; init; }
    public bool ReadOnly { get; init; }
    public bool Mismatch { get; init; }
    public bool BadWrite { get; init; }
    public string[]? Payload { get; private set; }

    public Task<(byte? Access, OpcUaStatus Status)> ReadUserAccessAsync(string nodeId) =>
        Task.FromResult< (byte?, OpcUaStatus)>((ReadOnly || nodeId != master.Nodes["Values"] ? (byte)1 : (byte)3, default));

    public Task<OpcUaReadResult> ReadAsync(string nodeId) => Task.FromResult(Value(nodeId));

    public Task<IReadOnlyList<OpcUaReadResult>> ReadManyAsync(IReadOnlyList<string> ids) =>
        Task.FromResult<IReadOnlyList<OpcUaReadResult>>(ids.Select(Value).ToArray());

    public Task<OpcUaStatus> WriteAsync(OpcUaWriteRequest request)
    {
        Writes.Add(request.NodeId);
        var variant = (Variant)typeof(OpcUaWriteRequest).GetProperty("Value", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(request)!;
        Payload = variant.GetStringArray().ToArray();
        return Task.FromResult(new OpcUaStatus(BadWrite ? 0x80000000u : 0));
    }

    public Task<OpcUaStatus> WriteHeartbeatAsync(string nodeId, bool value) =>
        throw new InvalidOperationException("Master verification attempted Heartbeat.");

    public Task<IReadOnlyList<OpcUaStatus>> WriteManyAsync(IReadOnlyList<OpcUaWriteRequest> requests) =>
        throw new InvalidOperationException("Master verification attempted a batch Write.");

    private OpcUaReadResult Value(string nodeId)
    {
        Reads.Add(nodeId);
        object value = master.Nodes.Single(item => item.Value == nodeId).Key switch
        {
            "Values" => Mismatch || Payload is null ? Enumerable.Repeat("", 1000).ToArray() : Payload,
            "Request" => Busy,
            "Complete" => false,
            _ => (ushort)0
        };
        return new(value, default, null, null);
    }
}