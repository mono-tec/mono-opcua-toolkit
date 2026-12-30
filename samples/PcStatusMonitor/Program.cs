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

    try
    {
        string config = Path.GetFullPath(args[1]);
        AppSettings settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(config), AppSettings.JsonOptions)
            ?? throw new JsonException("A settings object is required.");
        DateTimeField[] timeLayout = settings.Validate();
        string configDirectory = Path.GetDirectoryName(config)!;
        string baseDirectory = Directory.GetParent(configDirectory)?.FullName ?? configDirectory;
        PcStatusLogSettings logging = PcStatusLog.ReadSettings(configDirectory, settings.LogRetentionDays);
        Log.Logger = PcStatusLog.Create(logging.Directory, logging.RetentionDays);

        using var mutex = new Mutex(false, settings.MutexKey);
        bool acquired;
        try { acquired = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired)
        {
            Log.Warning("Skipped because another instance is running.");
            return 3;
        }

        try
        {
            if (File.Exists(Path.Combine(baseDirectory, "control", "stop-request.flag")))
            {
                Log.Information("Skipped because a stop was requested.");
                return 0;
            }

            // The thread that acquires the Windows mutex also releases it.
            RunOnceAsync(settings, timeLayout, Path.Combine(baseDirectory, "pki")).GetAwaiter().GetResult();
            return 0;
        }
        finally { mutex.ReleaseMutex(); }
    }
    catch (Exception ex) when (ex is ArgumentException or JsonException or IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"Settings or local file error ({ex.GetType().Name}).");
        Log.Error("Settings or local file error ({ErrorType}).", ex.GetType().Name);
        return 2;
    }
    catch (Exception ex)
    {
        string detail = ex is DeliveryException or OpcUaOperationException ? ex.Message : ex.GetType().Name;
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
    services.AddSingleton<IPcStatusProbe, WindowsServiceMonitor>();
    services.AddSingleton<IPcStatusProbe, DriveMonitor>();
    services.AddMonoTecOpcUaClient(settings.Connection, pkiRoot);
    await using ServiceProvider provider = services.BuildServiceProvider();
    MonitorPlan[] plans = MonitorConfiguration.Bind(settings.Monitors, provider.GetServices<IPcStatusProbe>());
    using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(settings.RunTimeoutSeconds));
    Log.Information("Started a PC status run.");
    StatusWords words = await StatusWords.MeasureAsync(plans, (bit, result) =>
    {
        if (result.State == ProbeState.Error) Log.Warning("Monitor bit {Bit} failed ({ErrorCode}).", bit, result.ErrorCode);
    }, TimeSpan.FromSeconds(2), budget.Token);
    ushort[] time = LocalClockWords.Encode(TimeProvider.System.GetLocalNow(), timeLayout);
    Log.Information("Opening OPC UA session.");
    await using OpcUaClientSession session = await provider.GetRequiredService<OpcUaClient>().ConnectAsync(budget.Token);
    Log.Information("OPC UA session opened.");
    try
    {
        await Delivery.SendAsync(new OpcUaPcTransport(session, settings.Nodes), time, words, budget.Token,
            (operation, status) =>
            {
                var level = status.IsGood ? Serilog.Events.LogEventLevel.Information : Serilog.Events.LogEventLevel.Warning;
                Log.Write(level, "OPC UA {Operation} returned {Status} (0x{StatusCode:X8}).",
                    operation, status.ToString(), status.Code);
            });
        Log.Information("Payload accepted and heartbeat updated.");
    }
    finally
    {
        // Give cleanup its own short budget even if the send budget has expired.
        using var closeBudget = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try
        {
            OpcUaStatus close = await session.CloseAsync(closeBudget.Token);
            if (close.IsGood) Log.Information("OPC UA session closed (0x{StatusCode:X8}).", close.Code);
            else Log.Warning("Session close returned {Status} (0x{StatusCode:X8}).", close.ToString(), close.Code);
        }
        catch (Exception ex) when (ex is OpcUaOperationException or OperationCanceledException)
        {
            Log.Warning("Session close failed ({ErrorType}).", ex.GetType().Name);
        }
    }
}
