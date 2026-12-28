using Opc.Ua;

namespace MonoTec.OpcUa.Client;

/// <summary>The complete 32-bit OPC UA status returned by the server.</summary>
public readonly record struct OpcUaStatus(uint Code)
{
    public bool IsGood => StatusCode.IsGood(Code);

    public bool IsUncertain => StatusCode.IsUncertain(Code);

    public bool IsBad => StatusCode.IsBad(Code);

    public override string ToString() => ((StatusCode)Code).ToString();
}
