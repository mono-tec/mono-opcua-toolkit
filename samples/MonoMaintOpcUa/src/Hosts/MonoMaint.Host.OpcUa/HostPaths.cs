namespace MonoMaint.Host.OpcUa;

internal sealed record HostPaths(string Root)
{
    public string Config => Path.Combine(Root, "config");
    public string Settings => Path.Combine(Config, "appsettings.json");
    public string PortSettings => Path.Combine(Config, "web-port.json");
    public string Logs => Path.Combine(Root, "logs");
    public string Pki => Path.Combine(Root, "pki");
    public string Ready => Path.Combine(Logs, "service.ready");

    public static HostPaths Open(string? requestedRoot, bool serviceMode)
    {
        if (requestedRoot is not null && !Path.IsPathFullyQualified(requestedRoot))
            throw new ArgumentException("--data-dir must be an absolute path.");

        var folder = serviceMode ? Environment.SpecialFolder.CommonApplicationData : Environment.SpecialFolder.LocalApplicationData;
        var paths = new HostPaths(Path.GetFullPath(requestedRoot ??
            Path.Combine(Environment.GetFolderPath(folder), "mono-tec", "MonoMaintOpcUa")));
        if (serviceMode)
        {
            if (!File.Exists(paths.Settings))
                throw new FileNotFoundException("The service configuration file is missing.", paths.Settings);
        }
        else
        {
            Directory.CreateDirectory(paths.Config);
            if (!File.Exists(paths.Settings))
                File.Copy(Path.Combine(AppContext.BaseDirectory, "config", "appsettings.example.json"), paths.Settings);
        }

        Directory.CreateDirectory(paths.Logs);
        Directory.CreateDirectory(paths.Pki);
        return paths;
    }
}
