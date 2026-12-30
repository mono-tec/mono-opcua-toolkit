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
    public required Dictionary<string, string> Nodes { get; init; }
    public bool EnableWrites { get; init; }
    public bool UseBatchWrite { get; init; } = true;
    public TestValues? TestValues { get; init; }

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Connection);
        _ = Connection.Validate();
        ArgumentNullException.ThrowIfNull(Nodes);

        if (Nodes.Count != Names.Count)
            throw new ArgumentException("Nodes must contain the five test variables.");

        // 名前空間インデックスを保存せず、別変数に同じノードを割り当てない。
        var resolved = new HashSet<ExpandedNodeId>();
        foreach (string name in Names)
        {
            if (!Nodes.TryGetValue(name, out string? node) || string.IsNullOrWhiteSpace(node))
                throw new ArgumentException($"Missing node for {name}.");

            ExpandedNodeId parsed = ExpandedNodeId.Parse(node);
            if (parsed.IsNull || parsed.ServerIndex != 0 || string.IsNullOrWhiteSpace(parsed.NamespaceUri))
                throw new ArgumentException($"Use a local-server NodeId with a namespace URI for {name}.");
            if (!resolved.Add(parsed))
                throw new ArgumentException($"Duplicate node identifier for {name}.");
        }

        if (EnableWrites && TestValues?.DateTime is not { Length: 8 })
            throw new ArgumentException("Writes require all four TestValues, including eight UInt16 values for auPcDateTime.");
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
