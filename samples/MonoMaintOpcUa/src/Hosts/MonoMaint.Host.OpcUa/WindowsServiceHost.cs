using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Extensions.Hosting.WindowsServices;

namespace MonoMaint.Host.OpcUa;

[SupportedOSPlatform("windows")]
internal static class WindowsServiceHost
{
    private const string ServiceName = "MonoMaintOpcUa";

    public static bool IsServiceProcess()
    {
        using var process = Process.GetCurrentProcess();
        if (process.SessionId != 0)
            return false;

        try
        {
            if (WindowsServiceHelpers.IsWindowsService())
                return true;

            // Older installations may still use LocalService with limited access to the SCM parent.
            if (!Environment.UserInteractive)
            {
                using WindowsIdentity identity = WindowsIdentity.GetCurrent();
                if (identity.User?.IsWellKnown(WellKnownSidType.LocalServiceSid) == true)
                    return true;
            }

            ReportStartupEvent("Startup selected console mode in session 0; the service dispatcher was not entered.",
                EventLogEntryType.Warning, 1000);
            return false;
        }
        catch (Exception ex)
        {
            ReportStartupEvent($"Windows service detection failed ({ex.GetType().Name}, 0x{ex.HResult:X8}).",
                EventLogEntryType.Error, 1001);
            throw;
        }
    }

    public static async Task<int> RunAsync(Func<ILogger, CancellationToken, Task<int>> runWeb)
    {
        string stage = "building the service host";
        try
        {
            ReportStartupEvent("Windows service mode selected. Building the service host.",
                EventLogEntryType.Information, 1002);
            var builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
            {
                ApplicationName = ServiceName,
                ContentRootPath = AppContext.BaseDirectory
            });

            // Register the service dispatcher before the worker opens configuration or files.
            builder.Services.AddSingleton<IHostLifetime, WindowsServiceLifetime>();
            builder.Services.Configure<WindowsServiceLifetimeOptions>(options => options.ServiceName = ServiceName);
            builder.Logging.AddEventLog(settings =>
            {
                settings.SourceName = ServiceName;
                settings.Filter = (_, level) => level >= LogLevel.Information;
            });
            builder.Services.AddSingleton(runWeb);
            builder.Services.AddSingleton<WebWorker>();
            builder.Services.AddHostedService(services => services.GetRequiredService<WebWorker>());

            var host = builder.Build();
            var worker = host.Services.GetRequiredService<WebWorker>();
            stage = "running the service dispatcher";
            await host.RunAsync();
            return worker.ExitCode;
        }
        catch (Exception ex)
        {
            Exception cause = ex.GetBaseException();
            string detail = cause is Win32Exception windowsError
                ? $"Win32 error {windowsError.NativeErrorCode}"
                : $"0x{cause.HResult:X8}";
            ReportStartupEvent($"MonoMaint OPC UA failed while {stage} ({cause.GetType().Name}, {detail}).",
                EventLogEntryType.Error, 1003);
            return 1;
        }
    }

    private static void ReportStartupEvent(string message, EventLogEntryType entryType, int eventId)
    {
        try
        {
            EventLog.WriteEntry(ServiceName, message, entryType, eventId);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException
            or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Console.Error.WriteLine($"{message} Event log write failed ({error.GetType().Name}, 0x{error.HResult:X8}).");
        }
    }

    private sealed class WebWorker(
        Func<ILogger, CancellationToken, Task<int>> runWeb,
        ILogger<WebWorker> logger,
        IHostApplicationLifetime hostLifetime) : BackgroundService
    {
        public int ExitCode { get; private set; } = 1;

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                logger.LogInformation("Service control manager connected. Starting the web host.");
                ExitCode = await runWeb(logger, stoppingToken);
            }
            finally
            {
                hostLifetime.StopApplication();
            }
        }
    }
}
