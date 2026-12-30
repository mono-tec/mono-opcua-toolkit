using Opc.Ua;

namespace MonoTec.OpcUa.Client;

internal static class OpcUaEndpointSelection
{
    public static void Report(ArrayOf<EndpointDescription> endpoints, Action<string>? reportDiscovery)
    {
        if (reportDiscovery is null)
            return;

        if (endpoints.Count == 0)
            reportDiscovery("The server advertised no endpoints.");

        foreach (EndpointDescription endpoint in endpoints)
        {
            string address = Uri.TryCreate(endpoint.EndpointUrl, UriKind.Absolute, out Uri? url)
                ? url.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped) : "(invalid URL)";
            string policy = endpoint.SecurityPolicyUri is { } policyUri
                ? SecurityPolicies.Default.GetDisplayName(policyUri) ?? "(unknown policy)" : "(unknown policy)";
            string authentication = string.Join(", ", (endpoint.UserIdentityTokens.ToArray() ?? []).Select(item => item.TokenType).Distinct());
            reportDiscovery($"{address} | {endpoint.SecurityMode} | {policy} | {authentication}");
        }
    }

    public static ConfiguredEndpoint Select(
        ArrayOf<EndpointDescription> endpoints, Uri discoveryUri, OpcUaConnectionOptions connection,
        EndpointConfiguration configuration)
    {
        MessageSecurityMode mode = Enum.Parse<MessageSecurityMode>(connection.EffectiveSecurityMode);
        UserTokenType token = connection.AuthenticationMode == "UserName" ? UserTokenType.UserName : UserTokenType.Anonymous;
        EndpointDescription? selected = null;
        Uri? selectedUrl = null;
        int selectedToken = -1;

        foreach (EndpointDescription endpoint in endpoints)
        {
            Uri.TryCreate(endpoint.EndpointUrl, UriKind.Absolute, out Uri? advertisedUrl);

            if (selected is not null || advertisedUrl?.Scheme != discoveryUri.Scheme ||
                advertisedUrl.UserInfo.Length != 0 || advertisedUrl.Query.Length != 0 || advertisedUrl.Fragment.Length != 0 ||
                endpoint.TransportProfileUri != Profiles.UaTcpTransport || endpoint.SecurityMode != mode ||
                endpoint.SecurityPolicyUri != connection.SecurityPolicyUri)
                continue;

            for (int index = 0; index < endpoint.UserIdentityTokens.Count; index++)
            {
                if (endpoint.UserIdentityTokens[index].TokenType != token)
                    continue;

                selected = endpoint;
                selectedUrl = advertisedUrl;
                selectedToken = index;
                break;
            }
        }

        if (selected is null || selectedUrl is null)
            throw new OpcUaEndpointSelectionException(connection, endpoints.Count);

        // Retain the advertised endpoint path while connecting to the host and port used for discovery.
        var normalized = new UriBuilder(selectedUrl) { Host = discoveryUri.IdnHost, Port = discoveryUri.Port };
        EndpointDescription endpointForSession = CoreUtils.Clone(selected)!;
        endpointForSession.EndpointUrl = normalized.Uri.AbsoluteUri;
        return new ConfiguredEndpoint(null, endpointForSession, configuration)
        {
            UpdateBeforeConnect = false,
            SelectedUserTokenPolicyIndex = selectedToken
        };
    }
}

/// <summary>The server did not advertise an endpoint matching the configured connection.</summary>
public sealed class OpcUaEndpointSelectionException : InvalidOperationException
{
    internal OpcUaEndpointSelectionException(OpcUaConnectionOptions options, int advertisedCount)
        : base($"No discovered OPC UA endpoint matched {options.EffectiveSecurityMode} / " +
            $"{options.EffectiveSecurityPolicy} / {options.AuthenticationMode}. Endpoints advertised: {advertisedCount}.")
    {
        AdvertisedCount = advertisedCount;
    }

    public int AdvertisedCount { get; }
}
