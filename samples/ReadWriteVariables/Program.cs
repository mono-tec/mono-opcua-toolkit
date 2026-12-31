using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MonoTec.OpcUa.Client;
using Opc.Ua;
using ReadWriteVariables;

if (args.Length > 1)
{
    Console.Error.WriteLine("Usage: ReadWriteVariables [settings.json]");
    return 2;
}

Settings settings;
try
{
    // F5 uses the read-only structure sample. Personal settings are selected explicitly.
    string settingsPath = args.Length == 1
        ? Path.GetFullPath(args[0])
        : Path.Combine(AppContext.BaseDirectory, "settings.structure.example.json");
    Console.WriteLine($"Settings file: {settingsPath}");
    await using var input = File.OpenRead(settingsPath);
    settings = await JsonSerializer.DeserializeAsync<Settings>(input, new JsonSerializerOptions
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    }) ?? throw new JsonException("Settings must be an object.");
    settings.Validate();
}
catch (Exception ex) when (ex is ArgumentException or FormatException or IOException or
    UnauthorizedAccessException or JsonException or ServiceResultException)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

var log = new StepLog(Console.Out);
try
{
    var services = new ServiceCollection();
    services.AddLogging(builder => builder.AddConsole().SetMinimumLevel(LogLevel.Warning));
    string pkiRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MonoTec", "OpcUa", "ReadWriteVariables", "pki");
    services.AddMonoTecOpcUaClient(settings.Connection, pkiRoot);
    await using var provider = services.BuildServiceProvider();
    var client = provider.GetRequiredService<OpcUaClient>();
    await using var session = await log.RunAsync("Connect", () => client.ConnectAsync());

    bool closeSucceeded = false;
    try
    {
        await Verification.RunAsync(new VariableSession(session), settings, log);
    }
    finally
    {
        // Read／Write のタイムアウト後も独立した予算で切断を試みる。
        using var closeBudget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var status = await log.RunAsync("Close", () => session.CloseAsync(closeBudget.Token));
            log.Status("Close", status);
            closeSucceeded = status.IsGood;
        }
        catch (Exception ex) when (ex is OpcUaOperationException or OperationCanceledException or TimeoutException)
        {
            Console.Error.WriteLine("Session close did not complete successfully.");
        }
    }
    return closeSucceeded ? 0 : 1;
}
catch (Exception ex) when (ex is OpcUaOperationException or VerificationException or OperationCanceledException or
    TimeoutException or InvalidOperationException or ArgumentException or ServiceResultException or
    IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
