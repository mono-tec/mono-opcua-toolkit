using MonoTec.OpcUa.Client;

namespace BrowseVariables;

internal static class VariableOutput
{
    public static void Write(TextWriter output, FoundVariable found)
    {
        var node = found.Node;
        var attributes = found.Attributes;
        var metadata = attributes?.Metadata;
        output.WriteLine($"BrowsePath: {found.Path}");
        output.WriteLine($"  BrowseName: {node.BrowseName}");
        output.WriteLine($"  DisplayName: {node.DisplayName}");
        output.WriteLine($"  NodeClass: {node.NodeClass}");
        output.WriteLine($"  NodeId: {node.NodeId}");
        output.WriteLine($"  ExpandedNodeId: {node.NamespaceUriNodeId}");
        string? type = attributes?.DataTypeName is { } typeName
            ? $"{typeName} ({attributes.DataTypeNodeId})" : attributes?.DataTypeNodeId;
        Attribute("DataType", type, metadata?.DataTypeStatus);
        if (attributes?.DataTypeNameStatus is { IsGood: false } nameStatus)
            Attribute("DataType BrowseName", null, nameStatus);

        string? rank = metadata?.ValueRank switch
        {
            -1 => "scalar (-1)",
            0 => "array (one or more dimensions, 0)",
            int value when value > 0 => $"array ({value})",
            int value => value.ToString(),
            _ => null
        };
        Attribute("ValueRank", rank, metadata?.ValueRankStatus);
        string? sizes = metadata?.ArrayDimensions is { } dimensions ? $"[{string.Join(", ", dimensions)}]" : null;
        Attribute("ArrayDimensions", sizes, metadata?.ArrayDimensionsStatus);
        Attribute("AccessLevel", FormatAccess(attributes?.AccessLevel), attributes?.AccessLevelStatus);
        Attribute("UserAccessLevel", FormatAccess(attributes?.UserAccessLevel), attributes?.UserAccessLevelStatus);

        void Attribute(string label, string? value, OpcUaStatus? status)
        {
            status ??= found.AttributeReadError;
            output.WriteLine(status is { } code
                ? $"  {label}: {value ?? "unavailable"} [{code} / 0x{code.Code:X8}]"
                : $"  {label}: {value ?? "unavailable"}");
        }
    }

    private static string? FormatAccess(byte? mask)
    {
        if (mask is not byte bits)
            return null;

        string access = (bits & 3) switch
        {
            1 => "Read",
            2 => "Write",
            3 => "Read / Write",
            _ => "Read: no / Write: no"
        };
        return $"{access} (0x{bits:X2})";
    }
}