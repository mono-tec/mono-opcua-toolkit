using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MonoMaint.Plugin.MasterImport;

var reader = new CsvMasterReader();

MasterImportCatalog legacy = MasterImportCatalog.Load(new ConfigurationBuilder().AddInMemoryCollection(
    new Dictionary<string, string?>
    {
        ["MasterImport:ValuesNodeId"] = "s=Values",
        ["MasterImport:CountNodeId"] = "s=Count",
        ["MasterImport:RequestNodeId"] = "s=Request",
        ["MasterImport:CompleteNodeId"] = "s=Complete",
        ["MasterImport:StatusNodeId"] = "s=Status",
        ["MasterImport:PreviewRowLimit"] = "8",
        ["MasterImport:TimeoutSeconds"] = "42",
        ["MasterImport:PollIntervalMilliseconds"] = "100"
    }).Build().GetSection("MasterImport"));
MasterDefinition original = legacy.Masters.Single();
Check(original.OpcUa.Arrays[0].NodeId == "s=Values" && original.OpcUa.TimeoutSeconds == 42 &&
    original.OpcUa.PollIntervalMilliseconds == 100, "legacy structure and custom timeouts");

CsvImportResult normal = Load("master-normal.csv");
CsvImportResult full = Load("master-1000.csv");
Check(normal.IsValid && normal.Rows.Count == 7, "normal sample");
Check(full.IsValid && full.Rows.Count == 1000 && full.Rows[^1].Order == 1000, "1000-row sample");

Check(Parse("\uFEFFNo,Value\r\n2,\"B123\"\r\n1,A").Rows.First().Cells[1] == "A", "UTF-8, quotes, row ordering");
foreach (string invalid in new[]
{
    "",
    "Value,No\n1,A",
    "No,Value",
    "No,Value\n1,",
    "No,Value\n,ABC",
    "No,Value\n1,ABCDEF",
    "No,Value\n1,AB-CD",
    "No,Value\n1,Ａ",
    "No,Value\n1,\"unterminated",
    "No,Value\n1,A,B",
    "No,Value\n1,A\n1,B",
    "No,Value\n2,A",
    "No,Value\n0,A",
    "No,Value\n" + string.Join("\n", Enumerable.Range(1, 1001).Select(i => $"{i},A"))
})
    Check(!Parse(invalid).IsValid, $"invalid CSV: {invalid[..Math.Min(invalid.Length, 40)]}");
using (var invalidEncoding = new MemoryStream([0xff, 0xfe, 0x00]))
    Check(!reader.Read(invalidEncoding, original).IsValid, "invalid UTF-8");

var plc = new FakePlc();
MasterTransfer transfer = CreateTransfer(plc);
Check(!(await Run(transfer, Parse("No,Value\n1,"))).Succeeded && plc.Events.Count == 0, "invalid never connects");
Check(await Run(transfer, normal) is { Succeeded: true }, "normal transfer");
Check(plc.Events.SequenceEqual(["Connect", "Read", "Verify", "ReadCount", "Write", "ReadCount", "Read", "On", "Read", "Off", "Read", "Close", "Dispose"]), "handshake order");
Check(plc.Count == 7 && plc.Values is { Length: 1000 } && plc.Values[0] == "ABCDE" &&
    plc.Values.Skip(7).All(value => value == ""), "count, string type and padding");

plc = new();
Check((await Run(CreateTransfer(plc), full)).Succeeded && plc.Count == 1000 &&
    plc.Values!.SequenceEqual(full.Rows.Select(row => row.Cells[1])), "all 1000 rows transferred");

foreach (var blocked in new[] { new FakePlc { Request = true }, new FakePlc { Complete = true } })
    Check(await Run(CreateTransfer(blocked), normal) is { Succeeded: false, RequiresPlcCheck: true } &&
          !blocked.Events.Contains("Write"), "busy PLC prevents data writes");

plc = new() { FailLayout = true };
Check(!(await Run(CreateTransfer(plc), normal)).Succeeded && !plc.Events.Contains("Write"), "invalid variable layout");
plc = new() { FailPayload = true };
Check(!(await Run(CreateTransfer(plc), normal)).Succeeded && !plc.Events.Contains("On"), "bad payload status suppresses request");
plc = new() { FailCountCheck = true };
Check(!(await Run(CreateTransfer(plc), normal)).Succeeded && !plc.Events.Contains("Write") && !plc.Events.Contains("On"),
    "missing or unreadable count node stops all writes");
plc = new() { FailCountReadback = true };
Check(!(await Run(CreateTransfer(plc), normal)).Succeeded && plc.Events.Contains("Write") && !plc.Events.Contains("On"),
    "count readback failure suppresses request");
plc = new() { CountReadback = 6 };
Check(await Run(CreateTransfer(plc), normal) is { Succeeded: false, RequiresPlcCheck: false } && !plc.Events.Contains("On"),
    "count mismatch suppresses request");
plc = new() { BusyAfterPayload = true };
Check(await Run(CreateTransfer(plc), normal) is { Succeeded: false, RequiresPlcCheck: true } &&
      !plc.Events.Contains("On"), "state changed during payload write");

plc = new() { FinalStatus = 3 };
Check(await Run(CreateTransfer(plc), normal) is { Succeeded: false, RequiresPlcCheck: false } &&
      plc.Events.Contains("Off") && !plc.Complete, "PLC failure completes cleanup, reports failure");
plc = new() { FinalStatus = 1 };
Check(!(await Run(CreateTransfer(plc), normal)).Succeeded, "unexpected PLC terminal status");

plc = new() { LoseOnResponse = true };
transfer = CreateTransfer(plc);
Check(await Run(transfer, normal) is { Succeeded: false, RequiresPlcCheck: true } &&
      !plc.Events.Contains("Off"), "lost ON response requires PLC check");
Check(!(await Run(transfer, normal)).Succeeded && plc.Events.Count(item => item == "On") == 1, "busy PLC blocks retry");

plc = new() { LoseOffResponse = true };
Check(await Run(CreateTransfer(plc), normal) is { Succeeded: false, RequiresPlcCheck: true }, "lost OFF response");
plc = new() { FailClose = true };
Check(!(await Run(CreateTransfer(plc), normal)).Succeeded, "bad session close");

plc = new() { HoldComplete = true };
transfer = CreateTransfer(plc);
using (var cancellation = new CancellationTokenSource())
{
    Task<MasterTransferResult> running = transfer.RunAsync(original, normal, _ => { }, cancellation.Token);
    await plc.RequestSent.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(!(await Run(transfer, normal)).Succeeded && plc.Events.Count(item => item == "Connect") == 1,
        "single sender across circuits");
    cancellation.Cancel();
    Check(await running is { Succeeded: false, RequiresPlcCheck: true } && !plc.Events.Contains("Off"),
        "cancellation during PLC wait leaves request state for inspection");
}


JsonNode configured = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.example.json")))!;
var masters = configured["Plugins"]!["MasterImport"]!["Masters"]!.AsArray();
MasterImportCatalog single = ReadCatalog(configured);
Check(new MasterImportPageState(single).Selected?.Id == "sample", "one enabled master is selected");

var alternate = JsonNode.Parse("""
    {
      "Id": "products",
      "DisplayName": "品目マスタ",
      "Description": "品目コードをファイル順で転送します。",
      "Enabled": true,
      "Csv": {
        "Encoding": "UTF-8",
        "MaxRows": 2,
        "Columns": [
          { "Name": "Code", "Type": "String", "Required": true, "MaxLength": 3, "Validation": "AsciiAlphanumeric" },
          { "Name": "Priority", "Type": "Integer", "Required": false, "Min": 1, "Max": 9 }
        ],
        "RowOrder": { "Mode": "FileOrder" }
      },
      "Mapping": [
        { "SourceColumn": "Code", "TargetArray": "codes", "Conversion": "Identity", "Placement": "Sequential" }
      ],
      "OpcUa": {
        "Arrays": [
          { "Id": "codes", "NodeId": "nsu=urn:tests:plc;s=MasterReceive.Products.Values",
            "DataType": "String", "Length": 4, "ElementMaxLength": 2 }
        ],
        "CountNodeId": "nsu=urn:tests:plc;s=MasterReceive.Products.Count",
        "RequestNodeId": "nsu=urn:tests:plc;s=MasterReceive.Products.Request",
        "CompleteNodeId": "nsu=urn:tests:plc;s=MasterSend.Products.Complete",
        "StatusNodeId": "nsu=urn:tests:plc;s=MasterSend.Products.Status"
      }
    }
    """)!;
masters.Add(alternate);
var disabled = alternate.DeepClone();
disabled["Id"] = "disabled";
disabled["Enabled"] = false;
masters.Add(disabled);
MasterImportCatalog multiple = ReadCatalog(configured);
Check(multiple.Masters.Select(master => master.DisplayName).SequenceEqual(["Sample Master", "品目マスタ"]),
    "catalog contains the two enabled dropdown choices");
MasterDefinition sample = multiple.Masters[0];
MasterDefinition product = multiple.Masters[1];
var page = new MasterImportPageState(multiple);
Check(page.Selected is null, "multiple masters require selection");
page.Select(sample.Id);
Check(page.Selected == sample, "select default sample");
page.ChooseFile(new TestBrowserFile());
Check(page.File is not null, "file selection is recorded");
page.Import = Parse("No,Value\n1,A", sample);
page.Result = new(true, "finished");
page.Progress = "progress";
page.Transferring = true;
page.Select(product.Id);
Check(page.Selected == sample && page.File is not null && page.Import?.IsValid == true &&
    page.Result is not null, "selection is blocked while transferring");
page.Transferring = false;
page.Select(product.Id);
Check(page.Selected == product && page.File is null && page.Import is null &&
    page.Result is null && page.Progress.Length == 0, "selection clears file, validation, preview and result");
Check(!Parse("No,Value\n1,A", product).IsValid && !Parse("Code,Priority\nAA,2", sample).IsValid,
    "each master checks its own header");
Check(!Parse("Code,Priority\nAA,0", product).IsValid && !Parse("Code,Priority\nAAA,1", product).IsValid &&
    !Parse("Code,Priority\nA,1\nB,2\nC,3", product).IsValid, "product range, array element limit and row limit");
CsvImportResult productData = Parse("Code,Priority\nB2,2\nA1,", product);
Check(productData.IsValid && productData.Rows[0].Cells.SequenceEqual(["B2", "2"]), "file order and all preview columns");
var headerless = product with { Csv = product.Csv with { HasHeader = false } };
Check(Parse("\uFEFF\"B2\",2\nA1,", headerless).IsValid, "headerless quoted UTF-8 BOM CSV");

var routes = new FakePlc();
var routedTransfer = CreateTransfer(routes);
Check(!(await routedTransfer.RunAsync(sample, productData, _ => { }, default)).Succeeded &&
    routes.Events.Count == 0, "validated data is tied to the selected master");
Check((await routedTransfer.RunAsync(product, productData, _ => { }, default)).Succeeded, "product transfer");
string[] intendedNodes = [product.OpcUa.Arrays[0].NodeId, product.OpcUa.CountNodeId,
    product.OpcUa.RequestNodeId, product.OpcUa.RequestNodeId];
Check(routes.WrittenNodes.SequenceEqual(intendedNodes) && routes.OpenedDefinition == product.OpcUa &&
    routes.Values!.SequenceEqual(["B2", "A1", "", ""]) && routes.Count == 2,
    "only selected structure members are written, with independent array size and no preview-only column");
Check((await routedTransfer.RunAsync(sample, Parse("No,Value\n1,A", sample), _ => { }, default)).Succeeded &&
    routes.WrittenNodes.Skip(intendedNodes.Length).SequenceEqual([
        sample.OpcUa.Arrays[0].NodeId, sample.OpcUa.CountNodeId,
        sample.OpcUa.RequestNodeId, sample.OpcUa.RequestNodeId]), "switching changes write destination");

var rewrite = new FakePlc();
var rewriteTransfer = CreateTransfer(rewrite);
Check((await Run(rewriteTransfer, full)).Succeeded && rewrite.ConfirmedValues?.Length == 1000, "initial full transfer");
Check((await Run(rewriteTransfer, normal)).Succeeded && rewrite.Count == 7 &&
    rewrite.Values!.Skip(7).All(string.IsNullOrEmpty) &&
    rewrite.ConfirmedValues!.SequenceEqual(rewrite.Values!), "smaller retransmission clears the previous array tail");

var concurrent = new FakePlc { HoldComplete = true };
var sharedTransfer = CreateTransfer(concurrent);
using (var cancellation = new CancellationTokenSource())
{
    Task<MasterTransferResult> running = sharedTransfer.RunAsync(product, productData, _ => { }, cancellation.Token);
    await concurrent.RequestSent.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(!(await sharedTransfer.RunAsync(sample, Parse("No,Value\n1,A", sample), _ => { }, default)).Succeeded &&
        concurrent.Events.Count(item => item == "Connect") == 1, "different masters cannot transfer concurrently");
    cancellation.Cancel();
    await running;
}

CheckInvalid(configured, entries => entries[1]!["Id"] = "SAMPLE", "duplicate ID");
CheckInvalid(configured, entries => entries[1]!["Mapping"]![0]!["SourceColumn"] = "Missing", "unknown source column");
CheckInvalid(configured, entries => entries[1]!["Mapping"]![0]!["TargetArray"] = "other", "unknown target array");
CheckInvalid(configured, entries => entries[1]!["Mapping"]![0]!["Conversion"] = "Trim", "unknown conversion");
CheckInvalid(configured, entries => entries[1]!["OpcUa"]!["Arrays"]![0]!["DataType"] = "UInt16", "unsupported PLC type");
CheckInvalid(configured, entries => entries[1]!["Csv"]!["MaxRows"] = 5, "array too short");
CheckInvalid(configured, entries => entries[1]!["Csv"]!["Encoding"] = "Shift-JIS", "unsupported encoding");
CheckInvalid(configured, entries => entries[1]!["OpcUa"]!["CountNodeId"] = "", "missing NodeId");
CheckInvalid(configured, entries => entries[1]!["OpcUa"]!["CountNodeId"] = "ns=NOT-A-NUMBER;s=Count", "invalid NodeId syntax");
CheckInvalid(configured, entries => entries[1]!["OpcUa"]!["StatusNodeId"] =
    entries[1]!["OpcUa"]!["CountNodeId"]!.GetValue<string>(), "duplicate NodeId");
CheckInvalid(configured, entries => entries[1]!["Csv"]!["Columns"]![1]!["Minimum"] = 2, "unknown field");
CheckInvalid(configured, entries => entries[1] = null, "null master definition");

var noMasters = configured.DeepClone();
noMasters["Plugins"]!["MasterImport"]!["Masters"] = new JsonArray();
Check(ReadCatalog(noMasters).Masters.Count == 0, "explicit empty definitions do not use legacy fallback");

static MasterImportCatalog ReadCatalog(JsonNode json)
{
    using var input = new MemoryStream(Encoding.UTF8.GetBytes(json.ToJsonString()));
    return MasterImportCatalog.Load(new ConfigurationBuilder().AddJsonStream(input).Build()
        .GetSection("Plugins:MasterImport"));
}

static void CheckInvalid(JsonNode source, Action<JsonArray> change, string name)
{
    JsonNode json = source.DeepClone();
    change(json["Plugins"]!["MasterImport"]!["Masters"]!.AsArray());
    try
    {
        _ = ReadCatalog(json);
    }
    catch (InvalidOperationException)
    {
        return;
    }

    throw new InvalidOperationException($"Failed: invalid definition accepted ({name})");
}

Console.WriteLine("Passed CSV, multi-master selection and routing, 1000-row transfer, shorter retransmission, handshake and concurrency checks.");

CsvImportResult Load(string path)
{
    using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "samples", path));
    return reader.Read(file, original);
}

CsvImportResult Parse(string csv, MasterDefinition? master = null)
{
    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
    return reader.Read(stream, master ?? original);
}

static MasterTransfer CreateTransfer(FakePlc plc) => new(plc, NullLogger<MasterTransfer>.Instance);

Task<MasterTransferResult> Run(MasterTransfer transfer, CsvImportResult result) =>
    transfer.RunAsync(original, result, _ => { }, CancellationToken.None);

static void Check(bool result, string name)
{
    if (!result)
        throw new InvalidOperationException($"Failed: {name}");
}

sealed class TestBrowserFile : IBrowserFile
{
    public string Name => "sample.csv";
    public DateTimeOffset LastModified => default;
    public long Size => 0;
    public string ContentType => "text/csv";

    public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) =>
        Stream.Null;
}

sealed class FakePlc : IMasterPlc, IMasterPlcSession
{
    public List<string> Events { get; } = [];
    public List<string> WrittenNodes { get; } = [];
    public MasterOpcUaDefinition? OpenedDefinition { get; private set; }
    public string[]? ConfirmedValues { get; private set; }
    public bool Request { get; set; }
    public bool Complete { get; set; }
    public bool FailLayout { get; init; }
    public bool FailPayload { get; init; }
    public bool FailCountCheck { get; init; }
    public bool FailCountReadback { get; init; }
    public ushort? CountReadback { get; init; }
    public bool BusyAfterPayload { get; init; }
    public bool LoseOnResponse { get; init; }
    public bool LoseOffResponse { get; init; }
    public bool HoldComplete { get; init; }
    public bool FailClose { get; init; }
    public ushort FinalStatus { get; init; } = 2;
    public string[]? Values { get; private set; }
    public ushort Count { get; private set; }
    public TaskCompletionSource RequestSent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<IMasterPlcSession> ConnectAsync(MasterOpcUaDefinition definition, CancellationToken cancellationToken)
    {
        OpenedDefinition = definition;
        Events.Add("Connect");
        return Task.FromResult<IMasterPlcSession>(this);
    }

    public Task VerifyLayoutAsync(CancellationToken cancellationToken)
    {
        Events.Add("Verify");
        return FailLayout ? Task.FromException(new TransferProtocolException("layout")) : Task.CompletedTask;
    }

    public Task<MasterPlcState> ReadStateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Events.Add("Read");
        return Task.FromResult(new MasterPlcState(Request, Complete, Complete ? FinalStatus : (ushort)0));
    }

    public Task<ushort> ReadCountAsync(CancellationToken cancellationToken)
    {
        Events.Add("ReadCount");
        bool beforeWrite = Values is null;
        if (beforeWrite ? FailCountCheck : FailCountReadback)
            return Task.FromException<ushort>(new TransferProtocolException("count node read failed"));

        return Task.FromResult(beforeWrite ? Count : CountReadback ?? Count);
    }

    public Task WritePayloadAsync(string valuesNodeId, string countNodeId, string[] values, ushort count, CancellationToken cancellationToken)
    {
        WrittenNodes.Add(valuesNodeId);
        WrittenNodes.Add(countNodeId);
        Events.Add("Write");
        Values = values;
        Count = count;
        if (BusyAfterPayload)
            Complete = true;
        return FailPayload ? Task.FromException(new TransferProtocolException("payload")) : Task.CompletedTask;
    }

    public Task SetRequestAsync(string requestNodeId, bool value, CancellationToken cancellationToken)
    {
        WrittenNodes.Add(requestNodeId);
        Events.Add(value ? "On" : "Off");
        Request = value;
        Complete = value && !HoldComplete;
        if (Complete && FinalStatus == 2)
        {
            ConfirmedValues = new string[Values!.Length];
            Array.Fill(ConfirmedValues, "");
            Array.Copy(Values, ConfirmedValues, Count);
        }
        if (value)
            RequestSent.TrySetResult();
        return (value && LoseOnResponse) || (!value && LoseOffResponse)
            ? Task.FromException(new IOException("response"))
            : Task.CompletedTask;
    }

    public Task CloseAsync(CancellationToken cancellationToken)
    {
        Events.Add("Close");
        return FailClose ? Task.FromException(new TransferProtocolException("close")) : Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Events.Add("Dispose");
        return ValueTask.CompletedTask;
    }
}
