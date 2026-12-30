using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Hosting.WindowsServices;
using MonoMaint.Core;
using MonoMaint.Host.OpcUa;
using MonoMaint.Host.OpcUa.Components;
using MonoMaint.Plugin.MasterImport;
using MonoTec.OpcUa.Client;
using Serilog;

const string serviceName = "MonoMaintOpcUa";
Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();
try
{
    bool serviceMode = OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService();
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = args,
        ContentRootPath = serviceMode ? AppContext.BaseDirectory : null
    });
    var paths = HostPaths.Open(builder.Configuration["data-dir"], serviceMode);
    builder.Configuration.AddJsonFile(paths.Settings, optional: false, reloadOnChange: false);

    builder.Services.AddWindowsService(options => options.ServiceName = serviceName);
    var logSettings = builder.Configuration.GetSection("OperationalLogging").Get<OperationalLogging>() ?? new();
    logSettings.Validate();
    builder.Host.UseSerilog((_, log) => logSettings.Configure(log, paths.Logs));

    ListenerSettings web = builder.Configuration.GetSection("Web").Get<ListenerSettings>() ?? new();
    if (File.Exists(paths.PortSettings))
    {
        using var portFile = JsonDocument.Parse(File.ReadAllText(paths.PortSettings));
        web.Port = portFile.RootElement.GetProperty("Port").GetInt32();
    }
    web.Validate();
    if (web.WindowsAuthentication && !OperatingSystem.IsWindows())
        throw new InvalidOperationException("LAN の Windows 認証は Windows 上で構成してください。");

    builder.Services.Configure<HostFilteringOptions>(settings => settings.AllowedHosts = web.Origins
        .Select(origin => new Uri(origin).Host).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    builder.WebHost.ConfigureKestrel(server =>
    {
        if (web.Address == "localhost")
            server.ListenLocalhost(web.Port);
        else
            server.Listen(web.IpAddress!, web.Port, endpoint =>
            {
                if (web.WindowsAuthentication)
                    endpoint.Protocols = HttpProtocols.Http1;
                if (web.UseHttps)
                    endpoint.UseHttps(Path.GetFullPath(web.CertificatePath!, paths.Config), web.CertificatePassword);
            });
    });

    if (web.WindowsAuthentication)
    {
        builder.Services.AddAuthentication(NegotiateDefaults.AuthenticationScheme).AddNegotiate();
        builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser().RequireRole(web.AllowedWindowsGroup!).Build());
    }

    var connection = builder.Configuration.GetRequiredSection("Connection").Get<OpcUaConnectionOptions>()
        ?? throw new InvalidOperationException("Connection を設定してください。");
    builder.Services.AddMonoTecOpcUaClient(connection, paths.Pki,
        endpoint => Log.Information("OPC UA discovered endpoint: {Endpoint}", endpoint));
    builder.Services.AddRazorComponents().AddInteractiveServerComponents();

    // プラグインの DI 登録と、共有レジストリに渡すアセンブリの指定。
    MasterImportPlugin.Register(builder.Services, builder.Configuration);
    var pluginAssemblies = new[] { typeof(MasterImportPlugin).Assembly };
    var registry = new PluginRegistry();
    foreach (var plugin in PluginDiscovery.Discover(pluginAssemblies))
        registry.Add(plugin);
    builder.Services.AddSingleton(registry);

    var app = builder.Build();
    if (!app.Environment.IsDevelopment())
        app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHostFiltering();
    var sockets = new WebSocketOptions();
    foreach (string origin in web.Origins)
        sockets.AllowedOrigins.Add(origin);
    app.UseWebSockets(sockets);

    if (web.WindowsAuthentication)
    {
        app.UseAuthentication();
        app.UseAuthorization();
    }

    app.UseAntiforgery();
    app.MapStaticAssets();
    app.MapRazorComponents<App>().AddInteractiveServerRenderMode().AddAdditionalAssemblies(pluginAssemblies);

    if (serviceMode)
    {
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            try
            {
                File.WriteAllText(paths.Ready, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                app.Logger.LogError("サービス準備完了ファイルを書き込めません ({ErrorType})。", ex.GetType().Name);
                app.Lifetime.StopApplication();
            }
        });
        app.Lifetime.ApplicationStopped.Register(() =>
        {
            try { File.Delete(paths.Ready); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                app.Logger.LogWarning("サービス準備完了ファイルを削除できません ({ErrorType})。", ex.GetType().Name);
            }
        });
    }

    app.Logger.LogInformation("MonoMaint OPC UA listener on port {Port}; data root {Root}", web.Port, paths.Root);
    app.Logger.LogInformation("Application settings: {SettingsFile}. OPC UA security: {Mode} / {Policy} / {Authentication}",
        paths.Settings, connection.EffectiveSecurityMode, connection.EffectiveSecurityPolicy, connection.AuthenticationMode);
    app.Lifetime.ApplicationStarted.Register(() => Log.Information("MonoMaint OPC UA started."));
    app.Lifetime.ApplicationStopped.Register(() => Log.Information("MonoMaint OPC UA stopped."));
    await app.RunAsync();
    return 0;
}
catch (Exception ex)
{
    // Configuration binding and network exception details can contain sensitive values.
    Log.Fatal("ホストの起動または実行に失敗しました ({ErrorType})。", ex.GetType().Name);
    Console.Error.WriteLine($"MonoMaint OPC UA startup failed ({ex.GetType().Name}).");
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}
