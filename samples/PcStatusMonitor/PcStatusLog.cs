using Serilog;
using Serilog.Core;

namespace PcStatusMonitor;

internal static class PcStatusLog
{
    internal const int DefaultRetentionDays = 30;

    public static string ProgramDataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MonoTec", "PcStatusMonitor");

    public static Logger Create(string logDirectory, int retentionDays)
    {
        Directory.CreateDirectory(logDirectory);
        return new LoggerConfiguration()
            .WriteTo.File(Path.Combine(logDirectory, "pc-status-.log"), rollingInterval: RollingInterval.Day,
                retainedFileTimeLimit: TimeSpan.FromDays(retentionDays), retainedFileCountLimit: null, shared: true)
            .CreateLogger();
    }
}
