using MonoTec.OpcUa.Client;

namespace BrowseVariables;

internal static class Discovery
{
    public static async Task<OpcUaDiscoveredNode> FindPlcAsync(string objectsId, string plcName,
        Func<string, Task<IReadOnlyList<OpcUaDiscoveredNode>>> browse)
    {
        var roots = await browse(objectsId);
        var matches = roots.Where(node => !node.IsVariable && node.BrowseName == plcName)
            .DistinctBy(node => node.NamespaceUriNodeId).ToArray();
        if (matches.Length != 1)
        {
            throw new InvalidOperationException(matches.Length == 0
                ? $"PLC object '{plcName}' was not found directly below Objects."
                : $"Multiple '{plcName}' candidates. Set PlcNodeId to one of: {string.Join(", ", matches.Select(x => x.NamespaceUriNodeId))}");
        }
        return matches[0];
    }

    public static async Task<DiscoveryResult> ExploreAsync(string plcNodeId, int maxDepth, int maxBrowseNodes,
        Func<string, Task<IReadOnlyList<OpcUaDiscoveredNode>>> browse)
    {
        // 循環参照にも対応し、同じノードを繰り返し探索しない。
        var visited = new HashSet<string>(StringComparer.Ordinal) { plcNodeId };
        var pending = new Queue<(string Id, string Path, int Depth)>();
        var variables = new List<FoundVariable>();
        pending.Enqueue((plcNodeId, string.Empty, 0));
        bool limited = false;
        int browsed = 0;

        while (pending.Count != 0 && browsed < maxBrowseNodes)
        {
            var (id, parentPath, depth) = pending.Dequeue();
            IReadOnlyList<OpcUaDiscoveredNode> references = await browse(id);
            browsed++;
            foreach (var child in references)
            {
                if (!visited.Add(child.NamespaceUriNodeId))
                    continue;

                string nodePath = string.IsNullOrEmpty(parentPath)
                    ? child.BrowseName
                    : $"{parentPath}/{child.BrowseName}";
                if (child.IsVariable)
                    variables.Add(new FoundVariable(child, nodePath));

                if (depth + 1 < maxDepth)
                    pending.Enqueue((child.NamespaceUriNodeId, nodePath, depth + 1));
                else
                    limited = true;
            }
        }

        return new DiscoveryResult(variables, limited || pending.Count != 0);
    }
}

internal sealed record FoundVariable(OpcUaDiscoveredNode Node, string Path);
internal sealed record DiscoveryResult(IReadOnlyList<FoundVariable> Variables, bool Limited);
