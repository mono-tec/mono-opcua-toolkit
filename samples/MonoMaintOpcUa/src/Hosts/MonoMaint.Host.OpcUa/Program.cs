using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using MonoMaint.Core;
using MonoMaint.Host.OpcUa;
using MonoMaint.Host.OpcUa.Components;
using MonoMaint.Plugin.MasterImport;
using MonoTec.OpcUa.Client;
using Serilog;

// Windowsサービス起動時のエラー1053に対する暫定対策。
// 起動直後に100ms待機することで正常起動することを
// 検証環境で確認した。
// 根本原因の継続調査: https://github.com/mono-tec/mono-lib-opcua-client/issues/17
if (OperatingSystem.IsWindows())
{
    Thread.Sleep(100);
}

if (OperatingSystem.IsWindows() && WindowsServiceHost.IsServiceProcess())
{
    return await WindowsServiceHost.RunAsync(
        (logger, stop) => RunWebAsync(args, true, logger, stop));
}

return await RunWebAsync(args, false, null, CancellationToken.None);

static async Task<int> RunWebAsync(string[] args, bool serviceMode, Microsoft.Extensions.Logging.ILogger? serviceLogger, CancellationToken stoppingToken)
{
    string startupStage = "building the host configuration";
    string? settingsPath = null;
    string? logDirectory = null;
    int? webPort = null;
    Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();
    try
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });
        var paths = HostPaths.Resolve(builder.Configuration["data-dir"], serviceMode);
        settingsPath = paths.Settings;
        logDirectory = paths.Logs;

        startupStage = "opening the startup log";
        Directory.CreateDirectory(paths.Logs);
        await Log.CloseAndFlushAsync();
        Log.Logger = new LoggerConfiguration()
            .WriteTo.Console()
            .WriteTo.File(Path.Combine(paths.Logs, "monomaint-.log"), rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: null)
            .CreateBootstrapLogger();
        Log.Information("MonoMaint startup. Windows service: {ServiceMode}; executable directory: {AppDirectory}; settings: {SettingsFile}",
            serviceMode, AppContext.BaseDirectory, settingsPath);

        startupStage = "loading the application settings";
        paths.Prepare(serviceMode);
        builder.Configuration.AddJsonFile(paths.Settings, optional: false, reloadOnChange: false);

        var logSettings = builder.Configuration.GetSection("OperationalLogging").Get<OperationalLogging>() ?? new();
        logSettings.Validate();
        builder.Host.UseSerilog((_, log) => logSettings.Configure(log, paths.Logs));

        startupStage = "validating the web listener settings";
        ListenerSettings web = builder.Configuration.GetSection("Web").Get<ListenerSettings>() ?? new();
        if (File.Exists(paths.PortSettings))
        {
            using var portFile = JsonDocument.Parse(File.ReadAllText(paths.PortSettings));
            web.Port = portFile.RootElement.GetProperty("Port").GetInt32();
        }
        webPort = web.Port;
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

        startupStage = "validating OPC UA and plugin settings";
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

        startupStage = "building the Blazor host";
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

        bool readinessFailed = false;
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
                    readinessFailed = true;
                    app.Logger.LogError("サービス準備完了ファイルを書き込めません ({ErrorType})。", ex.GetType().Name);
                    serviceLogger?.LogError("Could not write web readiness marker ({ErrorType}, 0x{HResult:X8}).", ex.GetType().Name, ex.HResult);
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
        startupStage = "starting or running the web listener";
        await app.RunAsync(stoppingToken);
        return readinessFailed ? 1 : 0;
    }
    catch (Exception ex)
    {
        // Configuration exceptions can contain input values, so log only known diagnostic fields.
        Exception cause = ex.GetBaseException();
        string hint = cause switch
        {
            SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse } => "The web address or port is already in use.",
            SocketException { SocketErrorCode: SocketError.AddressNotAvailable } => "The web address is not assigned to this PC.",
            SocketException socket => $"Check the web listener. Socket error: {socket.SocketErrorCode}.",
            UnauthorizedAccessException => "Check the service account's folder and file permissions.",
            FileNotFoundException or DirectoryNotFoundException => "Check that the settings file and application files exist.",
            JsonException => "Check the settings JSON syntax.",
            _ => "Check the settings and Windows event logs."
        };
        Log.Fatal("MonoMaint failed while {Stage}. {ErrorType}/{CauseType} (0x{HResult:X8}), settings {SettingsFile}, port {Port}. {Hint}",
            startupStage, ex.GetType().Name, cause.GetType().Name, cause.HResult, settingsPath, webPort, hint);
        serviceLogger?.LogError("MonoMaint failed while {Stage}. {ErrorType} (0x{HResult:X8}). Logs: {LogDirectory}. {Hint}",
            startupStage, cause.GetType().Name, cause.HResult, logDirectory, hint);
        Console.Error.WriteLine($"MonoMaint OPC UA failed while {startupStage} ({cause.GetType().Name}, 0x{cause.HResult:X8}). {hint}");
        if (logDirectory is not null)
            Console.Error.WriteLine($"Log directory: {logDirectory}");
        return 1;
    }
    finally
    {
        await Log.CloseAndFlushAsync();
    }
}
