using Opc.Ua;

namespace MonoTec.OpcUa.Client;

/// <summary>A typed write to a node's Value attribute.</summary>
public sealed class OpcUaWriteRequest
{
    public OpcUaWriteRequest(string nodeId, ushort value) : this(nodeId, new Variant(value)) { }

    public OpcUaWriteRequest(string nodeId, bool value) : this(nodeId, new Variant(value)) { }

    public OpcUaWriteRequest(string nodeId, ReadOnlySpan<ushort> value)
        : this(nodeId, new Variant((ArrayOf<ushort>)value.ToArray())) { }

    public OpcUaWriteRequest(string nodeId, ReadOnlySpan<string> value)
        : this(nodeId, new Variant((ArrayOf<string>)value.ToArray())) { }

    private OpcUaWriteRequest(string nodeId, Variant value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        NodeId = nodeId;
        Value = value;
    }

    public string NodeId { get; }

    internal Variant Value { get; }
}
