using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcStatusMonitor;

internal enum ProbeState { Off, On, Error }

internal sealed record ProbeResult(ProbeState State, int? ErrorCode = null);

internal sealed record MonitorItem([property: JsonRequired] string Type, [property: JsonRequired] int Bit,
    [property: JsonRequired] bool Enabled, [property: JsonRequired] JsonElement Settings);

internal interface IPcStatusProbe
{
    string Type { get; }
    Func<ProbeResult> Configure(JsonElement settings);
}

internal sealed record MonitorPlan(int Bit, bool Enabled, Func<ProbeResult> Check);

internal readonly record struct StatusWords(ushort Status, ushort Enable, ushort Error)
{
    public static async Task<StatusWords> MeasureAsync(IReadOnlyList<MonitorPlan> plans, Action<int, ProbeResult> report,
        TimeSpan itemTimeout, CancellationToken cancellationToken)
    {
        ushort status = 0, enable = 0, error = 0;
        foreach (MonitorPlan plan in plans)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!plan.Enabled) continue;

            ProbeResult result;
            try
            {
                result = await Task.Run(() => Check(plan), cancellationToken).WaitAsync(itemTimeout, cancellationToken);
            }
            catch (TimeoutException)
            {
                result = new ProbeResult(ProbeState.Error);
            }

            ushort mask = (ushort)(1 << plan.Bit);
            enable |= mask;
            if (result.State == ProbeState.On) status |= mask;
            if (result.State == ProbeState.Error) error |= mask;
            report(plan.Bit, result);
        }

        return new StatusWords(status, enable, error);
    }

    private static ProbeResult Check(MonitorPlan plan)
    {
        try { return plan.Check(); }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            return new ProbeResult(ProbeState.Error);
        }
    }
}

internal static class MonitorConfiguration
{
    public static MonitorPlan[] Bind(MonitorItem[] items, IEnumerable<IPcStatusProbe> probes)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Length > 16) throw new ArgumentException("At most 16 monitors are allowed.");

        var byType = probes.ToDictionary(probe => probe.Type, StringComparer.Ordinal);
        var bits = new HashSet<int>();
        var plans = new List<MonitorPlan>(items.Length);
        foreach (MonitorItem item in items)
        {
            if (item is null || item.Bit is < 0 or > 15 || !bits.Add(item.Bit))
                throw new ArgumentException("Monitor bits must be unique and between 0 and 15.");
            if (string.IsNullOrWhiteSpace(item.Type) || !byType.TryGetValue(item.Type, out var probe))
                throw new ArgumentException($"Unknown monitor type at bit {item.Bit}.");

            plans.Add(new MonitorPlan(item.Bit, item.Enabled, probe.Configure(item.Settings)));
        }

        return plans.ToArray();
    }
}
