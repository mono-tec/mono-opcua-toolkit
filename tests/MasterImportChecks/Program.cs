using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using MonoMaint.Plugin.MasterImport;

var reader = new CsvMasterReader();
CsvImportResult normal = Load("master-normal.csv");
CsvImportResult full = Load("master-1000.csv");
Check(normal.IsValid && normal.Rows.Count == 7, "normal sample");
Check(full.IsValid && full.Rows.Count == 1000 && full.Rows[^1].No == 1000, "1000-row sample");

Check(Parse("\uFEFFNo,Value\r\n2,\"B123\"\r\n1,A").Rows.First().Value == "A", "UTF-8, quotes, row ordering");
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
    Check(!reader.Read(invalidEncoding).IsValid, "invalid UTF-8");

var plc = new FakePlc();
MasterTransfer transfer = CreateTransfer(plc);
Check(!(await Run(transfer, Parse("No,Value\n1,"))).Succeeded && plc.Events.Count == 0, "invalid never connects");
Check(await Run(transfer, normal) is { Succeeded: true }, "normal transfer");
Check(plc.Events.SequenceEqual(["Connect", "Read", "Verify", "ReadCount", "Write", "ReadCount", "Read", "On", "Read", "Off", "Read", "Close", "Dispose"]), "handshake order");
Check(plc.Count == 7 && plc.Values is { Length: 1000 } && plc.Values[0] == "ABCDE" &&
    plc.Values.Skip(7).All(value => value == ""), "count, string type and padding");

plc = new();
Check((await Run(CreateTransfer(plc), full)).Succeeded && plc.Count == 1000 &&
    plc.Values!.SequenceEqual(full.Rows.Select(row => row.Value)), "all 1000 rows transferred");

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
    Task<MasterTransferResult> running = transfer.RunAsync(normal, _ => { }, cancellation.Token);
    await plc.RequestSent.Task.WaitAsync(TimeSpan.FromSeconds(2));
    Check(!(await Run(transfer, normal)).Succeeded && plc.Events.Count(item => item == "Connect") == 1,
        "single sender across circuits");
    cancellation.Cancel();
    Check(await running is { Succeeded: false, RequiresPlcCheck: true } && !plc.Events.Contains("Off"),
        "cancellation during PLC wait leaves request state for inspection");
}

Console.WriteLine("Passed CSV, layout, 1000-row transfer, handshake, failure and concurrency checks.");

CsvImportResult Load(string path)
{
    using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "samples", path));
    return reader.Read(file);
}

CsvImportResult Parse(string csv)
{
    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
    return reader.Read(stream);
}

static MasterTransfer CreateTransfer(FakePlc plc) => new(plc,
    new()
    {
        ValuesNodeId = "s=Values", CountNodeId = "s=Count", RequestNodeId = "s=Request",
        CompleteNodeId = "s=Complete", StatusNodeId = "s=Status", PollIntervalMilliseconds = 100
    }, NullLogger<MasterTransfer>.Instance);

static Task<MasterTransferResult> Run(MasterTransfer transfer, CsvImportResult result) =>
    transfer.RunAsync(result, _ => { }, CancellationToken.None);

static void Check(bool result, string name)
{
    if (!result)
        throw new InvalidOperationException($"Failed: {name}");
}

sealed class FakePlc : IMasterPlc, IMasterPlcSession
{
    public List<string> Events { get; } = [];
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

    public Task<IMasterPlcSession> ConnectAsync(CancellationToken cancellationToken)
    {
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

    public Task WritePayloadAsync(string[] values, ushort count, CancellationToken cancellationToken)
    {
        Events.Add("Write");
        Values = values;
        Count = count;
        if (BusyAfterPayload)
            Complete = true;
        return FailPayload ? Task.FromException(new TransferProtocolException("payload")) : Task.CompletedTask;
    }

    public Task SetRequestAsync(bool value, CancellationToken cancellationToken)
    {
        Events.Add(value ? "On" : "Off");
        Request = value;
        Complete = value && !HoldComplete;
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
