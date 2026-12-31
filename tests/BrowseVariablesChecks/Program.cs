using BrowseVariables;
using MonoTec.OpcUa.Client;
using Opc.Ua;

const string variableUri = "urn:test:variables";
var namespaces = new NamespaceTable();
ushort index = (ushort)namespaces.GetIndexOrAppend(variableUri);
var native = new NodeId("opaque-date-412", index);
string portable = new ExpandedNodeId(native, variableUri, 0).ToString();
Check(portable.StartsWith("nsu=", StringComparison.Ordinal) &&
    ExpandedNodeId.ToNodeId(ExpandedNodeId.Parse(portable), namespaces, false) == native,
    "namespace URI identifier round trip");

var plc = Node("PLC", "i=12");
var folder = Node("GlobalVars", "i=13");
var receive = Node("stOpcUaReceive", "s=receive", true);
var send = Node("stOpcUaSend", "s=send");
var pc = Node("stPcMonitor", "s=opaque-pc", true);
var master = Node("stMasterImport", "s=opaque-master", true);
var date = new OpcUaDiscoveredNode("auDateTime", "PC Date and Time", native.ToString(), portable, true);
var status = Node("uStatus", "s=status-property", true);
var values = Node("asValues", "s=opaque-values", true);
var count = Node("uCount", "s=opaque-count", true);
var complete = Node("bUpdateComplete", "s=done-property", true);
var legacyBit = Node("bPcHeartbeat", "s=old-bit", true);
var legacyArray = Node("auPcDateTime", "s=old-date", true);
var elements = Enumerable.Range(0, 1000).Select(number => Node($"[{number}]", $"s=opaque-element-{number}", true)).ToArray();
var graph = new Dictionary<string, IReadOnlyList<OpcUaDiscoveredNode>>
{
    ["i=85"] = [Node("Server", "i=5"), plc],
    [plc.NamespaceUriNodeId] = [folder, legacyBit, legacyArray],
    [folder.NamespaceUriNodeId] = [plc, receive, send, legacyBit],
    [receive.NamespaceUriNodeId] = [pc, master],
    [send.NamespaceUriNodeId] = [complete],
    [pc.NamespaceUriNodeId] = [date, status],
    [master.NamespaceUriNodeId] = [values, count],
    [values.NamespaceUriNodeId] = elements
};

var calls = new List<string>();
var reads = new List<string>();
Task<OpcUaBrowseResult> BrowseChildren(string id, int maxReferences)
{
    calls.Add(id);
    var children = graph.GetValueOrDefault(id, Array.Empty<OpcUaDiscoveredNode>());
    return Task.FromResult(new OpcUaBrowseResult(children.Take(maxReferences).ToArray(), children.Count > maxReferences));
}

Task<OpcUaVariableAttributes> ReadAttributes(string id)
{
    reads.Add(id);
    return Task.FromResult(id switch
    {
        _ when id == receive.NamespaceUriNodeId => Attributes("ns=2;i=30", "ReceiveStructure", -1),
        _ when id == date.NamespaceUriNodeId || id == legacyArray.NamespaceUriNodeId =>
            Attributes("i=5", "UInt16", 1, [8]),
        _ when id == values.NamespaceUriNodeId => Attributes("i=12", "String", 1, [1000]),
        _ when id == status.NamespaceUriNodeId => Attributes("i=5", "UInt16", -1, userAccess: null,
            userStatus: StatusCodes.BadUserAccessDenied.Code),
        _ when id == complete.NamespaceUriNodeId => Attributes("i=1", "Boolean", -1, access: 1, userAccess: 1),
        _ => Attributes("i=5", "UInt16", -1)
    });
}

var foundPlc = await Discovery.FindPlcAsync("i=85", "PLC", async id => (await BrowseChildren(id, 20)).Nodes);
Check(foundPlc == plc, "PLC selected by name independent of NodeId");
var found = await Discovery.ExploreAsync(plc.NamespaceUriNodeId, 10, 20, false, BrowseChildren, ReadAttributes);
Check(!found.Incomplete && found.Variables.Count == 10, "all Variable nodes below PLC are found without array elements");
Check(calls.Distinct().Count() == calls.Count && reads.Distinct().Count() == reads.Count,
    "cycles and duplicate references are explored and read only once");
Check(!calls.Contains(values.NamespaceUriNodeId) && !calls.Contains(legacyArray.NamespaceUriNodeId) &&
    reads.Contains(values.NamespaceUriNodeId) && reads.Contains(legacyArray.NamespaceUriNodeId),
    "1000-element and legacy arrays are read but their children are not browsed");

var foundDate = found.Variables.Single(variable => variable.Node == date);
Check(foundDate.Path == "GlobalVars/stOpcUaReceive/stPcMonitor/auDateTime" &&
    foundDate.Node.NamespaceUriNodeId == portable && foundDate.Attributes?.Metadata.ArrayDimensions?.SequenceEqual([8u]) == true,
    "nested member has original server NodeId and array dimensions");
Check(found.Variables.Single(variable => variable.Node == values).Attributes?.Metadata.ArrayDimensions?.Single() == 1000 &&
    found.Variables.Single(variable => variable.Node == receive).Attributes?.DataTypeName == "ReceiveStructure",
    "array metadata and custom data type name");
Check(found.Variables.Single(variable => variable.Node == status).Attributes?.UserAccessLevelStatus.Code ==
    StatusCodes.BadUserAccessDenied.Code && found.Variables.Any(variable => variable.Node == count),
    "bad attribute status retained without stopping other variables");

using var output = new StringWriter();
VariableOutput.Write(output, foundDate);
VariableOutput.Write(output, found.Variables.Single(variable => variable.Node == status));
VariableOutput.Write(output, found.Variables.Single(variable => variable.Node == complete));
string rendered = output.ToString();
Check(rendered.Contains("BrowsePath: GlobalVars/stOpcUaReceive/stPcMonitor/auDateTime") &&
    rendered.Contains($"ExpandedNodeId: {portable}") && rendered.Contains("DisplayName: PC Date and Time") &&
    rendered.Contains("NodeClass: Variable") && rendered.Contains("DataType: UInt16 (i=5)") &&
    rendered.Contains("ArrayDimensions: [8]") && rendered.Contains("AccessLevel: Read / Write (0x03)") &&
    rendered.Contains("UserAccessLevel: Read (0x01)") && rendered.Contains("BadUserAccessDenied") &&
    rendered.Contains("0x801F0000"), "console output includes paths, types, permissions and status codes");

calls.Clear();
reads.Clear();
var truncated = await Discovery.ExploreAsync(plc.NamespaceUriNodeId, 10, 20, true, BrowseChildren, ReadAttributes);
Check(truncated.NodeLimited && truncated.Incomplete && truncated.Variables.Count == 18 &&
    calls.Contains(values.NamespaceUriNodeId), "1000-element expansion is stopped by the discovery limit");
var expanded = await Discovery.ExploreAsync(plc.NamespaceUriNodeId, 10, 5000, true, BrowseChildren, ReadAttributes);
Check(!expanded.Incomplete && expanded.Variables.Count == 1010 &&
    expanded.Variables.Any(variable => variable.Node == elements[^1]), "all 1000 elements are available when opted in");

var depth = await Discovery.ExploreAsync(plc.NamespaceUriNodeId, 1, 50, false, BrowseChildren, ReadAttributes);
Check(depth.DepthLimited && !depth.NodeLimited && depth.Variables.Count == 2, "detect actual references beyond depth");
var exactDepth = await Discovery.ExploreAsync(plc.NamespaceUriNodeId, 4, 50, false, BrowseChildren, ReadAttributes);
Check(!exactDepth.Limited, "leaf at exact depth is complete");
var exactCount = await Discovery.ExploreAsync(plc.NamespaceUriNodeId, 10, 12, false, BrowseChildren, ReadAttributes);
Check(!exactCount.Limited && exactCount.Variables.Count == 10, "exact discovery limit without hidden nodes is complete");

Task<OpcUaVariableAttributes> MissingAttributes(string id) => id == receive.NamespaceUriNodeId
    ? Task.FromException<OpcUaVariableAttributes>(new OpcUaOperationException("Read",
        new ServiceResultException(StatusCodes.BadNodeIdUnknown)))
    : ReadAttributes(id);
var partial = await Discovery.ExploreAsync(plc.NamespaceUriNodeId, 10, 50, false, BrowseChildren, MissingAttributes);
Check(partial.Incomplete && partial.Variables.Any(variable => variable.Node == complete) &&
    partial.Variables.Single(variable => variable.Node == receive).AttributeReadError?.Code == StatusCodes.BadNodeIdUnknown.Code,
    "failed service Read is reported and other branches continue");
var continueUnknown = await Discovery.ExploreAsync(plc.NamespaceUriNodeId, 10, 5000, true, BrowseChildren, MissingAttributes);
Check(continueUnknown.Variables.Any(variable => variable.Node == date), "expanded mode can inspect an unknown-rank variable");

graph["i=85"] = [plc, Node("PLC", "i=33")];
try
{
    await Discovery.FindPlcAsync("i=85", "PLC", async id => (await BrowseChildren(id, 20)).Nodes);
    throw new Exception("Ambiguous PLC was selected.");
}
catch (InvalidOperationException ex) when (ex.Message.Contains("Multiple", StringComparison.Ordinal)) { }

var cp = ByteString.From(new byte[] { 1 });
var cp2 = ByteString.From(new byte[] { 2 });
var first = Page(cp, "one");
var requests = new List<(ByteString Point, bool Release)>();
Task<BrowseResult> Next(ByteString point, bool release, CancellationToken _)
{
    requests.Add((point, release));
    return Task.FromResult(release ? new BrowseResult() :
        point.Equals(cp) ? Page(cp2, "two") : Page(ByteString.Empty, "three"));
}

var completePages = await OpcUaClientSession.ReadBrowsePagesAsync(first, 3, Next, default);
Check(!completePages.Truncated && completePages.References.Count == 3 &&
    requests.SequenceEqual([(cp, false), (cp2, false)]), "BrowseNext drains continuation points");
requests.Clear();
var cappedPages = await OpcUaClientSession.ReadBrowsePagesAsync(first, 2, Next, default);
Check(cappedPages.Truncated && cappedPages.References.Count == 2 &&
    requests.SequenceEqual([(cp, false), (cp2, true)]), "unused continuation point released at the limit");
requests.Clear();
using var cancellation = new CancellationTokenSource();
cancellation.Cancel();
try
{
    await OpcUaClientSession.ReadBrowsePagesAsync(first, 2, (point, release, token) =>
    {
        if (!release)
            token.ThrowIfCancellationRequested();
        Check(!token.IsCancellationRequested, "continuation cleanup uses an independent token");
        return Next(point, release, token);
    }, cancellation.Token);
    throw new Exception("Canceled browse completed.");
}
catch (OperationCanceledException) { }
Check(requests.SequenceEqual([(cp, true)]), "unused continuation point released on cancellation");

// Several nodes have the same BrowseName. Only the expected path may populate the ready-to-use mapping.
var pcDateExport = new FoundVariable(Node("auDateTime", "s=server-issued-42", true),
    "GlobalVars/stOpcUaReceive/stPcMonitor/auDateTime", null, null);
var pcExport = new[] { pcDateExport }.Concat(new[] { "uStatus", "uStatusEnable", "uStatusError", "bHeartbeat" }
    .Select(name => new FoundVariable(Node(name, $"s=opaque-{name}", true),
        $"GlobalVars/stOpcUaReceive/stPcMonitor/{name}", null, null)));
var masterExport = new[] { "asValues", "uCount", "bUpdateRequest", "bUpdateComplete", "uUpdateStatus" }
    .Select((name, offset) => new FoundVariable(Node(name, $"s=master-{offset}", true),
        $"GlobalVars/{(offset < 3 ? "stOpcUaReceive" : "stOpcUaSend")}/stMasterImport/{name}", null, null));
var legacyExport = new[] { "auPcDateTime", "uPcStatus", "uPcStatusEnable", "uPcStatusError", "bPcHeartbeat" }
    .Select(name => new FoundVariable(Node(name, $"s=legacy-{name}", true), $"GlobalVars/{name}", null, null));
var unrelated = new FoundVariable(Node("auDateTime", "s=unrelated", true), "GlobalVars/Other/auDateTime", null, null);
var discovery = new DiscoveryResult(pcExport.Concat(masterExport).Concat(legacyExport).Append(unrelated).ToArray(), false, false, []);
using var jsonOutput = new StringWriter();
ConfigurationOutput.Write(jsonOutput, TextWriter.Null, discovery);
string[] documents = jsonOutput.ToString().Split(["Structured ReadWriteVariables settings:", "ReadWriteVariables Nodes:"],
    StringSplitOptions.None);
using var structured = System.Text.Json.JsonDocument.Parse(documents[1]);
using var legacySettings = System.Text.Json.JsonDocument.Parse(documents[2]);
Check(structured.RootElement.GetProperty("Nodes").GetProperty("auPcDateTime").GetString() ==
    pcDateExport.Node.NamespaceUriNodeId &&
    structured.RootElement.GetProperty("Master").GetProperty("Nodes").GetProperty("Complete").GetString() ==
    $"nsu={variableUri};s=master-3" &&
    legacySettings.RootElement.GetProperty("Nodes").GetProperty("auPcDateTime").GetString() ==
    $"nsu={variableUri};s=legacy-auPcDateTime" && documents[0].Contains(unrelated.Path),
    "JSON groups use full browse paths and real server NodeIds");
using var ambiguousOutput = new StringWriter();
var ambiguousDate = pcDateExport with
{
    Path = "OtherRoot/stOpcUaReceive/stPcMonitor/auDateTime",
    Node = Node("auDateTime", "s=opaque-second-path", true)
};
ConfigurationOutput.Write(ambiguousOutput, TextWriter.Null,
    discovery with { Variables = discovery.Variables.Append(ambiguousDate).ToArray() });
string[] ambiguousDocuments = ambiguousOutput.ToString().Split(
    ["Structured ReadWriteVariables settings:", "ReadWriteVariables Nodes:"], StringSplitOptions.None);
using var unambiguousPreset = System.Text.Json.JsonDocument.Parse(ambiguousDocuments[1]);
Check(!unambiguousPreset.RootElement.TryGetProperty("Nodes", out _) && ambiguousDocuments[0].Contains(ambiguousDate.Path),
    "ambiguous paths appear in catalog and do not populate the PC preset");
using var incompleteOutput = new StringWriter();
ConfigurationOutput.Write(incompleteOutput, TextWriter.Null, discovery with { NodeLimited = true });
Check(incompleteOutput.ToString().Contains("\"Complete\": false") &&
    !incompleteOutput.ToString().Contains("Structured ReadWriteVariables settings:"),
    "a partial browse never suggests an incomplete preset");

Console.WriteLine("Passed BrowseVariables checks: tree, arrays, attributes, access, bounds, continuation points and JSON exports.");

OpcUaDiscoveredNode Node(string name, string identifier, bool isVariable = false) =>
    new(name, name, $"ns={index};{identifier}", $"nsu={variableUri};{identifier}", isVariable);

static OpcUaVariableAttributes Attributes(string typeId, string typeName, int rank, uint[]? dimensions = null,
    byte access = 3, byte? userAccess = 3, uint userStatus = 0) =>
    new(new(typeName, rank, dimensions, default, default, default), typeId, typeName, null,
        access, default, userAccess, new OpcUaStatus(userStatus));

static BrowseResult Page(ByteString continuation, string id) => new()
{
    ContinuationPoint = continuation,
    References = [new ReferenceDescription { NodeId = new ExpandedNodeId(new NodeId(id, 0)) }]
};

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
}