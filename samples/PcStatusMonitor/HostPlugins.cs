using Microsoft.Extensions.DependencyInjection;

namespace PcStatusMonitor;

internal static class HostPlugins
{
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IPcTimePlugin, WindowsTimePlugin>();
        services.AddSingleton<IPcStatusPlugin, PcStatusPlugin>();
        services.AddSingleton<IPcStatusProbe, WindowsServiceMonitor>();
        services.AddSingleton<IPcStatusProbe, DriveMonitor>();
    }
}