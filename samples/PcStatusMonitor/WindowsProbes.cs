using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace PcStatusMonitor;

internal sealed class WindowsServiceMonitor : IPcStatusProbe
{
    public string Type => nameof(WindowsServiceMonitor);

    public Func<ProbeResult> Configure(JsonElement settings)
    {
        string? name = settings.Deserialize<ServiceSettings>(AppSettings.JsonOptions)?.ServiceName;
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Contains('\0')) throw new ArgumentException("Invalid service name.");
        return () => Check(name);
    }

    private static ProbeResult Check(string name)
    {
        using ServiceHandle manager = OpenSCManager(null, null, 0x0001);
        if (manager.IsInvalid) return new(ProbeState.Error, Marshal.GetLastPInvokeError());

        using ServiceHandle service = OpenService(manager, name, 0x0004);
        if (service.IsInvalid) return new(ProbeState.Error, Marshal.GetLastPInvokeError());

        if (!QueryServiceStatus(service, out ServiceStatus status))
            return new(ProbeState.Error, Marshal.GetLastPInvokeError());

        return new(status.CurrentState == 4 ? ProbeState.On : ProbeState.Off);
    }

    private sealed record ServiceSettings(string ServiceName);

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode,
            ServiceSpecificExitCode, CheckPoint, WaitHint;
    }

    private sealed class ServiceHandle() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ServiceHandle OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ServiceHandle OpenService(ServiceHandle manager, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(ServiceHandle service, out ServiceStatus status);

    [DllImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(nint handle);
}

internal sealed class DriveMonitor : IPcStatusProbe
{
    public string Type => nameof(DriveMonitor);

    public Func<ProbeResult> Configure(JsonElement settings)
    {
        string? letter = settings.Deserialize<DriveSettings>(AppSettings.JsonOptions)?.DriveLetter?.ToUpperInvariant();
        if (letter is not { Length: 1 } || letter[0] is < 'A' or > 'Z')
            throw new ArgumentException("DriveLetter must be one letter from A to Z.");

        return () => Check(letter[0]);
    }

    private static ProbeResult Check(char letter)
    {
        uint drives = GetLogicalDrives();
        if (drives == 0) return new(ProbeState.Error, Marshal.GetLastPInvokeError());
        if ((drives & (1u << (letter - 'A'))) == 0) return new(ProbeState.Off);

        // Return removable-media errors to this thread rather than showing a modal dialog.
        const uint failCriticalErrors = 0x0001;
        if (!SetThreadErrorMode(GetThreadErrorMode() | failCriticalErrors, out uint previousMode))
            return new(ProbeState.Error, Marshal.GetLastPInvokeError());

        try
        {
            return GetVolumeInformation($"{letter}:\\", 0, 0, 0, 0, 0, 0, 0)
                ? new(ProbeState.On)
                : FromVolumeError(Marshal.GetLastPInvokeError());
        }
        finally { SetThreadErrorMode(previousMode, out _); }
    }

    internal static ProbeResult FromVolumeError(int error) => error switch
    {
        15 or 21 or 1112 or 1167 => new(ProbeState.Off), // Invalid drive, not ready, no media, disconnected.
        _ => new(ProbeState.Error, error)
    };

    private sealed record DriveSettings(string DriveLetter);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetLogicalDrives();

    [DllImport("kernel32.dll")]
    private static extern uint GetThreadErrorMode();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadErrorMode(uint mode, out uint previousMode);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformation(string root, nint volumeName, uint volumeNameSize,
        nint serialNumber, nint maximumComponentLength, nint fileSystemFlags, nint fileSystemName, uint fileSystemNameSize);
}
