using System.Text.Json.Serialization;
using MonoTec.OpcUa.Client;
using Opc.Ua;

namespace ReadWriteVariables;

internal sealed record Settings
{
    internal const string DateTimeName = "auPcDateTime";
    internal const string StatusName = "uPcStatus";
    internal const string EnableName = "uPcStatusEnable";
    internal const string ErrorName = "uPcStatusError";
    internal const string HeartbeatName = "bPcHeartbeat";

    internal static IReadOnlyList<string> Names { get; } =
        Array.AsReadOnly(new[] { DateTimeName, StatusName, EnableName, ErrorName, HeartbeatName });

    public required OpcUaConnectionOptions Connection { get; init; }
    public Dictionary<string, string>? Nodes { get; init; }
    public MasterSettings? Master { get; init; }
    public bool EnableWrites { get; init; }
    public bool UseBatchWrite { get; init; } = true;
    public TestValues? TestValues { get; init; }

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Connection);
        _ = Connection.Validate();
        if (Nodes is null && Master is null)
            throw new ArgumentException("Configure Nodes, Master, or both.");

        var resolved = new HashSet<ExpandedNodeId>();
        if (Nodes is { } pcNodes)
        {
            ValidateNodes(pcNodes, Names, resolved);
            if (EnableWrites && TestValues?.DateTime is not { Length: 8 })
                throw new ArgumentException("Writes require all four PC TestValues, including eight UInt16 values.");
        }

        if (Master is { } master)
        {
            ValidateNodes(master.Nodes, MasterVerification.Names, resolved);
            if (EnableWrites && master.EnableArrayWrite &&
                (master.TestValues is not { Length: >= 1 and <= 1000 } ||
                    master.TestValues.Any(value => value is not { Length: >= 1 and <= 5 } ||
                        !value.All(char.IsAsciiLetterOrDigit))))
                throw new ArgumentException("Master.TestValues requires 1–1000 values of 1–5 ASCII letters or digits.");
        }
    }

    private static void ValidateNodes(Dictionary<string, string> nodes, IReadOnlyList<string> names,
        HashSet<ExpandedNodeId> resolved)
    {
        if (nodes is null || nodes.Count != names.Count)
            throw new ArgumentException("The node group must contain exactly the expected test variables.");
        foreach (string name in names)
        {
            if (!nodes.TryGetValue(name, out string? node) || string.IsNullOrWhiteSpace(node))
                throw new ArgumentException($"Missing node for {name}.");

            ExpandedNodeId parsed = ExpandedNodeId.Parse(node);
            if (parsed.IsNull || parsed.ServerIndex != 0 || string.IsNullOrWhiteSpace(parsed.NamespaceUri))
                throw new ArgumentException($"Use a local-server NodeId with a namespace URI for {name}.");
            if (!resolved.Add(parsed))
                throw new ArgumentException($"Duplicate node identifier for {name}.");
        }


    }
}

internal sealed record TestValues
{
    [JsonPropertyName(Settings.DateTimeName)]
    public required ushort[] DateTime { get; init; }

    [JsonPropertyName(Settings.StatusName)]
    public required ushort Status { get; init; }

    [JsonPropertyName(Settings.EnableName)]
    public required ushort Enable { get; init; }

    [JsonPropertyName(Settings.ErrorName)]
    public required ushort Error { get; init; }

    public object[] ToPayload() => [DateTime, Status, Enable, Error];

    public OpcUaWriteRequest[] ToWrites(IReadOnlyList<string> ids) =>
        [new(ids[0], DateTime.AsSpan()), new(ids[1], Status), new(ids[2], Enable), new(ids[3], Error)];
}
