using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MonoTec.OpcUa.Client;
using Opc.Ua;

// 設定ファイルのパスを取得
// 起動引数がない場合は実行ファイルと同じフォルダのsettings.jsonを使用
string settingsPath = args.Length > 0
    ? Path.GetFullPath(args[0])
    : Path.Combine(AppContext.BaseDirectory, "settings.json");

try
{
    Console.WriteLine($"Settings file: {settingsPath}");

    // 設定ファイルの存在確認
    if (!File.Exists(settingsPath))
    {
        Console.Error.WriteLine($"Settings file not found: {settingsPath}");
        return 2;
    }

    // 設定ファイルの読み込み
    await using var settingsFile = File.OpenRead(settingsPath);

    var settings = await JsonSerializer.DeserializeAsync<ConnectionSettings>(
        settingsFile,
        new JsonSerializerOptions
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        });

    OpcUaConnectionOptions connection = settings?.Connection
        ?? throw new JsonException("Connection must be a settings object.");

    Uri endpoint = connection.Validate();

    string readNode = settings?.ReadNodeId
        ?? VariableIds.Server_ServerStatus_CurrentTime.ToString();

    try
    {
        ExpandedNodeId parsed = ExpandedNodeId.Parse(readNode);

        if (parsed.IsNull || parsed.ServerIndex != 0)
        {
            throw new ArgumentException(
                "ReadNodeId must identify a node on the connected server.");
        }
    }
    catch (ServiceResultException ex)
    {
        throw new ArgumentException(
            "ReadNodeId is not a valid OPC UA node identifier.", ex);
    }

    // ホストの構築
    HostApplicationBuilder builder = Host.CreateApplicationBuilder();

    builder.Logging.SetMinimumLevel(LogLevel.Warning);

    string pkiRoot = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),
        "MonoTec",
        "OpcUa",
        "BasicConnection",
        "pki");

    builder.Services.AddMonoTecOpcUaClient(connection, pkiRoot);

    IHost host = builder.Build();

    await using var hostLifetime = (IAsyncDisposable)host;

    using var timeout = new CancellationTokenSource(
        TimeSpan.FromSeconds(connection.TimeoutSeconds));

    await host.StartAsync(timeout.Token);

    try
    {
        // OPC UA接続
        Console.WriteLine($"Connecting to {endpoint}");

        OpcUaClient client =
            host.Services.GetRequiredService<OpcUaClient>();

        await using OpcUaClientSession session =
            await client.ConnectAsync(timeout.Token);

        Console.WriteLine("Connected.");

        // ObjectsフォルダのBrowse
        var children = await session.BrowseAsync(
            ObjectIds.ObjectsFolder.ToString(),
            timeout.Token);

        Console.WriteLine("Objects:");

        foreach (OpcUaBrowseReference child in children)
        {
            Console.WriteLine(
                $"  {child.DisplayName} ({child.NodeClass}) {child.NodeId}");
        }

        // 指定ノードの読み取り
        OpcUaReadResult value = await session.ReadAsync(
            readNode,
            timeout.Token);

        Console.WriteLine(
            $"Read {readNode}: {value.Value} ({value.Status})");

        // OPC UA切断
        OpcUaStatus closeStatus =
            await session.CloseAsync(timeout.Token);

        Console.WriteLine($"Close: {closeStatus}");

        return value.Status.IsGood && closeStatus.IsGood ? 0 : 1;
    }
    finally
    {
        await host.StopAsync();
    }
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine(
        "The OPC UA check was canceled or exceeded its timeout.");

    return 1;
}
catch (OpcUaOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
catch (Exception ex) when (
    ex is IOException
    or UnauthorizedAccessException
    or JsonException
    or ArgumentException
    or FormatException)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}
catch (InvalidOperationException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

internal sealed record ConnectionSettings
{
    public required OpcUaConnectionOptions Connection { get; init; }

    public string? ReadNodeId { get; init; }
}
