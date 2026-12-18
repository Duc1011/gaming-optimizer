using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Platform;

/// <summary>Memory list management and timer resolution through ntdll (no external tools).</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsNativeSystem : INativeSystem
{
    private bool _privilegeEnabled;

    public CpuClockReading? SampleCpuClock() => WindowsTelemetry.SampleCpuClock();

    public CpuThermalSample? SampleCpuThermal() => WindowsTelemetry.SampleCpuThermal();

    public GpuTelemetry? QueryNvidiaGpu() => WindowsTelemetry.QueryNvidiaGpu();

    public MemoryStatus GetMemoryStatus()
    {
        var ms = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref ms);
        long totalMb = (long)(ms.ullTotalPhys / (1024 * 1024));
        long availMb = (long)(ms.ullAvailPhys / (1024 * 1024));

        long? standbyMb = null;
        long? freeMb = null;
        if (TryQueryMemoryLists(out var standbyPages, out var freePages))
        {
            var pageSize = Environment.SystemPageSize;
            standbyMb = standbyPages * pageSize / (1024 * 1024);
            freeMb = freePages * pageSize / (1024 * 1024);
        }

        return new MemoryStatus(totalMb, availMb, standbyMb, freeMb);
    }

    public bool PurgeStandbyList(out string error)
    {
        error = string.Empty;
        if (!EnsurePrivilege(out error))
        {
            return false;
        }

        var command = NativeConstants.MemoryPurgeStandbyList;
        var status = NtSetSystemInformation(NativeConstants.SystemMemoryListInformation, ref command, sizeof(int));
        if (status != 0)
        {
            error = $"NTSTATUS 0x{status:X8}";
            return false;
        }

        return true;
    }

    public TimerResolutionInfo? QueryTimerResolution()
    {
        if (NtQueryTimerResolution(out var coarsest, out var finest, out var current) != 0)
        {
            return null;
        }

        return new TimerResolutionInfo(coarsest / 10000.0, finest / 10000.0, current / 10000.0);
    }

    public bool SetTimerResolution(uint desired100ns, bool enable, out uint current100ns) =>
        NtSetTimerResolution(desired100ns, enable, out current100ns) == 0;

    public PowerSource GetCurrentPowerSource()
    {
        var status = new SYSTEM_POWER_STATUS();
        if (!GetSystemPowerStatus(ref status))
        {
            return PowerSource.Unknown;
        }

        // No battery installed (desktop) -> AC.
        if (status.BatteryFlag == 255 || (status.BatteryFlag & 128) != 0)
        {
            return PowerSource.Ac;
        }

        return status.ACLineStatus switch
        {
            1 => PowerSource.Ac,
            0 => PowerSource.Battery,
            _ => PowerSource.Unknown,
        };
    }

    public bool ApplyVisualEffects(bool disableAnimations, bool keepFontSmoothing = true)
    {
        const uint flags = SpiFUpdateIniFile | SpiFSendChange;
        var anim = new ANIMATIONINFO
        {
            cbSize = (uint)Marshal.SizeOf<ANIMATIONINFO>(),
            iMinAnimate = disableAnimations ? 0 : 1,
        };

        var ok = SystemParametersInfoAnimation(SpiSetAnimation, anim.cbSize, ref anim, flags);
        ok &= SystemParametersInfoPtr(SpiSetClientAreaAnimation, 0, disableAnimations ? IntPtr.Zero : new IntPtr(1), flags);
        ok &= SystemParametersInfoPtr(SpiSetDropShadow, 0, disableAnimations ? IntPtr.Zero : new IntPtr(1), flags);
        ok &= SystemParametersInfoPtr(SpiSetFontSmoothing, keepFontSmoothing ? 1u : 0u, IntPtr.Zero, flags);
        return ok;
    }

    public bool BroadcastSettingChange(string area = "ImmersiveColorSet")
    {
        var res = SendMessageTimeout(
            new IntPtr(0xFFFF), // HWND_BROADCAST
            WmSettingChange,
            IntPtr.Zero,
            area,
            SmtoAbortIfHung,
            1000,
            out _);
        return res != IntPtr.Zero;
    }

    public SystemLoadInfo? GetSystemLoad()
    {
        var totalProcs = 0;
        var privateMemory = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var dedicatedVram = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var vramByPid = WindowsTelemetry.QueryProcessDedicatedVramBytes();

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                totalProcs++;
                var name = proc.ProcessName;
                if (ProcessBoostRules.IsKnownNonGameApp(name) && !ProcessBoostRules.IsProtectedProcess(name))
                {
                    privateMemory[name] = privateMemory.GetValueOrDefault(name) + proc.PrivateMemorySize64;
                    if (vramByPid.TryGetValue(proc.Id, out var vramBytes) && vramBytes > 0)
                    {
                        dedicatedVram[name] = dedicatedVram.GetValueOrDefault(name) + vramBytes;
                    }
                }
            }
            catch
            {
                // Process exited or access denied.
            }
            finally
            {
                proc.Dispose();
            }
        }

        const long minPrivateBytes = 256L * 1024 * 1024;
        const long minVramBytes = 32L * 1024 * 1024;
        var largest = privateMemory.Where(app => app.Value >= minPrivateBytes).OrderByDescending(app => app.Value).ToList();
        var vramHogs = dedicatedVram.Where(app => app.Value >= minVramBytes).OrderByDescending(app => app.Value).ToList();
        var totalVramMb = dedicatedVram.Values.Sum() / (1024 * 1024);
        var vramNames = vramHogs
            .Select(app => $"{app.Key} ({app.Value / (1024 * 1024)} MiB)")
            .ToList();

        return new SystemLoadInfo(
            totalProcs,
            largest.Count,
            largest.Sum(app => app.Value) / (1024 * 1024),
            largest.Select(app => app.Key).ToList(),
            totalVramMb,
            vramNames);
    }

    private bool TryQueryMemoryLists(out long standbyPages, out long freePages)
    {
        standbyPages = 0;
        freePages = 0;
        if (!EnsurePrivilege(out _))
        {
            return false;
        }

        // SYSTEM_MEMORY_LIST_INFORMATION: ZeroPageCount, FreePageCount, ModifiedPageCount,
        // ModifiedNoWritePageCount, BadPageCount, PageCountByPriority[8], RepurposedPagesByPriority[8],
        // ModifiedPageCountPageFile — all ULONG_PTR (layout from phnt/ntexapi.h).
        const int fields = 22;
        var size = IntPtr.Size * fields;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (NtQuerySystemInformation(NativeConstants.SystemMemoryListInformation, buffer, size, out _) != 0)
            {
                return false;
            }

            long Read(int index) => Marshal.ReadIntPtr(buffer, index * IntPtr.Size).ToInt64();

            freePages = Read(0) + Read(1);
            for (var i = 5; i < 13; i++)
            {
                standbyPages += Read(i);
            }

            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private bool EnsurePrivilege(out string error)
    {
        error = string.Empty;
        if (_privilegeEnabled)
        {
            return true;
        }

        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out var token))
        {
            error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            return false;
        }

        try
        {
            if (!LookupPrivilegeValue(null, NativeConstants.SeProfileSingleProcessPrivilege, out var luid))
            {
                error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }

            var tp = new TOKEN_PRIVILEGES { PrivilegeCount = 1, Luid = luid, Attributes = SePrivilegeEnabled };
            if (!AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero) || Marshal.GetLastWin32Error() != 0)
            {
                error = "Thiếu quyền SeProfileSingleProcessPrivilege (cần chạy bằng Administrator).";
                return false;
            }

            _privilegeEnabled = true;
            return true;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint TokenQuery = 0x0008;
    private const uint SePrivilegeEnabled = 0x00000002;
    private const uint SpiSetAnimation = 0x0049;
    private const uint SpiSetFontSmoothing = 0x004B;
    private const uint SpiSetDropShadow = 0x1025;
    private const uint SpiSetClientAreaAnimation = 0x1043;
    private const uint SpiFUpdateIniFile = 0x01;
    private const uint SpiFSendChange = 0x02;
    private const uint WmSettingChange = 0x001A;
    private const uint SmtoAbortIfHung = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ANIMATIONINFO
    {
        public uint cbSize;
        public int iMinAnimate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public LUID Luid;
        public uint Attributes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int systemInformationClass, ref int systemInformation, int systemInformationLength);

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int systemInformationClass, IntPtr systemInformation, int systemInformationLength, out int returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryTimerResolution(out uint minimumResolution, out uint maximumResolution, out uint currentResolution);

    [DllImport("ntdll.dll")]
    private static extern int NtSetTimerResolution(uint desiredResolution, [MarshalAs(UnmanagedType.U1)] bool setResolution, out uint currentResolution);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? lpSystemName, string lpName, out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAllPrivileges, ref TOKEN_PRIVILEGES newState, uint bufferLength, IntPtr previousState, IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(ref SYSTEM_POWER_STATUS status);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool SystemParametersInfoAnimation(uint uiAction, uint uiParam, ref ANIMATIONINFO pvParam, uint fWinIni);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool SystemParametersInfoPtr(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        IntPtr wParam,
        string lParam,
        uint fuFlags,
        uint uTimeout,
        out IntPtr lpdwResult);
}
