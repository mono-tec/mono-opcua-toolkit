using System.Text.Json;
using Serilog;
using Serilog.Core;

namespace PcStatusMonitor;

internal static class PcStatusLog
{
    internal const int DefaultRetentionDays = 30;

    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "mono-tec", "PcStatusMonitor", "logs");

    public static PcStatusLogSettings ReadSettings(string configDirectory, int defaultRetentionDays)
    {
        string path = Path.Combine(configDirectory, "logging.json");
        if (!File.Exists(path))
            return new(DefaultDirectory, defaultRetentionDays);

        PcStatusLogSettings? settings = JsonSerializer.Deserialize<PcStatusLogSettings>(
            File.ReadAllText(path), AppSettings.JsonOptions);
        if (settings is null || string.IsNullOrWhiteSpace(settings.Directory) ||
            !Path.IsPathFullyQualified(settings.Directory) || settings.RetentionDays is < 1 or > 365)
            throw new JsonException("logging.json requires an absolute Directory and RetentionDays from 1 to 365.");

        return settings;
    }

    public static Logger Create(string logDirectory, int retentionDays)
    {
        Directory.CreateDirectory(logDirectory);
        return new LoggerConfiguration()
            .WriteTo.File(Path.Combine(logDirectory, "pc-status-.log"), rollingInterval: RollingInterval.Day,
                retainedFileTimeLimit: TimeSpan.FromDays(retentionDays), retainedFileCountLimit: null, shared: true)
            .CreateLogger();
    }
}

internal sealed record PcStatusLogSettings(
    string Directory, int RetentionDays);
