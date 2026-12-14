using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Hardware;
using Microsoft.Win32;

namespace GameOptimizer.Core.Platform;

/// <summary>
/// Uses Windows scheduling APIs for process priority, EcoQoS, CPU Sets, and I/O &amp; Page priority.
/// System and anti-cheat processes are strictly excluded.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsProcessBoostService : IProcessBoostService
{
    private const uint ProcessSetInformation = 0x0200;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ProcessSetLimitedInformation = 0x2000;
    private const int ProcessPowerThrottlingInfoClass = 4;
    private const uint ProcessPowerThrottlingCurrentVersion = 1;
    private const uint ProcessPowerThrottlingExecutionSpeed = 0x1;
    private const uint MonitorDefaultToNearest = 2;
    private const int ProcessIoPriorityInfoClass = 33;
    private const int ProcessPagePriorityInfoClass = 39;

    private bool _topologyCached;
    private CpuSetTopology? _cachedTopology;

    public ForegroundProcessInfo? GetForegroundProcess()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return null;
        }

        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0)
        {
            return null;
        }

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            var name = proc.ProcessName;
            string? path = null;
            try
            {
                path = proc.MainModule?.FileName;
            }
            catch
            {
                // Protected / elevated process path unavailable — safe to ignore.
            }

            var wsMb = proc.WorkingSet64 / (1024 * 1024);
            var isFullscreen = IsWindowFullscreen(hwnd);
            return new ForegroundProcessInfo((int)pid, name, path, isFullscreen, wsMb);
        }
        catch
        {
            return null;
        }
    }

    public IReadOnlyList<BackgroundCpuSample> SampleBackgroundCpu()
    {
        var samples = new List<BackgroundCpuSample>();
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                var name = proc.ProcessName;
                if (ProcessBoostRules.IsThrottleCandidate(name))
                {
                    var timing = ReadCpuSample(proc.Id);
                    samples.Add(new BackgroundCpuSample(proc.Id, name, timing?.Identity, timing?.CpuTicks));
                }
            }
            catch
            {
                // Process exited or inaccessible.
            }
            finally
            {
                proc.Dispose();
            }
        }

        return samples;
    }

    private static (long Identity, long CpuTicks)? ReadCpuSample(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return GetProcessTimes(handle, out var creation, out _, out var kernel, out var user)
                ? (creation, kernel + user)
                : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public uint? GetPriorityClass(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var cls = GetPriorityClassNative(handle);
            return cls == 0 ? null : cls;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public long? GetProcessIdentity(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return ReadCreationTime(handle);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public bool SetPriorityClass(int processId, uint priorityClass, long expectedIdentity)
    {
        // Safety guard: NEVER allow REALTIME_PRIORITY_CLASS (can freeze Windows input/audio).
        if (priorityClass == ProcessBoostRules.RealtimePriorityClass || IsProtectedPid(processId))
        {
            return false;
        }

        var handle = OpenProcess(ProcessSetInformation | ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return ReadCreationTime(handle) == expectedIdentity && SetPriorityClassNative(handle, priorityClass);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public bool TryGetEcoQos(int processId, out bool? enabled)
    {
        enabled = null;
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (!TryReadPowerThrottling(handle, out var state))
            {
                return false;
            }

            enabled = (state.ControlMask & ProcessPowerThrottlingExecutionSpeed) == 0
                ? null
                : (state.StateMask & ProcessPowerThrottlingExecutionSpeed) != 0;
            return true;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public bool SetEcoQos(int processId, bool? enabled, long expectedIdentity)
    {
        if (IsProtectedPid(processId))
        {
            return false;
        }

        var handle = OpenProcess(ProcessSetInformation | ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (ReadCreationTime(handle) != expectedIdentity || !TryReadPowerThrottling(handle, out var state))
            {
                return false;
            }

            state.ControlMask &= ~ProcessPowerThrottlingExecutionSpeed;
            state.StateMask &= state.ControlMask;
            if (enabled.HasValue)
            {
                state.ControlMask |= ProcessPowerThrottlingExecutionSpeed;
                state.StateMask |= enabled.Value ? ProcessPowerThrottlingExecutionSpeed : 0u;
            }

            return SetProcessInformation(
                handle,
                ProcessPowerThrottlingInfoClass,
                ref state,
                Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public CpuSetTopology? GetCpuSetTopology()
    {
        if (_topologyCached)
        {
            return _cachedTopology;
        }

        _topologyCached = true;
        try
        {
            _cachedTopology = QueryCpuSetTopology();
        }
        catch
        {
            _cachedTopology = null;
        }

        return _cachedTopology;
    }

    private static CpuSetTopology? QueryCpuSetTopology()
    {
        uint needed = 0;
        GetSystemCpuSetInformation(IntPtr.Zero, 0, out needed, IntPtr.Zero, 0);
        if (needed == 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!GetSystemCpuSetInformation(buffer, needed, out needed, IntPtr.Zero, 0))
            {
                return null;
            }

            var sets = new List<(uint Id, byte Llc, byte Eff)>();
            var offset = 0;
            while (offset + 20 <= needed)
            {
                var size = Marshal.ReadInt32(buffer, offset);
                var type = Marshal.ReadInt32(buffer, offset + 4);
                if (size <= 0)
                {
                    break;
                }

                if (type == 0) // CpuSetInformation
                {
                    var id = unchecked((uint)Marshal.ReadInt32(buffer, offset + 8));
                    var llc = Marshal.ReadByte(buffer, offset + 16);
                    var eff = Marshal.ReadByte(buffer, offset + 18);
                    sets.Add((id, llc, eff));
                }

                offset += size;
            }

            if (sets.Count == 0)
            {
                return null;
            }

            var effClasses = sets.Select(s => s.Eff).Distinct().ToList();
            if (effClasses.Count > 1)
            {
                var maxEff = effClasses.Max();
                var pCores = sets.Where(s => s.Eff == maxEff).Select(s => s.Id).ToArray();
                var eCores = sets.Where(s => s.Eff < maxEff).Select(s => s.Id).ToArray();
                if (pCores.Length > 0 && eCores.Length > 0)
                {
                    return new CpuSetTopology(pCores, eCores, "Intel Hybrid P/E-Core");
                }
            }

            var llcGroups = sets.Select(s => s.Llc).Distinct().OrderBy(x => x).ToList();
            if (llcGroups.Count == 2 && IsDualCcdX3dHost())
            {
                // CCD0 (lowest LLC index) carries 3D V-Cache on Dual-CCD Ryzen X3D processors.
                var vcacheLlc = llcGroups[0];
                var primary = sets.Where(s => s.Llc == vcacheLlc).Select(s => s.Id).ToArray();
                var secondary = sets.Where(s => s.Llc != vcacheLlc).Select(s => s.Id).ToArray();
                if (primary.Length > 0 && secondary.Length > 0)
                {
                    return new CpuSetTopology(primary, secondary, "AMD Dual-CCD 3D V-Cache");
                }
            }

            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static bool IsDualCcdX3dHost()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(RegistryPaths.CentralProcessor0);
            var name = key?.GetValue("ProcessorNameString") as string ?? string.Empty;
            return HardwareRules.IsDualCcdX3D(name);
        }
        catch
        {
            return false;
        }
    }

    public bool SetProcessDefaultCpuSets(int processId, uint[]? cpuSetIds, long expectedIdentity)
    {
        if (IsProtectedPid(processId))
        {
            return false;
        }

        var handle = OpenProcess(ProcessSetLimitedInformation | ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (ReadCreationTime(handle) != expectedIdentity)
            {
                return false;
            }

            var count = (uint)(cpuSetIds?.Length ?? 0);
            return SetProcessDefaultCpuSetsNative(handle, count == 0 ? null : cpuSetIds, count);
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public int? GetIoPriority(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var value = 0;
            return NtQueryInformationProcessInt(handle, ProcessIoPriorityInfoClass, ref value, sizeof(int), out _) == 0
                ? value
                : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public bool SetIoPriority(int processId, int ioPriority, long expectedIdentity)
    {
        if (IsProtectedPid(processId) || ioPriority is < 0 or > 2)
        {
            return false;
        }

        var handle = OpenProcess(ProcessSetInformation | ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (ReadCreationTime(handle) != expectedIdentity)
            {
                return false;
            }

            return NtSetInformationProcessInt(handle, ProcessIoPriorityInfoClass, ref ioPriority, sizeof(int)) == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public int? GetPagePriority(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var value = 0;
            return NtQueryInformationProcessInt(handle, ProcessPagePriorityInfoClass, ref value, sizeof(int), out _) == 0
                ? value
                : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public bool SetPagePriority(int processId, int pagePriority, long expectedIdentity)
    {
        if (IsProtectedPid(processId) || pagePriority is < 1 or > 5)
        {
            return false;
        }

        var handle = OpenProcess(ProcessSetInformation | ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (ReadCreationTime(handle) != expectedIdentity)
            {
                return false;
            }

            return NtSetInformationProcessInt(handle, ProcessPagePriorityInfoClass, ref pagePriority, sizeof(int)) == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static long? ReadCreationTime(IntPtr handle) =>
        GetProcessTimes(handle, out var creation, out _, out _, out _) ? creation : null;

    private static bool TryReadPowerThrottling(IntPtr handle, out PROCESS_POWER_THROTTLING_STATE state)
    {
        state = new PROCESS_POWER_THROTTLING_STATE { Version = ProcessPowerThrottlingCurrentVersion };
        try
        {
            return GetProcessInformation(handle, ProcessPowerThrottlingInfoClass, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static bool IsProtectedPid(int processId)
    {
        if (processId <= 4 || processId == Environment.ProcessId)
        {
            return true;
        }

        try
        {
            using var proc = Process.GetProcessById(processId);
            return ProcessBoostRules.IsProtectedProcess(proc.ProcessName);
        }
        catch
        {
            return true;
        }
    }

    private static bool IsWindowFullscreen(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
        {
            return false;
        }

        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi))
        {
            return false;
        }

        var winW = rect.Right - rect.Left;
        var winH = rect.Bottom - rect.Top;
        var monW = mi.rcMonitor.Right - mi.rcMonitor.Left;
        var monH = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
        return monW > 0 && monH > 0 && winW >= monW - 2 && winH >= monH - 2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", EntryPoint = "GetPriorityClass", SetLastError = true)]
    private static extern uint GetPriorityClassNative(IntPtr hProcess);

    [DllImport("kernel32.dll", EntryPoint = "SetPriorityClass", SetLastError = true)]
    private static extern bool SetPriorityClassNative(IntPtr hProcess, uint dwPriorityClass);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(IntPtr hProcess, out long creation, out long exit, out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessInformation(
        IntPtr hProcess,
        int processInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE processInformation,
        int processInformationSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess,
        int processInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE processInformation,
        int processInformationSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemCpuSetInformation(
        IntPtr information,
        uint bufferLength,
        out uint returnedLength,
        IntPtr process,
        uint flags);

    [DllImport("kernel32.dll", EntryPoint = "SetProcessDefaultCpuSets", SetLastError = true)]
    private static extern bool SetProcessDefaultCpuSetsNative(
        IntPtr process,
        [In] uint[]? cpuSetIds,
        uint cpuSetIdCount);

    [DllImport("ntdll.dll", EntryPoint = "NtQueryInformationProcess")]
    private static extern int NtQueryInformationProcessInt(
        IntPtr processHandle,
        int processInformationClass,
        ref int processInformation,
        int processInformationLength,
        out int returnLength);

    [DllImport("ntdll.dll", EntryPoint = "NtSetInformationProcess")]
    private static extern int NtSetInformationProcessInt(
        IntPtr processHandle,
        int processInformationClass,
        ref int processInformation,
        int processInformationLength);
}
