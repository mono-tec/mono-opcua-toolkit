using System.Text.Json;

namespace BrowseVariables;

internal static class ConfigurationOutput
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static readonly (string Key, string Path)[] PcMembers =
    [
        ("auPcDateTime", "stOpcUaReceive/stPcMonitor/auDateTime"),
        ("uPcStatus", "stOpcUaReceive/stPcMonitor/uStatus"),
        ("uPcStatusEnable", "stOpcUaReceive/stPcMonitor/uStatusEnable"),
        ("uPcStatusError", "stOpcUaReceive/stPcMonitor/uStatusError"),
        ("bPcHeartbeat", "stOpcUaReceive/stPcMonitor/bHeartbeat")
    ];

    private static readonly (string Key, string Path)[] MasterMembers =
    [
        ("Values", "stOpcUaReceive/stMasterImport/asValues"),
        ("Count", "stOpcUaReceive/stMasterImport/uCount"),
        ("Request", "stOpcUaReceive/stMasterImport/bUpdateRequest"),
        ("Complete", "stOpcUaSend/stMasterImport/bUpdateComplete"),
        ("Status", "stOpcUaSend/stMasterImport/uUpdateStatus")
    ];

    public static void Write(TextWriter output, TextWriter diagnostics, DiscoveryResult result)
    {
        output.WriteLine("Browse variable catalog:");
        output.WriteLine(JsonSerializer.Serialize(new
        {
            Complete = !result.Incomplete,
            Variables = result.Variables.Select(v => new
            {
                BrowsePath = v.Path,
                v.Node.BrowseName,
                ExpandedNodeId = v.Node.NamespaceUriNodeId
            })
        }, JsonOptions));

        if (result.Incomplete)
            return;

        var pc = Map(result.Variables, PcMembers, diagnostics);
        var master = Map(result.Variables, MasterMembers, diagnostics);
        if (pc is not null || master is not null)
        {
            var settings = new Dictionary<string, object>();
            if (pc is not null)
                settings.Add("Nodes", pc);
            if (master is not null)
                settings.Add("Master", new { Nodes = master });
            output.WriteLine("Structured ReadWriteVariables settings:");
            output.WriteLine(JsonSerializer.Serialize(settings, JsonOptions));
        }

        var legacy = Map(result.Variables, PcMembers.Select(member => (member.Key, member.Key)), diagnostics, legacy: true);
        if (legacy is not null)
        {
            output.WriteLine("ReadWriteVariables Nodes:");
            output.WriteLine(JsonSerializer.Serialize(new { Nodes = legacy }, JsonOptions));
        }
    }

    private static Dictionary<string, string>? Map(IReadOnlyList<FoundVariable> variables,
        IEnumerable<(string Key, string Path)> members, TextWriter diagnostics, bool legacy = false)
    {
        var nodes = new Dictionary<string, string>();
        bool hasMatch = false;
        var problems = new List<string>();
        foreach (var (key, path) in members)
        {
            var matches = variables.Where(v => legacy ? v.Node.BrowseName == path :
                v.Path == path || v.Path.EndsWith("/" + path, StringComparison.Ordinal)).ToArray();
            hasMatch |= matches.Length > 0;
            if (matches.Length == 1)
                nodes.Add(key, matches[0].Node.NamespaceUriNodeId);
            else
                problems.Add($"Expected one node for '{path}'; found {matches.Length}.");
        }

        if (hasMatch)
            foreach (string problem in problems)
                diagnostics.WriteLine(problem);
        return problems.Count == 0 ? nodes : null;
    }
}