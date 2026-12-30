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
        if (Environment.UserInteractive)
            return false;

        using var process = Process.GetCurrentProcess();
        if (process.SessionId == 0)
        {
            // The installer runs as LocalService. Avoid needing to inspect the privileged SCM parent for this account.
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            if (identity.User?.IsWellKnown(WellKnownSidType.LocalServiceSid) == true)
                return true;
        }

        return WindowsServiceHelpers.IsWindowsService();
    }

    public static async Task<int> RunAsync(Func<ILogger, CancellationToken, Task<int>> runWeb)
    {
        try
        {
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
            await host.RunAsync();
            return worker.ExitCode;
        }
        catch (Exception ex)
        {
            Exception cause = ex.GetBaseException();
            string detail = cause is Win32Exception windowsError
                ? $"Win32 error {windowsError.NativeErrorCode}"
                : $"0x{cause.HResult:X8}";
            Console.Error.WriteLine($"Windows service dispatcher failed ({cause.GetType().Name}, {detail}).");
            return 1;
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
