namespace MonoTec.OpcUa.Client;

public sealed record OpcUaConnectionOptions
{
    public required string EndpointUrl { get; init; }

    public bool AllowUnencryptedLoopback { get; init; }

    public int TimeoutSeconds { get; init; } = 30;

    public Uri Validate()
    {
        if (!Uri.TryCreate(EndpointUrl, UriKind.Absolute, out Uri? endpoint) ||
            endpoint.Scheme != "opc.tcp" || endpoint.Host.Length == 0 ||
            endpoint.Port is < 1 or > 65535 || endpoint.UserInfo.Length != 0 ||
            endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0)
        {
            throw new ArgumentException("EndpointUrl must be an opc.tcp URL with an explicit port and no credentials, query or fragment.");
        }

        if (AllowUnencryptedLoopback && !endpoint.IsLoopback)
        {
            throw new ArgumentException("Unencrypted discovery requires a loopback address.");
        }

        if (TimeoutSeconds is < 1 or > 300)
        {
            throw new ArgumentOutOfRangeException(nameof(TimeoutSeconds), "Use a timeout between 1 and 300 seconds.");
        }

        return endpoint;
    }
}
