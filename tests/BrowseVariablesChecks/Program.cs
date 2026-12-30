using BrowseVariables;
using MonoTec.OpcUa.Client;
using Opc.Ua;

var namespaces = new NamespaceTable();
ushort index = (ushort)namespaces.GetIndexOrAppend("urn:test:variables");
var native = new NodeId("uPcStatus", index);
string portable = new ExpandedNodeId(native, "urn:test:variables", 0).ToString();
Check(portable.StartsWith("nsu=", StringComparison.Ordinal) &&
    ExpandedNodeId.ToNodeId(ExpandedNodeId.Parse(portable), namespaces, false) == native,
    "namespace URI identifier round trip");

var plc = Node("PLC", "nsu=urn:test:plc;i=12");
var folder = Node("GlobalVariables", "nsu=urn:test:plc;i=13");
var value = Node("uPcStatus", "nsu=urn:test:variables;s=uPcStatus", isVariable: true);
var extra = Node("bPcHeartbeat", "nsu=urn:test:variables;s=bPcHeartbeat", isVariable: true);
var graph = new Dictionary<string, IReadOnlyList<OpcUaDiscoveredNode>>
{
    ["i=85"] = [Node("Server", "nsu=urn:test:server;i=5"), plc],
    [plc.NamespaceUriNodeId] = [folder, extra],
    [folder.NamespaceUriNodeId] = [plc, value, extra]
};
int calls = 0;
Task<IReadOnlyList<OpcUaDiscoveredNode>> Browse(string id)
{
    calls++;
    return Task.FromResult(graph.GetValueOrDefault(id, Array.Empty<OpcUaDiscoveredNode>()));
}

var foundPlc = await Discovery.FindPlcAsync("i=85", "PLC", Browse);
Check(foundPlc == plc, "PLC selected by name independent of NodeId");
var found = await Discovery.ExploreAsync(plc.NamespaceUriNodeId, 8, 50, Browse);
Check(!found.Limited && calls == 5 && found.Variables.Count == 2 &&
    found.Variables.Any(v => v.Path == "GlobalVariables/uPcStatus"), "cycles and duplicate references");
var depth = await Discovery.ExploreAsync(plc.NamespaceUriNodeId, 1, 50, Browse);
Check(depth.Limited && depth.Variables.Single().Node == extra, "bounded browse depth");
Check((await Discovery.ExploreAsync(plc.NamespaceUriNodeId, 8, 1, Browse)).Limited, "bounded browse count");

graph["i=85"] = [plc, Node("PLC", "nsu=urn:test:plc2;i=33")];
try
{
    await Discovery.FindPlcAsync("i=85", "PLC", Browse);
    throw new Exception("Ambiguous PLC was selected.");
}
catch (InvalidOperationException ex) when (ex.Message.Contains("Multiple", StringComparison.Ordinal)) { }

Console.WriteLine("Passed BrowseVariables offline checks.");

static OpcUaDiscoveredNode Node(string name, string expanded, bool isVariable = false) =>
    new(name, name, expanded, expanded, isVariable);

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
}
