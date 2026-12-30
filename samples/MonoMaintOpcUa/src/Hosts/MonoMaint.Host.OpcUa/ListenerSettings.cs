using System.Net;

namespace MonoMaint.Host.OpcUa;

internal sealed class ListenerSettings
{
    public string Address { get; init; } = "localhost";
    public int Port { get; set; } = 8080;
    public string? PublicHost { get; init; }
    public string? AllowedWindowsGroup { get; init; }
    public string? CertificatePath { get; init; }
    public string? CertificatePassword { get; init; }
    public bool AllowInsecureLan { get; init; }
    public bool UseHttps => !Loopback && !AllowInsecureLan;
    public bool WindowsAuthentication => !Loopback && !string.IsNullOrWhiteSpace(AllowedWindowsGroup);

    public IPAddress? IpAddress => IPAddress.TryParse(Address, out var address) ? address : null;
    public bool Loopback => Address == "localhost" || (IpAddress is { } ip && IPAddress.IsLoopback(ip));

    public void Validate()
    {
        if (Port is < 1 or > 65535)
            throw new ArgumentException("Web のポートは 1～65535 の範囲で指定してください。");

        if (Address != "localhost" && (IpAddress is null || IPAddress.Any.Equals(IpAddress) || IPAddress.IPv6Any.Equals(IpAddress)))
            throw new ArgumentException("Web.Address は localhost または具体的な IP アドレスで指定してください。");

        if (!Loopback && !string.IsNullOrWhiteSpace(PublicHost) && Uri.CheckHostName(PublicHost) == UriHostNameType.Unknown)
            throw new ArgumentException("Web.PublicHost にはホスト名または IP アドレスを指定してください。");
        if (UseHttps && (string.IsNullOrWhiteSpace(PublicHost) || string.IsNullOrWhiteSpace(CertificatePath)))
            throw new ArgumentException("LAN の HTTPS 公開には TLS 証明書と公開ホスト名が必要です。");
    }

    public IReadOnlyList<string> Origins => Address == "localhost"
        ? new[] { "localhost", "127.0.0.1", "[::1]" }
            .Select(host => new UriBuilder("http", host, Port).Uri.GetLeftPart(UriPartial.Authority)).ToArray()
        : [new UriBuilder(UseHttps ? "https" : "http", Loopback ? IpAddress!.ToString() : PublicHost ?? Address, Port)
            .Uri.GetLeftPart(UriPartial.Authority)];
}
