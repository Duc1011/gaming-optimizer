using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Platform;

/// <summary>
/// 100% anti-cheat safe Win32 process priority and EcoQoS (ProcessPowerThrottling) helper.
/// Uses ONLY standard query/information Win32 APIs — never injects DLLs, never opens memory,
/// never sets REALTIME_PRIORITY_CLASS, and strictly refuses system / anti-cheat processes.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsProcessBoostService : IProcessBoostService
{
    private const uint ProcessSetInformation = 0x0200;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint RealtimePriorityClass = 0x00000100;
    private const int ProcessPowerThrottlingInfoClass = 4;
    private const uint ProcessPowerThrottlingCurrentVersion = 1;
    private const uint ProcessPowerThrottlingExecutionSpeed = 0x1;
    private const uint MonitorDefaultToNearest = 2;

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

    public IReadOnlyList<ProcessSnapshot> ListRunningProcesses()
    {
        var list = new List<ProcessSnapshot>();
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                var wsMb = proc.WorkingSet64 / (1024 * 1024);
                list.Add(new ProcessSnapshot(proc.Id, proc.ProcessName, wsMb));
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

        return list;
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

    public bool SetPriorityClass(int processId, uint priorityClass)
    {
        // Safety guard: NEVER allow REALTIME_PRIORITY_CLASS (can freeze Windows input/audio).
        if (priorityClass == RealtimePriorityClass || IsProtectedPid(processId))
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
            return SetPriorityClassNative(handle, priorityClass);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public bool SetEcoQos(int processId, bool? enabled)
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
            var state = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = ProcessPowerThrottlingCurrentVersion,
                ControlMask = enabled.HasValue ? ProcessPowerThrottlingExecutionSpeed : 0u,
                StateMask = enabled == true ? ProcessPowerThrottlingExecutionSpeed : 0u,
            };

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
    private static extern bool SetProcessInformation(
        IntPtr hProcess,
        int processInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE processInformation,
        int processInformationSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
}
