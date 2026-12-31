using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MonoTec.OpcUa.Client;
using PcStatusMonitor;
using Serilog;

return Run(args);

static int Run(string[] args)
{
    if (args.Length != 2 || args[0] != "--config")
    {
        Console.Error.WriteLine("Usage: PcStatusMonitor --config <appsettings.json>");
        return 2;
    }

    if (!OperatingSystem.IsWindows())
    {
        Console.Error.WriteLine("PcStatusMonitor requires Windows.");
        return 2;
    }

    string? settingsFile = null;
    bool loggingReady = false;
    try
    {
        string config = Path.GetFullPath(args[1]);
        string configDirectory = Path.GetDirectoryName(config)!;
        string baseDirectory = Directory.GetParent(configDirectory)?.FullName ?? configDirectory;

        settingsFile = Path.Combine(configDirectory, PcStatusLog.SettingsFileName);
        PcStatusLogSettings? logging = PcStatusLog.ReadSettings(settingsFile);
        if (logging is not null)
        {
            settingsFile = logging.Directory;
            Log.Logger = PcStatusLog.Create(logging.Directory, logging.RetentionDays);
            loggingReady = true;
        }

        settingsFile = config;
        AppSettings settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(config), AppSettings.JsonOptions)
            ?? throw new ArgumentException("A settings object is required.");
        if (!loggingReady)
        {
            int retentionDays = settings.LogRetentionDays is >= 1 and <= 365
                ? settings.LogRetentionDays : PcStatusLog.DefaultRetentionDays;
            settingsFile = PcStatusLog.DefaultDirectory;
            Log.Logger = PcStatusLog.Create(PcStatusLog.DefaultDirectory, retentionDays);
            settingsFile = config;
            loggingReady = true;
        }

        Log.Information("Using application settings {SettingsFile}.", config);
        DateTimeField[] timeLayout = settings.Validate();

        return RunOnceMutex.Run(settings.MutexKey, () =>
        {
            if (File.Exists(Path.Combine(baseDirectory, "control", "stop-request.flag")))
            {
                Log.Information("Skipped because a stop was requested.");
                return 0;
            }

            // The same thread retains the mutex until the Run Once operation completes.
            RunOnceAsync(settings, timeLayout, Path.Combine(baseDirectory, "pki")).GetAwaiter().GetResult();
            return 0;
        }, () =>
        {
            Log.Warning("Skipped because another instance is running.");
            return 3;
        });
    }
    catch (Exception ex) when (ex is ArgumentException or JsonException or IOException or UnauthorizedAccessException)
    {
        string detail = ex switch
        {
            FileNotFoundException or DirectoryNotFoundException => "File or folder not found.",
            UnauthorizedAccessException => "Access denied.",
            JsonException json => $"Invalid JSON at line {(json.LineNumber ?? 0) + 1}.",
            ArgumentException argument => argument.Message,
            _ => $"I/O error ({ex.GetType().Name})."
        };
        string path = settingsFile ?? args[1];
        Console.Error.WriteLine($"Configuration or local file error at '{path}': {detail}");
        if (!loggingReady)
        {
            try
            {
                Log.Logger = PcStatusLog.Create(PcStatusLog.DefaultDirectory, retentionDays: null);
            }
            catch (Exception logError) when (logError is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Console.Error.WriteLine($"Could not open the default log folder ({logError.GetType().Name}).");
            }
        }
        Log.Error("Configuration or local file error at {SettingsFile}: {Detail}", path, detail);
        return 2;
    }
    catch (Exception ex)
    {
        string detail = ex is DeliveryException or OpcUaOperationException or OperationCanceledException ? ex.Message : ex.GetType().Name;
        Console.Error.WriteLine(detail);
        Log.Error("Delivery failed: {Detail}", detail);
        return 1;
    }
    finally { Log.CloseAndFlush(); }
}

static async Task RunOnceAsync(AppSettings settings, DateTimeField[] timeLayout, string pkiRoot)
{
    var services = new ServiceCollection();
    services.AddLogging();
    HostPlugins.Register(services);
    services.AddMonoTecOpcUaClient(settings.Connection, pkiRoot,
        endpoint => Log.Information("OPC UA discovered endpoint: {Endpoint}", endpoint));
    await using ServiceProvider provider = services.BuildServiceProvider();

    using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(settings.RunTimeoutSeconds));
    Log.Information("Started a PC status run.");
    PcStatusPayload payload = await PcStatusPayload.CollectAsync(provider.GetRequiredService<IPcTimePlugin>(),
        provider.GetRequiredService<IPcStatusPlugin>(), timeLayout, settings.Monitors, (bit, result) =>
        {
            if (result.State == ProbeState.Error) Log.Warning("Monitor bit {Bit} failed ({ErrorCode}).", bit, result.ErrorCode);
        }, budget.Token);
    await PcStatusDelivery.RunAsync(provider.GetRequiredService<OpcUaClient>(), settings, payload, pkiRoot, budget.Token);
}
