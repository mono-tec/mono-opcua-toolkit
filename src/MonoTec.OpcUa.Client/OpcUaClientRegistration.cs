using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Client.Discovery;

namespace MonoTec.OpcUa.Client;

public static class OpcUaClientRegistration
{
    public static IServiceCollection AddMonoTecOpcUaClient(
        this IServiceCollection services, OpcUaConnectionOptions connection, string pkiRoot) =>
        AddMonoTecOpcUaClient(services, connection, pkiRoot, reportDiscovery: null);

    public static IServiceCollection AddMonoTecOpcUaClient(
        this IServiceCollection services, OpcUaConnectionOptions connection, string pkiRoot,
        Action<string>? reportDiscovery)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(pkiRoot);
        Uri endpoint = connection.Validate();

        services.AddOpcUa()
            .AddClient(client =>
            {
                client.ApplicationName = "MonoTec OPC UA Client";
                client.ApplicationUri = $"urn:{Environment.MachineName}:MonoTec.OpcUa.Client";
                client.ProductUri = "urn:MonoTec:OpcUa:Client";
                client.PkiRoot = pkiRoot;
                client.AutoAcceptUntrustedCertificates = false;
            })
            .AddDiscovery();

        services.AddSingleton<Func<CancellationToken, Task<ManagedSession>>>(provider =>
            async cancellationToken =>
            {
                var discovery = provider.GetRequiredService<IOpcUaDiscoveryService>();
                ArrayOf<EndpointDescription> advertised = await discovery.GetEndpointsAsync(
                    endpoint.AbsoluteUri, ct: cancellationToken).ConfigureAwait(false);
                OpcUaEndpointSelection.Report(advertised, reportDiscovery);

                var options = provider.GetRequiredService<OpcUaClientOptions>();
                ApplicationConfiguration application = options.ConfigurationProvider is { } configurationProvider
                    ? await configurationProvider.GetAsync(cancellationToken).ConfigureAwait(false)
                    : options.Configuration ?? throw new InvalidOperationException("An OPC UA client configuration is required.");
                ConfiguredEndpoint selected = OpcUaEndpointSelection.Select(
                    advertised, endpoint, connection, EndpointConfiguration.Create(application));

                var sessions = provider.GetRequiredService<IManagedSessionFactory>();
                var identity = connection.AuthenticationMode == "UserName"
                    ? new UserIdentity(connection.UserName!, Encoding.UTF8.GetBytes(connection.Password!))
                    : new UserIdentity();
                if (selected.SelectedUserTokenPolicy?.PolicyId is { } policyId)
                    identity.PolicyId = policyId;
                return await sessions.ConnectAsync(selected, builder => builder.WithUserIdentity(identity), cancellationToken)
                    .ConfigureAwait(false);
            });

        services.AddTransient(provider => new OpcUaClient(
            provider.GetRequiredService<Func<CancellationToken, Task<ManagedSession>>>(),
            TimeSpan.FromSeconds(connection.TimeoutSeconds)));

        return services;
    }
}
