using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MonoTec.OpcUa.Client;
using Opc.Ua;
using Opc.Ua.Client;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: BasicConnection <settings.json>");
    return 2;
}

try
{
    await using var settingsFile = File.OpenRead(args[0]);
    var settings = await JsonSerializer.DeserializeAsync<ConnectionSettings>(
        settingsFile,
        new JsonSerializerOptions { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow });
    OpcUaConnectionOptions connection = settings?.Connection
        ?? throw new JsonException("Connection must be a settings object.");
    Uri endpoint = connection.Validate();
    NodeId readNode = settings?.ReadNodeId is string nodeId
        ? NodeId.Parse(nodeId)
        : VariableIds.Server_ServerStatus_CurrentTime;

    HostApplicationBuilder builder = Host.CreateApplicationBuilder();
    builder.Logging.SetMinimumLevel(LogLevel.Warning);
    string pkiRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MonoTec", "OpcUa", "BasicConnection", "pki");
    builder.Services.AddMonoTecOpcUaClient(connection, pkiRoot);

    using IHost host = builder.Build();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(connection.TimeoutSeconds));
    await host.StartAsync(timeout.Token);
    try
    {
        Console.WriteLine($"Connecting to {endpoint}");
        var connect = host.Services.GetRequiredService<Func<CancellationToken, Task<ManagedSession>>>();
        await using ManagedSession session = await connect(timeout.Token);
        Console.WriteLine($"Connected to {session.ConfiguredEndpoint?.EndpointUrl}");

        var browser = new Browser(session)
        {
            ReferenceTypeId = ReferenceTypeIds.HierarchicalReferences,
            BrowseDirection = BrowseDirection.Forward,
            IncludeSubtypes = true
        };
        var children = await browser.BrowseAsync(ObjectIds.ObjectsFolder, timeout.Token);
        Console.WriteLine("Objects:");
        foreach (ReferenceDescription child in children)
        {
            Console.WriteLine($"  {child.DisplayName} ({child.NodeClass}) {child.NodeId}");
        }

        DataValue value = await session.ReadValueAsync(readNode, timeout.Token);
        Console.WriteLine($"Read {readNode}: {value.WrappedValue} ({value.StatusCode})");
        StatusCode closeStatus = await session.CloseAsync(5_000, true, timeout.Token);
        Console.WriteLine($"Close: {closeStatus}");
        return StatusCode.IsGood(value.StatusCode) && StatusCode.IsGood(closeStatus) ? 0 : 1;
    }
    finally
    {
        await host.StopAsync();
    }
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("The OPC UA check was canceled or exceeded its timeout.");
    return 1;
}
catch (ServiceResultException ex)
{
    Console.Error.WriteLine($"OPC UA error {ex.StatusCode}: {ex.Message}");
    return 1;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or FormatException)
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
