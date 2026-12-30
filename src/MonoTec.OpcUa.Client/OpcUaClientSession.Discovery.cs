using Opc.Ua;
using Opc.Ua.Client;

namespace MonoTec.OpcUa.Client;

public sealed partial class OpcUaClientSession
{
    /// <summary>Browses local hierarchical targets and resolves their namespace URI from this session.</summary>
    public Task<IReadOnlyList<OpcUaDiscoveredNode>> BrowseNodesAsync(
        string nodeId, CancellationToken cancellationToken = default) =>
        RunAsync<IReadOnlyList<OpcUaDiscoveredNode>>("Browse", async token =>
        {
            var references = await CreateHierarchicalBrowser().BrowseAsync(ResolveNodeId(nodeId), token)
                .ConfigureAwait(false);
            var nodes = new List<OpcUaDiscoveredNode>();
            foreach (ReferenceDescription reference in references)
            {
                if (reference.NodeId.ServerIndex != 0)
                    continue;

                NodeId local = ExpandedNodeId.ToNodeId(reference.NodeId, session.NamespaceUris, false);
                if (local.IsNull)
                    continue;

                string? uri = session.NamespaceUris.GetString(local.NamespaceIndex);
                if (string.IsNullOrEmpty(uri))
                    continue;

                nodes.Add(new OpcUaDiscoveredNode(reference.BrowseName.Name ?? string.Empty,
                    reference.DisplayName.ToString(), local.ToString(),
                    new ExpandedNodeId(local, uri, 0).ToString(), reference.NodeClass == NodeClass.Variable));
            }
            return nodes.AsReadOnly();
        }, cancellationToken);

    /// <summary>Reads the data type, rank, and declared dimensions of a variable, preserving item statuses.</summary>
    public Task<OpcUaVariableMetadata> ReadVariableMetadataAsync(
        string nodeId, CancellationToken cancellationToken = default) =>
        RunAsync("Read variable metadata", async token =>
        {
            NodeId node = ResolveNodeId(nodeId);
            ArrayOf<ReadValueId> request = [
                new ReadValueId { NodeId = node, AttributeId = Attributes.DataType },
                new ReadValueId { NodeId = node, AttributeId = Attributes.ValueRank },
                new ReadValueId { NodeId = node, AttributeId = Attributes.ArrayDimensions }
            ];
            ReadResponse response = await session.ReadAsync(null, 0, TimestampsToReturn.Neither, request, token)
                .ConfigureAwait(false);
            ClientBase.ValidateResponse(response.Results, request);

            DataValue type = response.Results[0], rank = response.Results[1], dimensions = response.Results[2];
            string? typeName = null;
            if (StatusCode.IsGood(type.StatusCode) &&
                type.WrappedValue.AsBoxedObject(Variant.BoxingBehavior.Legacy) is NodeId dataType && !dataType.IsNull)
            {
                BuiltInType builtIn = TypeInfo.GetBuiltInType(dataType);
                typeName = builtIn == BuiltInType.Null ? dataType.ToString() : $"{builtIn} ({dataType})";
            }

            int? rankValue = StatusCode.IsGood(rank.StatusCode) &&
                rank.WrappedValue.AsBoxedObject(Variant.BoxingBehavior.Legacy) is int actualRank ? actualRank : null;
            IReadOnlyList<uint>? dimensionValues = null;
            if (StatusCode.IsGood(dimensions.StatusCode) &&
                dimensions.WrappedValue.AsBoxedObject(Variant.BoxingBehavior.Legacy) is uint[] lengths)
                dimensionValues = Array.AsReadOnly(lengths);

            return new OpcUaVariableMetadata(typeName, rankValue, dimensionValues,
                new OpcUaStatus(type.StatusCode.Code), new OpcUaStatus(rank.StatusCode.Code),
                new OpcUaStatus(dimensions.StatusCode.Code));
        }, cancellationToken);

    private Browser CreateHierarchicalBrowser() => new(session)
    {
        ReferenceTypeId = ReferenceTypeIds.HierarchicalReferences,
        BrowseDirection = BrowseDirection.Forward,
        IncludeSubtypes = true,
        ContinueUntilDone = true
    };
}

public sealed record OpcUaDiscoveredNode(
    string BrowseName, string DisplayName, string NodeId, string NamespaceUriNodeId, bool IsVariable);

public sealed record OpcUaVariableMetadata(
    string? DataType, int? ValueRank, IReadOnlyList<uint>? ArrayDimensions,
    OpcUaStatus DataTypeStatus, OpcUaStatus ValueRankStatus, OpcUaStatus ArrayDimensionsStatus);
