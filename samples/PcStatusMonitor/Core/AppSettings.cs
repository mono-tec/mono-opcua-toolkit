using System.Text.Json;
using System.Text.Json.Serialization;
using MonoTec.OpcUa.Client;

namespace PcStatusMonitor;

public sealed record AppSettings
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

        return ClockLayout.Bind(DateTimeLayout);
    }
}

public sealed record PlcNodes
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

public enum DateTimeField { Year, Month, Day, Hour, Minute, Second, Millisecond, SundayZero, MondayOne, Zero }
