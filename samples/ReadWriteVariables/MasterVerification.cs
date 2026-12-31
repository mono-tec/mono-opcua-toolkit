using MonoTec.OpcUa.Client;

namespace ReadWriteVariables;

internal sealed record MasterSettings
{
    public required Dictionary<string, string> Nodes { get; init; }
    public bool EnableArrayWrite { get; init; }
    public string[]? TestValues { get; init; }
}

internal static class MasterVerification
{
    internal static IReadOnlyList<string> Names { get; } = ["Values", "Count", "Request", "Complete", "Status"];

    public static async Task RunAsync(IVariableSession session, MasterSettings master, bool enableWrites, StepLog log)
    {
        string[] ids = Names.Select(name => master.Nodes[name]).ToArray();
        var initial = await log.RunAsync("Read master nodes", () => session.ReadManyAsync(ids));
        Verification.CheckReads(initial, Names, log, (name, value) => name switch
        {
            "Values" => value is string[] { Length: 1000 },
            "Count" or "Status" => value is ushort,
            "Request" or "Complete" => value is bool,
            _ => false
        });

        if (!enableWrites || !master.EnableArrayWrite)
            return;

        await Verification.RequireWriteAccessAsync(session, [ids[0]], [Names[0]], log);
        var state = await log.RunAsync("Read master handshake before array write",
            () => session.ReadManyAsync([ids[2], ids[3]]));
        Verification.CheckReads(state, ["Request", "Complete"], log, (_, value) => value is bool);
        if (state.Any(item => item.Value is true))
            throw new VerificationException("Master is busy. No array write was sent.");

        var values = new string[1000];
        Array.Fill(values, string.Empty);
        master.TestValues!.CopyTo(values, 0);
        var status = await log.RunAsync("Write master array", () => session.WriteAsync(new(ids[0], values.AsSpan())));
        log.Status("Values", status);
        if (!status.IsGood)
            throw new VerificationException("Master array write did not return Good.");

        var confirmed = await log.RunAsync("Read back master array", () => session.ReadAsync(ids[0]));
        Verification.CheckReads([confirmed], ["Values"], log, (_, value) => value is string[] { Length: 1000 });
        if (!values.SequenceEqual((string[])confirmed.Value!, StringComparer.Ordinal))
            throw new VerificationException("Master array readback did not match the requested values.");
        log.Line("Master array readback verified. No master count or handshake nodes were written.");
    }
}