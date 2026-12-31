using MonoTec.OpcUa.Client;

namespace BrowseVariables;

internal static class Discovery
{
    public static async Task<OpcUaDiscoveredNode> FindPlcAsync(string objectsId, string plcName,
        Func<string, Task<IReadOnlyList<OpcUaDiscoveredNode>>> browse)
    {
        var roots = await browse(objectsId);
        var matches = roots.Where(node => node.NodeClass == "Object" && node.BrowseName == plcName)
            .DistinctBy(node => node.NodeId).ToArray();
        if (matches.Length != 1)
        {
            throw new InvalidOperationException(matches.Length == 0
                ? $"PLC object '{plcName}' was not found directly below Objects."
                : $"Multiple '{plcName}' candidates. Set PlcNodeId to one of: {string.Join(", ", matches.Select(x => x.NamespaceUriNodeId))}");
        }
        return matches[0];
    }

    public static async Task<DiscoveryResult> ExploreAsync(string plcNodeId, int maxDepth, int maxBrowseNodes,
        bool expandArrayElements, Func<string, int, Task<OpcUaBrowseResult>> browse,
        Func<string, Task<OpcUaVariableAttributes>> readAttributes)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { plcNodeId };
        var pending = new Queue<(string Id, string Path, int Depth)>();
        var variables = new List<FoundVariable>();
        var issues = new List<string>();
        pending.Enqueue((plcNodeId, string.Empty, 0));
        bool depthLimited = false;
        bool nodeLimited = false;
        int discovered = 0;

        while (pending.TryDequeue(out var parent) && !nodeLimited)
        {
            bool atDepthLimit = parent.Depth == maxDepth;
            int limit = atDepthLimit ? 1 : maxBrowseNodes - discovered + 1;
            OpcUaBrowseResult children;
            try
            {
                children = await browse(parent.Id, limit);
            }
            catch (OpcUaOperationException ex)
            {
                issues.Add($"{(parent.Path.Length == 0 ? parent.Id : parent.Path)}: Browse failed ({ex.Status} / 0x{ex.Status.Code:X8}).");
                continue;
            }

            if (atDepthLimit)
            {
                depthLimited |= children.Truncated || children.Nodes.Any(node => !visited.Contains(node.NamespaceUriNodeId));
                continue;
            }

            foreach (OpcUaDiscoveredNode child in children.Nodes)
            {
                if (!visited.Add(child.NamespaceUriNodeId))
                    continue;

                if (discovered == maxBrowseNodes)
                {
                    nodeLimited = true;
                    break;
                }

                discovered++;
                string path = parent.Path.Length == 0 ? child.BrowseName : $"{parent.Path}/{child.BrowseName}";
                if (child.IsVariable)
                {
                    OpcUaVariableAttributes? attributes = null;
                    OpcUaStatus? readError = null;
                    try
                    {
                        attributes = await readAttributes(child.NamespaceUriNodeId);
                    }
                    catch (OpcUaOperationException ex)
                    {
                        readError = ex.Status;
                        issues.Add($"{path}: attribute Read failed ({ex.Status} / 0x{ex.Status.Code:X8}).");
                    }

                    variables.Add(new FoundVariable(child, path, attributes, readError));
                    if (!expandArrayElements)
                    {
                        if (attributes?.Metadata.ValueRank >= 0 || attributes?.Metadata.ArrayDimensions is { Count: > 0 })
                            continue;
                        if (attributes?.Metadata.ValueRank != -1)
                        {
                            issues.Add($"{path}: unknown array rank; child Browse skipped. Enable ExpandArrayElements to inspect it.");
                            continue;
                        }
                    }
                }

                pending.Enqueue((child.NamespaceUriNodeId, path, parent.Depth + 1));
            }

            nodeLimited |= children.Truncated;
        }

        return new DiscoveryResult(variables, depthLimited, nodeLimited, issues);
    }
}

internal sealed record FoundVariable(OpcUaDiscoveredNode Node, string Path, OpcUaVariableAttributes? Attributes, OpcUaStatus? AttributeReadError);

internal sealed record DiscoveryResult(IReadOnlyList<FoundVariable> Variables, bool DepthLimited, bool NodeLimited,
    IReadOnlyList<string> Issues)
{
    public bool Limited => DepthLimited || NodeLimited;
    public bool Incomplete => Limited || Issues.Count > 0;
}