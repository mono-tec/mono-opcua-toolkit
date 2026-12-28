using Microsoft.Extensions.DependencyInjection;
using Opc.Ua;
using Opc.Ua.Client;

namespace MonoTec.OpcUa.Client;

public static class OpcUaClientRegistration
{
    public static IServiceCollection AddMonoTecOpcUaClient(
        this IServiceCollection services,
        OpcUaConnectionOptions connection,
        string pkiRoot)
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
            })
            .AddDiscoveryAndConnect(discovery =>
            {
                discovery.DiscoveryUrl = endpoint.AbsoluteUri;
                discovery.TransportProfileUri = "http://opcfoundation.org/UA-Profile/Transport/uatcp-uasc-uabinary";
                discovery.SecurityMode = connection.AllowUnencryptedLoopback
                    ? MessageSecurityMode.None
                    : MessageSecurityMode.SignAndEncrypt;
                discovery.SecurityPolicyUri = connection.AllowUnencryptedLoopback
                    ? SecurityPolicies.None
                    : SecurityPolicies.Basic256Sha256;
            });

        services.AddTransient(provider => new OpcUaClient(
            provider.GetRequiredService<Func<CancellationToken, Task<ManagedSession>>>(),
            TimeSpan.FromSeconds(connection.TimeoutSeconds)));

        return services;
    }
}
