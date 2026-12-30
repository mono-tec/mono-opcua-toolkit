using Serilog;
using Serilog.Events;

namespace MonoMaint.Host.OpcUa;

internal sealed class OperationalLogging
{
    public int RetentionDays { get; init; } = 30;
    public LogEventLevel MinimumLevel { get; init; } = LogEventLevel.Information;
    public LogEventLevel OpcUaSdkLevel { get; init; } = LogEventLevel.Warning;

    public void Validate()
    {
        if (RetentionDays is < 1 or > 365)
            throw new ArgumentOutOfRangeException(nameof(RetentionDays), "Log retention must be between 1 and 365 days.");
        if (!Enum.IsDefined(MinimumLevel) || !Enum.IsDefined(OpcUaSdkLevel))
            throw new ArgumentException("An invalid logging level was specified.");
    }

    public void Configure(LoggerConfiguration log, string directory) => log
        .MinimumLevel.Is(MinimumLevel)
        .MinimumLevel.Override("Opc.Ua", OpcUaSdkLevel)
        .WriteTo.Console()
        .WriteTo.File(Path.Combine(directory, "monomaint-.log"),
            rollingInterval: RollingInterval.Day,
            retainedFileTimeLimit: TimeSpan.FromDays(RetentionDays),
            retainedFileCountLimit: null);
}
