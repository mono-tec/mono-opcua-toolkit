using MonoTec.OpcUa.Client;
using ReadWriteVariables;

const uint Bad = 0x80000000;
const uint Uncertain = 0x40000000;
var settings = new Settings
{
    Connection = new OpcUaConnectionOptions { EndpointUrl = "opc.tcp://localhost:4840" },
    Nodes = Settings.Names.ToDictionary(name => name, name => $"nsu=urn:example:checks;s={name}"),
    TestValues = new TestValues { DateTime = [2026, 12, 28, 12, 34, 56, 7, 8], Status = 1, Enable = 3, Error = 2 }
};
settings.Validate();
ExpectArgument(() => (settings with { EnableWrites = true, TestValues = null }).Validate());
ExpectArgument(() => (settings with
{
    Nodes = new(settings.Nodes) { [Settings.StatusName] = settings.Nodes[Settings.EnableName] }
}).Validate());

var readOnly = new FakeSession(settings);
await Run(readOnly, settings);
Check(readOnly.Calls.SequenceEqual(new[] { "read", "read", "read", "read", "read", "batch-read" }),
    "read-only executes single and batch reads without writes");

var writable = settings with { EnableWrites = true };
var batch = new FakeSession(writable);
await Run(batch, writable);
Check(batch.Calls.Skip(6).SequenceEqual(new[] { "batch-write", "batch-read", "read", "heartbeat-write", "read" }),
    "batch writes and readback precede the heartbeat");

var single = writable with { UseBatchWrite = false };
var individual = new FakeSession(single) { InitialHeartbeat = true };
await Run(individual, single);
Check(individual.Calls.Count(x => x == "write") == 4 && individual.Calls.Count(x => x == "heartbeat-write") == 1,
    "single mode writes all four values before toggling");

foreach (uint badStatus in new[] { Bad, Uncertain })
{
    var failed = new FakeSession(writable) { PayloadStatus = new(badStatus) };
    await ExpectFailed(failed, writable);
    Check(!failed.Calls.Contains("heartbeat-write"), "unsuccessful payload leaves heartbeat unchanged");
}
var earlyFailure = new FakeSession(single) { PayloadStatus = new(Bad) };
await ExpectFailed(earlyFailure, single);
Check(earlyFailure.Calls.Count(x => x == "write") == 1 && !earlyFailure.Calls.Contains("heartbeat-write"),
    "a failed single write stops subsequent writes");
var mismatch = new FakeSession(writable) { Mismatch = true };
await ExpectFailed(mismatch, writable);
Check(!mismatch.Calls.Contains("heartbeat-write"), "readback mismatch leaves heartbeat unchanged");
var wrongType = new FakeSession(writable) { WrongType = true };
await ExpectFailed(wrongType, writable);
Check(!wrongType.Calls.Any(x => x.Contains("write", StringComparison.Ordinal)), "unexpected data type blocks all writes");
var lostReply = new FakeSession(writable) { LoseHeartbeatReply = true };
await ExpectFailed(lostReply, writable);
Check(lostReply.Calls.Count(x => x == "heartbeat-write") == 1, "unknown toggle outcome is not retried");
Console.WriteLine("Passed ReadWriteVariables offline checks.");

static Task Run(FakeSession session, Settings configuration) =>
    Verification.RunAsync(session, configuration, new StepLog(TextWriter.Null));

static async Task ExpectFailed(FakeSession session, Settings configuration)
{
    try { await Run(session, configuration); }
    catch (VerificationException) { return; }
    throw new InvalidOperationException("Expected verification failure.");
}

static void ExpectArgument(Action action)
{
    try { action(); }
    catch (ArgumentException) { return; }
    throw new InvalidOperationException("Expected settings validation failure.");
}

static void Check(bool passed, string description)
{
    if (!passed) throw new InvalidOperationException(description);
}

internal sealed class FakeSession(Settings settings) : IVariableSession
{
    private bool? writtenHeartbeat;
    public bool InitialHeartbeat { get; init; }
    public List<string> Calls { get; } = [];
    public OpcUaStatus PayloadStatus { get; init; }
    public bool Mismatch { get; init; }
    public bool WrongType { get; init; }
    public bool LoseHeartbeatReply { get; init; }

    public Task<OpcUaReadResult> ReadAsync(string node)
    {
        Calls.Add("read");
        return Task.FromResult(Result(node));
    }

    public Task<IReadOnlyList<OpcUaReadResult>> ReadManyAsync(IReadOnlyList<string> nodes)
    {
        Calls.Add("batch-read");
        return Task.FromResult<IReadOnlyList<OpcUaReadResult>>(nodes.Select(Result).ToArray());
    }

    public Task<IReadOnlyList<OpcUaStatus>> WriteManyAsync(IReadOnlyList<OpcUaWriteRequest> requests)
    {
        Calls.Add("batch-write");
        var statuses = new OpcUaStatus[requests.Count];
        statuses[^1] = PayloadStatus;
        return Task.FromResult<IReadOnlyList<OpcUaStatus>>(statuses);
    }

    public Task<OpcUaStatus> WriteAsync(OpcUaWriteRequest request)
    {
        Calls.Add("write");
        return Task.FromResult(PayloadStatus);
    }

    public Task<OpcUaStatus> WriteHeartbeatAsync(string nodeId, bool value)
    {
        if (nodeId != settings.Nodes[Settings.HeartbeatName]) throw new ArgumentException("Wrong Heartbeat node.");
        Calls.Add("heartbeat-write");
        writtenHeartbeat = value;
        if (LoseHeartbeatReply) return Task.FromException<OpcUaStatus>(new TimeoutException());
        return Task.FromResult(new OpcUaStatus(0));
    }

    private OpcUaReadResult Result(string node)
    {
        var values = settings.TestValues!;
        object value = node switch
        {
            _ when node == settings.Nodes[Settings.DateTimeName] => values.DateTime,
            _ when node == settings.Nodes[Settings.HeartbeatName] => writtenHeartbeat ?? InitialHeartbeat,
            _ when node == settings.Nodes[Settings.EnableName] => values.Enable,
            _ when node == settings.Nodes[Settings.ErrorName] => values.Error,
            _ when WrongType => "invalid",
            _ when Mismatch => (ushort)99,
            _ => values.Status
        };
        return new OpcUaReadResult(value, new OpcUaStatus(0), null, null);
    }
}
