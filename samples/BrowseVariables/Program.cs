using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using BrowseVariables;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MonoTec.OpcUa.Client;
using Opc.Ua;

if (args.Length > 1)
{
    Console.Error.WriteLine("Usage: BrowseVariables [settings.json]");
    return 2;
}

BrowseSettings settings;
try
{
    // F5 はローカル設定を優先し、未作成なら同梱したシミュレータ設定を使う。
    string localSettings = Path.Combine(AppContext.BaseDirectory, "settings.json");
    string settingsPath = args.Length == 1
        ? Path.GetFullPath(args[0])
        : File.Exists(localSettings)
            ? localSettings
            : Path.Combine(AppContext.BaseDirectory, "settings.example.json");
    Console.WriteLine($"Settings file: {settingsPath}");
    await using var input = File.OpenRead(settingsPath);
    settings = await JsonSerializer.DeserializeAsync<BrowseSettings>(input, new JsonSerializerOptions
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    }) ?? throw new JsonException("Settings must be an object.");

    _ = (settings.Connection ?? throw new ArgumentException("Connection is missing.")).Validate();
    ArgumentException.ThrowIfNullOrWhiteSpace(settings.PlcBrowseName);
    if (settings.MaxDepth is < 1 or > 32 || settings.MaxBrowseNodes is < 1 or > 5000)
        throw new ArgumentException("MaxDepth must be 1–32 and MaxBrowseNodes must be 1–5000.");
    if (settings.PlcNodeId is { } configured)
    {
        ExpandedNodeId id = ExpandedNodeId.Parse(configured);
        if (id.IsNull || id.ServerIndex != 0 || string.IsNullOrWhiteSpace(id.NamespaceUri))
            throw new ArgumentException("PlcNodeId must use a local-server NodeId with a namespace URI.");
    }
}
catch (Exception ex) when (ex is ArgumentException or FormatException or IOException or
    UnauthorizedAccessException or JsonException or ServiceResultException)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

try
{
    var services = new ServiceCollection();
    services.AddLogging(builder => builder.AddConsole().SetMinimumLevel(LogLevel.Warning));
    string pki = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MonoTec", "OpcUa", "BrowseVariables", "pki");
    services.AddMonoTecOpcUaClient(settings.Connection, pki);
    await using var provider = services.BuildServiceProvider();
    var client = provider.GetRequiredService<OpcUaClient>();
    await using var session = await MeasureAsync("Connect", () => client.ConnectAsync());

    bool closed = false;
    bool foundAll;
    try
    {
        Task<IReadOnlyList<OpcUaDiscoveredNode>> Browse(string nodeId) =>
            MeasureAsync($"Browse {nodeId}", () => session.BrowseNodesAsync(nodeId));

        string plcNodeId = settings.PlcNodeId ??
            (await Discovery.FindPlcAsync(ObjectIds.ObjectsFolder.ToString(), settings.PlcBrowseName, Browse)).NamespaceUriNodeId;
        Console.WriteLine($"PLC: {plcNodeId}");
        var result = await Discovery.ExploreAsync(plcNodeId, settings.MaxDepth, settings.MaxBrowseNodes, Browse);

        foreach (FoundVariable found in result.Variables)
        {
            var node = found.Node;
            Console.WriteLine($"Variable: {node.BrowseName} (path: {found.Path}, display: {node.DisplayName})");
            Console.WriteLine($"  NodeId: {node.NodeId}");
            Console.WriteLine($"  Namespace URI NodeId: {node.NamespaceUriNodeId}");
            var meta = await MeasureAsync($"Read metadata {node.BrowseName}",
                () => session.ReadVariableMetadataAsync(node.NamespaceUriNodeId));
            Console.WriteLine($"  DataType: {meta.DataType ?? "unknown"} ({meta.DataTypeStatus})");
            string rank = meta.ValueRank is -1 ? "scalar (-1)" : meta.ValueRank?.ToString() ?? "unknown";
            string sizes = meta.ArrayDimensions is { } dims ? $"[{string.Join(", ", dims)}]" : "unspecified";
            Console.WriteLine($"  ValueRank: {rank} ({meta.ValueRankStatus})");
            Console.WriteLine($"  ArrayDimensions: {sizes} ({meta.ArrayDimensionsStatus})");
        }

        // 読み書きサンプルへ転記する5件は、一意に見つかった場合だけ出力する。
        string[] targets = ["auPcDateTime", "uPcStatus", "uPcStatusEnable", "uPcStatusError", "bPcHeartbeat"];
        var mapping = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in targets)
        {
            var matches = result.Variables.Where(v => v.Node.BrowseName == name).ToArray();
            if (matches.Length == 1)
                mapping.Add(name, matches[0].Node.NamespaceUriNodeId);
            else
                Console.Error.WriteLine($"Expected one node for {name}; found {matches.Length}.");
        }
        if (result.Limited)
            Console.Error.WriteLine("Browse limit reached. Increase MaxDepth or MaxBrowseNodes to verify uniqueness.");

        foundAll = mapping.Count == targets.Length && !result.Limited;
        if (foundAll)
        {
            Console.WriteLine("ReadWriteVariables Nodes:");
            Console.WriteLine(JsonSerializer.Serialize(new { Nodes = mapping }, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
    finally
    {
        // 失敗後も独立した時間枠で切断する。
        using var close = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var status = await MeasureAsync("Close", () => session.CloseAsync(close.Token));
            Console.WriteLine($"Close StatusCode: {status} (0x{status.Code:X8})");
            closed = status.IsGood;
        }
        catch (Exception ex) when (ex is OpcUaOperationException or OperationCanceledException or TimeoutException)
        {
            Console.Error.WriteLine("Session close did not complete.");
        }
    }
    return foundAll && closed ? 0 : 1;
}
catch (Exception ex) when (ex is OpcUaOperationException or InvalidOperationException or ArgumentException or
    OperationCanceledException or TimeoutException or IOException or UnauthorizedAccessException or ServiceResultException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static async Task<T> MeasureAsync<T>(string step, Func<Task<T>> operation)
{
    var elapsed = Stopwatch.StartNew();
    Console.WriteLine($"START {step}");
    try
    {
        T result = await operation();
        Console.WriteLine($"END {step} ({elapsed.ElapsedMilliseconds} ms)");
        return result;
    }
    catch (Exception ex)
    {
        string reason = ex switch
        {
            OperationCanceledException or TimeoutException => "timed out or canceled",
            OpcUaOperationException op => $"{op.Status} (0x{op.Status.Code:X8})",
            _ => "failed"
        };
        Console.Error.WriteLine($"END {step}: {reason} ({elapsed.ElapsedMilliseconds} ms)");
        throw;
    }
}

internal sealed record BrowseSettings
{
    public required OpcUaConnectionOptions Connection { get; init; }
    public string PlcBrowseName { get; init; } = "PLC";
    public string? PlcNodeId { get; init; }
    public int MaxDepth { get; init; } = 8;
    public int MaxBrowseNodes { get; init; } = 500;
}
