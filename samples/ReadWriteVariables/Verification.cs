using MonoTec.OpcUa.Client;

namespace ReadWriteVariables;

internal interface IVariableSession
{
    Task<OpcUaReadResult> ReadAsync(string nodeId);
    Task<(byte? Access, OpcUaStatus Status)> ReadUserAccessAsync(string nodeId);
    Task<IReadOnlyList<OpcUaReadResult>> ReadManyAsync(IReadOnlyList<string> nodeIds);
    Task<OpcUaStatus> WriteAsync(OpcUaWriteRequest request);
    Task<OpcUaStatus> WriteHeartbeatAsync(string nodeId, bool value);
    Task<IReadOnlyList<OpcUaStatus>> WriteManyAsync(IReadOnlyList<OpcUaWriteRequest> requests);
}

internal sealed class VariableSession(OpcUaClientSession session) : IVariableSession
{
    public Task<OpcUaReadResult> ReadAsync(string nodeId) => session.ReadAsync(nodeId);
    public async Task<(byte? Access, OpcUaStatus Status)> ReadUserAccessAsync(string nodeId)
    {
        var attributes = await session.ReadVariableAttributesAsync(nodeId);
        return (attributes.UserAccessLevel, attributes.UserAccessLevelStatus);
    }

    public Task<IReadOnlyList<OpcUaReadResult>> ReadManyAsync(IReadOnlyList<string> nodeIds) =>
        session.ReadManyAsync(nodeIds);

    public Task<OpcUaStatus> WriteAsync(OpcUaWriteRequest request) => session.WriteAsync(request);

    public Task<OpcUaStatus> WriteHeartbeatAsync(string nodeId, bool value) => session.WriteAsync(new OpcUaWriteRequest(nodeId, value));

    public Task<IReadOnlyList<OpcUaStatus>> WriteManyAsync(IReadOnlyList<OpcUaWriteRequest> requests) =>
        session.WriteAsync(requests);
}

internal static class Verification
{
    public static async Task RunAsync(IVariableSession session, Settings settings, StepLog log)
    {
        if (settings.Nodes is { } nodes)
            await RunPcAsync(session, settings, nodes, log);
        if (settings.Master is { } master)
            await MasterVerification.RunAsync(session, master, settings.EnableWrites, log);
    }

    private static async Task RunPcAsync(IVariableSession session, Settings settings,
        Dictionary<string, string> nodes, StepLog log)
    {
        string[] ids = Settings.Names.Select(name => nodes[name]).ToArray();
        string[] payloadIds = ids[..^1];
        var single = new OpcUaReadResult[ids.Length];

        // 書き込みを有効にしていても、単一・一括の読み取りを先に確認する。
        for (int index = 0; index < ids.Length; index++)
        {
            string nodeId = ids[index];
            single[index] = await log.RunAsync($"Read {Settings.Names[index]}", () => session.ReadAsync(nodeId));
        }

        var batch = await log.RunAsync("Batch read", () => session.ReadManyAsync(ids));
        CheckReads(single, Settings.Names, log);
        CheckReads(batch, Settings.Names, log);
        if (!settings.EnableWrites)
        {
            log.Line("Read-only verification complete.");
            return;
        }

        await RequireWriteAccessAsync(session, ids, Settings.Names, log);
        TestValues payload = settings.TestValues!;
        OpcUaWriteRequest[] requests = payload.ToWrites(payloadIds);
        var payloadNames = Settings.Names.Take(requests.Length).ToArray();
        if (settings.UseBatchWrite)
        {
            var results = await log.RunAsync("Batch write payload", () => session.WriteManyAsync(requests));
            if (results.Count != requests.Length)
                throw new VerificationException("Unexpected number of payload write results.");
            for (int index = 0; index < requests.Length; index++)
                log.Status(payloadNames[index], results[index]);
            if (results.Any(status => !status.IsGood))
                throw new VerificationException("Payload write failed; Heartbeat was not written. Some values may have changed.");
        }
        else
        {
            for (int index = 0; index < requests.Length; index++)
            {
                OpcUaWriteRequest item = requests[index];
                string name = payloadNames[index];
                var status = await log.RunAsync($"Write {name}", () => session.WriteAsync(item));
                log.Status(name, status);
                if (!status.IsGood)
                    throw new VerificationException($"Write failed for {name}; Heartbeat was not written. Earlier values may have changed.");
            }
        }

        var readBack = await log.RunAsync("Read back payload", () => session.ReadManyAsync(payloadIds));
        CheckReads(readBack, payloadNames, log);
        object[] expected = payload.ToPayload();
        for (int index = 0; index < expected.Length; index++)
        {
            bool equal = expected[index] is ushort[] array && readBack[index].Value is ushort[] actual
                ? array.SequenceEqual(actual)
                : Equals(expected[index], readBack[index].Value);
            if (!equal)
                throw new VerificationException($"Readback mismatch for {payloadNames[index]}; Heartbeat was not written.");
        }

        // 4項目の書き込みと読み戻しが成功した後にだけ受信確定を要求する。
        string heartbeatId = ids[^1];
        var current = await log.RunAsync("Read Heartbeat before toggle", () => session.ReadAsync(heartbeatId));
        CheckReads([current], [Settings.HeartbeatName], log);
        bool desired = !(bool)current.Value!;
        OpcUaStatus result;
        try
        {
            result = await log.RunAsync("Write Heartbeat", () => session.WriteHeartbeatAsync(heartbeatId, desired));
        }
        catch (Exception ex) when (ex is OpcUaOperationException or OperationCanceledException or TimeoutException)
        {
            throw new VerificationException("Heartbeat write outcome is unknown. This run will not retry.");
        }

        log.Status(Settings.HeartbeatName, result);
        if (!result.IsGood)
            throw new VerificationException("Heartbeat write did not return Good.");

        var confirmed = await log.RunAsync("Read back Heartbeat", () => session.ReadAsync(heartbeatId));
        CheckReads([confirmed], [Settings.HeartbeatName], log);
        if (!Equals(desired, confirmed.Value))
            throw new VerificationException("Heartbeat readback did not match the requested value.");

        log.Line("Payload and Heartbeat readback verified. Check the received values in KV STUDIO.");
    }

    internal static async Task RequireWriteAccessAsync(IVariableSession session, IReadOnlyList<string> nodes,
        IReadOnlyList<string> names, StepLog log)
    {
        for (int index = 0; index < nodes.Count; index++)
        {
            string name = names[index];
            var (access, status) = await log.RunAsync($"Read UserAccessLevel {name}", () => session.ReadUserAccessAsync(nodes[index]));
            log.Status($"{name} UserAccessLevel", status, access);
            if (!status.IsGood || access is null || (access.Value & 0x02) == 0)
                throw new VerificationException($"Current user cannot write {name} ({status}). No write was sent for this group.");
        }
    }

    private static void CheckReads(IReadOnlyList<OpcUaReadResult> items, IReadOnlyList<string> names, StepLog log) =>
        CheckReads(items, names, log, (name, value) => name switch
        {
            Settings.DateTimeName => value is ushort[] { Length: 8 },
            Settings.HeartbeatName => value is bool,
            _ => value is ushort
        });

    internal static void CheckReads(IReadOnlyList<OpcUaReadResult> items, IReadOnlyList<string> names, StepLog log,
        Func<string, object?, bool> hasExpectedType)
    {
        if (items.Count != names.Count)
            throw new VerificationException("Unexpected number of read results.");

        bool allValid = true;
        for (int index = 0; index < items.Count; index++)
        {
            var result = items[index];
            string name = names[index];
            log.Status(name, result.Status, result.Value);
            allValid &= result.Status.IsGood && hasExpectedType(name, result.Value);
        }
        if (!allValid)
            throw new VerificationException("A read returned a non-Good status or an unexpected data type or array length.");
    }
}

internal sealed class VerificationException(string message) : Exception(message);
