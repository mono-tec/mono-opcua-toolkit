using System.Text.Json.Serialization;

namespace MonoTec.OpcUa.Client;

public sealed record OpcUaConnectionOptions
{
    private const string PolicyPrefix = "http://opcfoundation.org/UA/SecurityPolicy#";

    public required string EndpointUrl { get; init; }
    public bool AllowUnencryptedLoopback { get; init; }
    public int TimeoutSeconds { get; init; } = 30;
    public string? SecurityMode { get; init; }
    public string? SecurityPolicy { get; init; }
    public string AuthenticationMode { get; init; } = "Anonymous";
    public string? UserName { get; init; }
    public string? Password { get; init; }

    [JsonIgnore]
    public string EffectiveSecurityMode => SecurityMode ??
        (AllowUnencryptedLoopback ? "None" : "SignAndEncrypt");

    [JsonIgnore]
    public string EffectiveSecurityPolicy
    {
        get
        {
            string policy = SecurityPolicy ?? (EffectiveSecurityMode == "None" ? "None" : "Basic256Sha256");
            return policy.StartsWith(PolicyPrefix, StringComparison.Ordinal) ? policy[PolicyPrefix.Length..] : policy;
        }
    }

    internal string SecurityPolicyUri => PolicyPrefix + EffectiveSecurityPolicy;

    public Uri Validate()
    {
        if (!Uri.TryCreate(EndpointUrl, UriKind.Absolute, out Uri? endpoint) ||
            endpoint.Scheme != "opc.tcp" || endpoint.Host.Length == 0 ||
            endpoint.Port is < 1 or > 65535 || endpoint.UserInfo.Length != 0 ||
            endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0)
        {
            throw new ArgumentException("EndpointUrl must be an opc.tcp URL with an explicit port and no credentials, query or fragment.");
        }

        if ((AllowUnencryptedLoopback || EffectiveSecurityMode == "None") && !endpoint.IsLoopback)
            throw new ArgumentException("Unencrypted discovery requires a loopback address.");

        if (TimeoutSeconds is < 1 or > 300)
            throw new ArgumentOutOfRangeException(nameof(TimeoutSeconds), "Use a timeout between 1 and 300 seconds.");

        string mode = EffectiveSecurityMode;
        string policy = EffectiveSecurityPolicy;
        if (mode is not ("None" or "Sign" or "SignAndEncrypt"))
            throw new ArgumentException("SecurityMode must be None, Sign, or SignAndEncrypt.");
        if (policy is not ("None" or "Basic256Sha256" or "Aes128_Sha256_RsaOaep" or "Aes256_Sha256_RsaPss"))
            throw new ArgumentException("SecurityPolicy is not supported.");
        if ((mode == "None") != (policy == "None"))
            throw new ArgumentException("SecurityMode None and SecurityPolicy None must be selected together.");
        if (mode == "None" && !AllowUnencryptedLoopback)
            throw new ArgumentException("SecurityMode None requires an explicit AllowUnencryptedLoopback opt-in.");

        if (AuthenticationMode is not ("Anonymous" or "UserName"))
            throw new ArgumentException("AuthenticationMode must be Anonymous or UserName.");
        if (AuthenticationMode == "UserName" &&
            (mode != "SignAndEncrypt" || string.IsNullOrWhiteSpace(UserName) || string.IsNullOrEmpty(Password)))
        {
            throw new ArgumentException("UserName authentication requires SignAndEncrypt, UserName, and Password.");
        }

        return endpoint;
    }

    public override string ToString() => nameof(OpcUaConnectionOptions);
}
