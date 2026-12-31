namespace PcStatusMonitor;

public sealed class WindowsTimePlugin(TimeProvider clock) : IPcTimePlugin
{
    public ushort[] Capture(DateTimeField[] layout) => LocalClockWords.Encode(clock.GetLocalNow(), layout);
}

public sealed class PcStatusPlugin(IEnumerable<IPcStatusProbe> probes) : IPcStatusPlugin
{
    public Task<StatusWords> CollectAsync(MonitorItem[] monitors, Action<int, ProbeResult> report, CancellationToken token) =>
        StatusWords.MeasureAsync(MonitorConfiguration.Bind(monitors, probes), report, TimeSpan.FromSeconds(2), token);
}