using MonoTec.OpcUa.Client;

namespace PcStatusMonitor;

internal interface IPcTransport
{
    Task<IReadOnlyList<OpcUaStatus>> WritePayloadAsync(ushort[] dateTime, StatusWords words, CancellationToken token);
    Task<OpcUaReadResult> ReadHeartbeatAsync(CancellationToken token);
    Task<OpcUaStatus> WriteHeartbeatAsync(bool value, CancellationToken token);
}

internal sealed class OpcUaPcTransport(OpcUaClientSession session, PlcNodes nodes) : IPcTransport
{
    public Task<IReadOnlyList<OpcUaStatus>> WritePayloadAsync(ushort[] dateTime, StatusWords words, CancellationToken token) =>
        session.WriteAsync([
            new OpcUaWriteRequest(nodes.DateTime, dateTime.AsSpan()),
            new OpcUaWriteRequest(nodes.Status, words.Status),
            new OpcUaWriteRequest(nodes.Enable, words.Enable),
            new OpcUaWriteRequest(nodes.Error, words.Error)
        ], token);

    public Task<OpcUaReadResult> ReadHeartbeatAsync(CancellationToken token) => session.ReadAsync(nodes.Heartbeat, token);

    public Task<OpcUaStatus> WriteHeartbeatAsync(bool value, CancellationToken token) =>
        session.WriteAsync(new OpcUaWriteRequest(nodes.Heartbeat, value), token);
}

internal sealed class DeliveryException(string message, Exception? cause = null) : Exception(message, cause);

internal static class Delivery
{
    private static readonly string[] PayloadNames = ["auPcDateTime", "uPcStatus", "uPcStatusEnable", "uPcStatusError"];

    public static async Task SendAsync(IPcTransport transport, ushort[] dateTime, StatusWords words, CancellationToken token,
        Action<string, OpcUaStatus>? reportStatus = null)
    {
        IReadOnlyList<OpcUaStatus> statuses = await transport.WritePayloadAsync(dateTime, words, token);
        for (int index = 0; index < Math.Min(statuses.Count, PayloadNames.Length); index++)
            reportStatus?.Invoke($"Write {PayloadNames[index]}", statuses[index]);
        if (statuses.Count != PayloadNames.Length || statuses.Any(status => !status.IsGood))
            throw new DeliveryException($"Payload write failed (DateTime, Status, Enable, Error): {string.Join(", ", statuses)}.");

        OpcUaReadResult heartbeat = await transport.ReadHeartbeatAsync(token);
        reportStatus?.Invoke("Read bPcHeartbeat", heartbeat.Status);
        if (!heartbeat.Status.IsGood || heartbeat.Value is not bool currentValue)
            throw new DeliveryException($"Heartbeat read did not return a good Boolean value ({heartbeat.Status}).");

        token.ThrowIfCancellationRequested();
        OpcUaStatus result;
        try
        {
            result = await transport.WriteHeartbeatAsync(!currentValue, token);
        }
        catch (Exception ex) when (ex is OpcUaOperationException or OperationCanceledException or TimeoutException)
        {
            throw new DeliveryException("Heartbeat write outcome is unknown; this run will not retry.", ex);
        }

        reportStatus?.Invoke("Write bPcHeartbeat", result);
        if (!result.IsGood) throw new DeliveryException($"Heartbeat write did not return Good ({result}).");
    }
}
