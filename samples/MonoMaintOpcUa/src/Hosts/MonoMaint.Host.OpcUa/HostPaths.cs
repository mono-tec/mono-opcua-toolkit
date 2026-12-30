namespace MonoMaint.Host.OpcUa;

internal sealed record HostPaths(string Root)
{
    public string Config => Path.Combine(Root, "config");
    public string Settings => Path.Combine(Config, "appsettings.json");
    public string PortSettings => Path.Combine(Config, "web-port.json");
    public string Logs => Path.Combine(Root, "logs");
    public string Pki => Path.Combine(Root, "pki");
    public string Ready => Path.Combine(Logs, "service.ready");

    public static HostPaths Resolve(string? requestedRoot, bool serviceMode)
    {
        if (requestedRoot is not null && !Path.IsPathFullyQualified(requestedRoot))
            throw new ArgumentException("--data-dir must be an absolute path.");

        var folder = serviceMode ? Environment.SpecialFolder.CommonApplicationData : Environment.SpecialFolder.LocalApplicationData;
        return new HostPaths(Path.GetFullPath(requestedRoot ??
            Path.Combine(Environment.GetFolderPath(folder), "mono-tec", "MonoMaintOpcUa")));
    }

    public void Prepare(bool serviceMode)
    {
        if (serviceMode)
        {
            if (!File.Exists(Settings))
                throw new FileNotFoundException("The service configuration file is missing.", Settings);
        }
        else
        {
            Directory.CreateDirectory(Config);
            if (!File.Exists(Settings))
                File.Copy(Path.Combine(AppContext.BaseDirectory, "config", "appsettings.example.json"), Settings);
        }

        Directory.CreateDirectory(Pki);
    }
}
