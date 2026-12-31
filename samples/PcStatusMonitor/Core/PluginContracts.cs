namespace PcStatusMonitor;

public interface IPcTimePlugin
{
    ushort[] Capture(DateTimeField[] layout);
}

public interface IPcStatusPlugin
{
    Task<StatusWords> CollectAsync(MonitorItem[] monitors, Action<int, ProbeResult> report, CancellationToken token);
}

public sealed record PcStatusPayload(ushort[] DateTime, StatusWords Words)
{
    public static async Task<PcStatusPayload> CollectAsync(IPcTimePlugin time, IPcStatusPlugin monitor,
        DateTimeField[] layout, MonitorItem[] items, Action<int, ProbeResult> report, CancellationToken token)
    {
        StatusWords words = await monitor.CollectAsync(items, report, token);
        token.ThrowIfCancellationRequested();
        return new(time.Capture(layout), words);
    }
}