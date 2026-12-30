using System.Text.Json;
using System.Text.Json.Serialization;
using MonoTec.OpcUa.Client;

namespace PcStatusMonitor;

internal sealed record AppSettings
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public required OpcUaConnectionOptions Connection { get; init; }
    public required PlcNodes Nodes { get; init; }
    public required string[] DateTimeLayout { get; init; }
    public required MonitorItem[] Monitors { get; init; }
    public required string MutexKey { get; init; }
    public int LogRetentionDays { get; init; } = PcStatusLog.DefaultRetentionDays;
    public int RunTimeoutSeconds { get; init; } = 50;

    public DateTimeField[] Validate()
    {
        ArgumentNullException.ThrowIfNull(Connection);
        _ = Connection.Validate();
        ArgumentNullException.ThrowIfNull(Nodes);
        Nodes.Validate();
        ArgumentException.ThrowIfNullOrWhiteSpace(MutexKey);
        if (LogRetentionDays is < 1 or > 365 || RunTimeoutSeconds is < 1 or > 55)
            throw new ArgumentException("LogRetentionDays must be 1–365 and RunTimeoutSeconds must be 1–55.");

        return LocalClockWords.Bind(DateTimeLayout);
    }
}

internal sealed record PlcNodes
{
    public required string DateTime { get; init; }
    public required string Status { get; init; }
    public required string Enable { get; init; }
    public required string Error { get; init; }
    public required string Heartbeat { get; init; }

    public void Validate()
    {
        string[] nodes = [DateTime, Status, Enable, Error, Heartbeat];
        if (nodes.Any(string.IsNullOrWhiteSpace) || nodes.Distinct(StringComparer.Ordinal).Count() != nodes.Length)
            throw new ArgumentException("Five distinct OPC UA node identifiers are required.");
    }
}

internal enum DateTimeField { Year, Month, Day, Hour, Minute, Second, Millisecond, SundayZero, MondayOne, Zero }

internal static class LocalClockWords
{
    public static DateTimeField[] Bind(string[] layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.Length != 8) throw new ArgumentException("DateTimeLayout must contain exactly eight fields.");

        var names = Enum.GetValues<DateTimeField>().ToDictionary(value => value.ToString(), StringComparer.Ordinal);
        var fields = new DateTimeField[8];
        for (int index = 0; index < fields.Length; index++)
        {
            if (layout[index] is not string name || !names.TryGetValue(name, out fields[index]))
                throw new ArgumentException($"DateTimeLayout contains an unsupported field at index {index}.");
        }

        return fields;
    }

    public static ushort[] Encode(DateTimeOffset localTime, DateTimeField[] layout) => layout.Select(field => (ushort)(field switch
    {
        DateTimeField.Year => localTime.Year,
        DateTimeField.Month => localTime.Month,
        DateTimeField.Day => localTime.Day,
        DateTimeField.Hour => localTime.Hour,
        DateTimeField.Minute => localTime.Minute,
        DateTimeField.Second => localTime.Second,
        DateTimeField.Millisecond => localTime.Millisecond,
        DateTimeField.SundayZero => (int)localTime.DayOfWeek,
        DateTimeField.MondayOne => localTime.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)localTime.DayOfWeek,
        DateTimeField.Zero => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(layout))
    })).ToArray();
}
