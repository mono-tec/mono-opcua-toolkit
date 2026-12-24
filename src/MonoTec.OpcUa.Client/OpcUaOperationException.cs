using Opc.Ua;

namespace MonoTec.OpcUa.Client;

/// <summary>An OPC UA service failed before an item result could be returned.</summary>
public sealed class OpcUaOperationException : Exception
{
    internal OpcUaOperationException(string operation, ServiceResultException cause)
        : base($"OPC UA {operation} failed ({cause.StatusCode}).", cause)
    {
        Status = new OpcUaStatus(cause.StatusCode.Code);
    }

    public OpcUaStatus Status { get; }
}
