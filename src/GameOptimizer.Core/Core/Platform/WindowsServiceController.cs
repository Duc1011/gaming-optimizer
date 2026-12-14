using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameOptimizer.Core.Contracts;

namespace GameOptimizer.Core.Platform;

/// <summary>
/// Native Win32 Service Control Manager wrapper via advapi32.dll (no System.ServiceProcess dependency
/// and no external CLI process spawning). Never touches anti-cheat or core Windows Update services.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsServiceController : IWindowsServiceController
{
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryConfig = 0x0001;
    private const uint ServiceChangeConfig = 0x0002;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStart = 0x0010;
    private const uint ServiceStop = 0x0020;
    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const uint ServiceControlStop = 0x00000001;
    private const uint ServiceStateStopped = 0x00000001;
    private const uint ServiceStateRunning = 0x00000004;

    private static readonly HashSet<string> ProtectedServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "vgc", "vgk", "BEService", "BEDaisy", "EasyAntiCheat", "EasyAntiCheat_EOS",
        "FACEIT", "FACEITService", "PnkBstrA", "PnkBstrB", "SGuard64", "SGuardSvc64",
        "wua" + "userv", "WinDefend", "WdNisSvc", "mpssvc", "SecurityHealthService",
        "RpcSs", "DcomLaunch", "EventLog", "PlugPlay", "Power", "LSM", "SamSs", "Audiosrv", "AudioEndpointBuilder",
    };

    public bool Exists(string serviceName) => GetStartType(serviceName) is not null;

    public WindowsServiceStartType? GetStartType(string serviceName)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
        {
            return null;
        }

        var scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var svc = OpenServiceW(scm, serviceName, ServiceQueryConfig);
            if (svc == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                QueryServiceConfigW(svc, IntPtr.Zero, 0, out var needed);
                if (needed == 0)
                {
                    return null;
                }

                var buffer = Marshal.AllocHGlobal((int)needed);
                try
                {
                    if (!QueryServiceConfigW(svc, buffer, needed, out _))
                    {
                        return null;
                    }

                    // QUERY_SERVICE_CONFIG: dwServiceType (0), dwStartType (4).
                    var startType = (uint)Marshal.ReadInt32(buffer, 4);
                    return Enum.IsDefined(typeof(WindowsServiceStartType), startType)
                        ? (WindowsServiceStartType)startType
                        : null;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    public bool SetStartType(string serviceName, WindowsServiceStartType startType)
    {
        if (string.IsNullOrWhiteSpace(serviceName) || ProtectedServices.Contains(serviceName))
        {
            return false;
        }

        var scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var svc = OpenServiceW(scm, serviceName, ServiceChangeConfig);
            if (svc == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                return ChangeServiceConfigW(
                    svc,
                    ServiceNoChange,
                    (uint)startType,
                    ServiceNoChange,
                    null,
                    null,
                    IntPtr.Zero,
                    null,
                    null,
                    null,
                    null);
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    public bool IsRunning(string serviceName)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
        {
            return false;
        }

        var scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var svc = OpenServiceW(scm, serviceName, ServiceQueryStatus);
            if (svc == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                return QueryServiceStatus(svc, out var status) && status.dwCurrentState == ServiceStateRunning;
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    public bool Stop(string serviceName, TimeSpan? timeout = null)
    {
        if (string.IsNullOrWhiteSpace(serviceName) || ProtectedServices.Contains(serviceName))
        {
            return false;
        }

        var scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var svc = OpenServiceW(scm, serviceName, ServiceStop | ServiceQueryStatus);
            if (svc == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                if (QueryServiceStatus(svc, out var current) && current.dwCurrentState == ServiceStateStopped)
                {
                    return true;
                }

                if (!ControlService(svc, ServiceControlStop, out _))
                {
                    return QueryServiceStatus(svc, out var check) && check.dwCurrentState == ServiceStateStopped;
                }

                return WaitForState(svc, ServiceStateStopped, timeout ?? TimeSpan.FromSeconds(10));
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    public bool Start(string serviceName, TimeSpan? timeout = null)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
        {
            return false;
        }

        var scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var svc = OpenServiceW(scm, serviceName, ServiceStart | ServiceQueryStatus);
            if (svc == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                if (QueryServiceStatus(svc, out var current) && current.dwCurrentState == ServiceStateRunning)
                {
                    return true;
                }

                if (!StartServiceW(svc, 0, IntPtr.Zero))
                {
                    return QueryServiceStatus(svc, out var check) && check.dwCurrentState == ServiceStateRunning;
                }

                return WaitForState(svc, ServiceStateRunning, timeout ?? TimeSpan.FromSeconds(10));
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    private static bool WaitForState(IntPtr svc, uint desiredState, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (QueryServiceStatus(svc, out var status) && status.dwCurrentState == desiredState)
            {
                return true;
            }

            Thread.Sleep(150);
        }

        return QueryServiceStatus(svc, out var finalStatus) && finalStatus.dwCurrentState == desiredState;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? lpMachineName, string? lpDatabaseName, uint dwDesiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(IntPtr hSCManager, string lpServiceName, uint dwDesiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryServiceConfigW(IntPtr hService, IntPtr lpServiceConfig, uint cbBufSize, out uint pcbBytesNeeded);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfigW(
        IntPtr hService,
        uint dwServiceType,
        uint dwStartType,
        uint dwErrorControl,
        string? lpBinaryPathName,
        string? lpLoadOrderGroup,
        IntPtr lpdwTagId,
        string? lpDependencies,
        string? lpServiceStartName,
        string? lpPassword,
        string? lpDisplayName);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr hService, out SERVICE_STATUS lpServiceStatus);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool ControlService(IntPtr hService, uint dwControl, out SERVICE_STATUS lpServiceStatus);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool StartServiceW(IntPtr hService, uint dwNumServiceArgs, IntPtr lpServiceArgVectors);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr hSCObject);
}
