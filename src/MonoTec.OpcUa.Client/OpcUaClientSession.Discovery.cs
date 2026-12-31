using Opc.Ua;
using Opc.Ua.Client;

namespace MonoTec.OpcUa.Client;

public sealed partial class OpcUaClientSession
{
    /// <summary>Browses local hierarchical targets and resolves their namespace URI from this session.</summary>
    public Task<IReadOnlyList<OpcUaDiscoveredNode>> BrowseNodesAsync(
        string nodeId, CancellationToken cancellationToken = default) =>
        RunAsync("Browse", async token =>
        {
            var references = await CreateHierarchicalBrowser().BrowseAsync(ResolveNodeId(nodeId), token)
                .ConfigureAwait(false);
            return ResolveBrowseReferences(references.ToArray() ?? []);
        }, cancellationToken);

    /// <summary>Returns up to the requested number of hierarchical references and releases any unused continuation point.</summary>
    public Task<OpcUaBrowseResult> BrowseNodesLimitedAsync(string nodeId, int maxReferences,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxReferences);
        return RunAsync("Browse", async token =>
        {
            ArrayOf<BrowseDescription> request =
            [
                new BrowseDescription
                {
                    NodeId = ResolveNodeId(nodeId),
                    BrowseDirection = BrowseDirection.Forward,
                    ReferenceTypeId = ReferenceTypeIds.HierarchicalReferences,
                    IncludeSubtypes = true,
                    ResultMask = (uint)BrowseResultMask.All
                }
            ];
            BrowseResponse response = await session.BrowseAsync(null, null, (uint)maxReferences, request, token)
                .ConfigureAwait(false);
            ClientBase.ValidateResponse(response.Results, request);

            var (references, truncated) = await ReadBrowsePagesAsync(response.Results[0], maxReferences,
                async (point, release, requestToken) =>
                {
                    ArrayOf<ByteString> points = [point];
                    BrowseNextResponse next = await session.BrowseNextAsync(null, release, points, requestToken)
                        .ConfigureAwait(false);
                    if (release)
                        return new BrowseResult();
                    ClientBase.ValidateResponse(next.Results, points);
                    return next.Results[0];
                }, token).ConfigureAwait(false);
            return new OpcUaBrowseResult(ResolveBrowseReferences(references), truncated);
        }, cancellationToken);
    }

    internal static async Task<(IReadOnlyList<ReferenceDescription> References, bool Truncated)> ReadBrowsePagesAsync(
        BrowseResult page, int maxReferences, Func<ByteString, bool, CancellationToken, Task<BrowseResult>> next,
        CancellationToken cancellationToken)
    {
        var references = new List<ReferenceDescription>();
        ByteString continuation = page.ContinuationPoint;
        try
        {
            while (true)
            {
                if (!StatusCode.IsGood(page.StatusCode))
                    throw new ServiceResultException(page.StatusCode);

                int remaining = maxReferences - references.Count;
                for (int index = 0; index < Math.Min(remaining, page.References.Count); index++)
                    references.Add(page.References[index]);
                bool more = continuation.Length > 0;
                if (references.Count == maxReferences || !more)
                    return (references, page.References.Count > remaining || more);

                page = await next(continuation, false, cancellationToken).ConfigureAwait(false);
                continuation = page.ContinuationPoint;
            }
        }
        finally
        {
            if (continuation.Length > 0)
            {
                // Cleanup uses its own budget even when the Browse request timed out or was canceled.
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try
                {
                    await next(continuation, true, cleanup.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is ServiceResultException or OperationCanceledException or TimeoutException)
                {
                    // The session will release any remaining points on close.
                }
            }
        }
    }

    private IReadOnlyList<OpcUaDiscoveredNode> ResolveBrowseReferences(IEnumerable<ReferenceDescription> references)
    {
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
                new ExpandedNodeId(local, uri, 0).ToString(), reference.NodeClass == NodeClass.Variable)
            {
                NodeClass = reference.NodeClass.ToString()
            });
        }

        return nodes.AsReadOnly();
    }

    /// <summary>Reads the data type, rank, and declared dimensions of a variable, preserving item statuses.</summary>
    public Task<OpcUaVariableMetadata> ReadVariableMetadataAsync(
        string nodeId, CancellationToken cancellationToken = default) =>
        RunAsync("Read variable metadata", async token =>
        {
            var values = await ReadAttributesAsync(ResolveNodeId(nodeId),
                [Attributes.DataType, Attributes.ValueRank, Attributes.ArrayDimensions], token).ConfigureAwait(false);
            return DecodeVariableMetadata(values);
        }, cancellationToken);

    /// <summary>Reads Variable attributes used in address-space discovery, including access for the active user.</summary>
    public Task<OpcUaVariableAttributes> ReadVariableAttributesAsync(
        string nodeId, CancellationToken cancellationToken = default) =>
        RunAsync("Read variable attributes", async token =>
        {
            var values = await ReadAttributesAsync(ResolveNodeId(nodeId),
                [Attributes.DataType, Attributes.ValueRank, Attributes.ArrayDimensions, Attributes.AccessLevel,
                    Attributes.UserAccessLevel], token).ConfigureAwait(false);
            OpcUaVariableMetadata metadata = DecodeVariableMetadata(values);
            NodeId? typeId = ReadDataTypeId(values[0]);
            string? typeName = null;
            OpcUaStatus? typeNameStatus = null;

            if (typeId is { } id)
            {
                BuiltInType builtIn = TypeInfo.GetBuiltInType(id);
                if (builtIn != BuiltInType.Null)
                    typeName = builtIn.ToString();
                else
                {
                    try
                    {
                        var type = (await ReadAttributesAsync(id, [Attributes.BrowseName], token).ConfigureAwait(false))[0];
                        typeName = ReadAttribute<QualifiedName>(type)?.Name;
                        typeNameStatus = new OpcUaStatus(type.StatusCode.Code);
                    }
                    catch (ServiceResultException ex)
                    {
                        token.ThrowIfCancellationRequested();
                        typeNameStatus = new OpcUaStatus(ex.StatusCode.Code);
                    }
                }
            }

            return new OpcUaVariableAttributes(metadata, typeId?.ToString(), typeName, typeNameStatus,
                ReadAttribute<byte>(values[3]), new OpcUaStatus(values[3].StatusCode.Code),
                ReadAttribute<byte>(values[4]), new OpcUaStatus(values[4].StatusCode.Code));
        }, cancellationToken);

    private async Task<ArrayOf<DataValue>> ReadAttributesAsync(NodeId nodeId, uint[] attributes,
        CancellationToken cancellationToken)
    {
        ArrayOf<ReadValueId> request = attributes.Select(attribute =>
            new ReadValueId { NodeId = nodeId, AttributeId = attribute }).ToArray();
        ReadResponse response = await session.ReadAsync(null, 0, TimestampsToReturn.Neither, request, cancellationToken)
            .ConfigureAwait(false);
        ClientBase.ValidateResponse(response.Results, request);
        return response.Results;
    }

    private static OpcUaVariableMetadata DecodeVariableMetadata(ArrayOf<DataValue> values)
    {
        DataValue type = values[0], rank = values[1], dimensions = values[2];
        string? typeName = null;
        if (ReadDataTypeId(type) is { } dataType)
        {
            BuiltInType builtIn = TypeInfo.GetBuiltInType(dataType);
            typeName = builtIn == BuiltInType.Null ? dataType.ToString() : $"{builtIn} ({dataType})";
        }

        IReadOnlyList<uint>? dimensionValues = StatusCode.IsGood(dimensions.StatusCode) &&
            dimensions.WrappedValue.AsBoxedObject(Variant.BoxingBehavior.Legacy) is uint[] lengths
            ? Array.AsReadOnly(lengths) : null;

        return new OpcUaVariableMetadata(typeName, ReadAttribute<int>(rank), dimensionValues,
            new OpcUaStatus(type.StatusCode.Code), new OpcUaStatus(rank.StatusCode.Code),
            new OpcUaStatus(dimensions.StatusCode.Code));
    }

    private static T? ReadAttribute<T>(DataValue value) where T : struct =>
        StatusCode.IsGood(value.StatusCode) && value.WrappedValue.AsBoxedObject(Variant.BoxingBehavior.Legacy) is T typed
            ? typed : null;

    private static NodeId? ReadDataTypeId(DataValue value) =>
        StatusCode.IsGood(value.StatusCode) &&
        value.WrappedValue.AsBoxedObject(Variant.BoxingBehavior.Legacy) is NodeId id && !id.IsNull ? id : null;

    private Browser CreateHierarchicalBrowser() => new(session)
    {
        ReferenceTypeId = ReferenceTypeIds.HierarchicalReferences,
        BrowseDirection = BrowseDirection.Forward,
        IncludeSubtypes = true,
        ContinueUntilDone = true
    };
}

public sealed record OpcUaDiscoveredNode(
    string BrowseName, string DisplayName, string NodeId, string NamespaceUriNodeId, bool IsVariable)
{
    public string NodeClass { get; init; } = IsVariable ? "Variable" : "Object";
}

public sealed record OpcUaBrowseResult(IReadOnlyList<OpcUaDiscoveredNode> Nodes, bool Truncated);

public sealed record OpcUaVariableMetadata(
    string? DataType, int? ValueRank, IReadOnlyList<uint>? ArrayDimensions,
    OpcUaStatus DataTypeStatus, OpcUaStatus ValueRankStatus, OpcUaStatus ArrayDimensionsStatus);

public sealed record OpcUaVariableAttributes(
    OpcUaVariableMetadata Metadata, string? DataTypeNodeId, string? DataTypeName, OpcUaStatus? DataTypeNameStatus,
    byte? AccessLevel, OpcUaStatus AccessLevelStatus, byte? UserAccessLevel, OpcUaStatus UserAccessLevelStatus);