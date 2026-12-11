using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Platform;

/// <summary>
/// Power schemes via the documented powrprof.dll API (instead of parsing localized powercfg output).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPowerService : IPowerService
{
    public Guid? GetActiveScheme()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var ptr) != 0 || ptr == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStructure<Guid>(ptr);
        }
        finally
        {
            LocalFree(ptr);
        }
    }

    public IReadOnlyList<PowerSchemeInfo> ListSchemes()
    {
        var result = new List<PowerSchemeInfo>();
        var buffer = Marshal.AllocHGlobal(16);
        try
        {
            for (uint i = 0; ; i++)
            {
                uint size = 16;
                var rc = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, NativeConstants.AccessScheme, i, buffer, ref size);
                if (rc != 0)
                {
                    break; // ERROR_NO_MORE_ITEMS or failure.
                }

                var id = Marshal.PtrToStructure<Guid>(buffer);
                result.Add(new PowerSchemeInfo(id, ReadName(id)));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return result;
    }

    public bool SetActiveScheme(Guid scheme) => PowerSetActiveScheme(IntPtr.Zero, ref scheme) == 0;

    public Guid? DuplicateScheme(Guid source)
    {
        var dest = IntPtr.Zero;
        if (PowerDuplicateScheme(IntPtr.Zero, ref source, ref dest) != 0 || dest == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStructure<Guid>(dest);
        }
        finally
        {
            LocalFree(dest);
        }
    }

    public bool RenameScheme(Guid scheme, string name)
    {
        var bytes = Encoding.Unicode.GetBytes(name + "\0");
        return PowerWriteFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, bytes, (uint)bytes.Length) == 0;
    }

    public bool DeleteScheme(Guid scheme) => PowerDeleteScheme(IntPtr.Zero, ref scheme) == 0;

    public uint? ReadAcValueIndex(Guid scheme, Guid subgroup, Guid setting) =>
        PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref subgroup, ref setting, out var value) == 0 ? value : null;

    public bool WriteAcValueIndex(Guid scheme, Guid subgroup, Guid setting, uint value)
    {
        if (PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subgroup, ref setting, value) != 0)
        {
            return false;
        }

        // Re-activating the scheme makes the new AC index take effect immediately.
        var active = GetActiveScheme();
        if (active == scheme)
        {
            SetActiveScheme(scheme);
        }

        return true;
    }

    public Guid? GetActiveOverlayScheme()
    {
        try
        {
            // Prefer the user-selected ("actual") overlay — the one PowerSetActiveOverlayScheme writes and that
            // persists across reboots. The "effective" overlay can temporarily differ right after boot (battery
            // saver, OEM power services), which previously made the Power Plan look un-optimized after a reboot.
            if (PowerGetActualOverlayScheme(out var actual) == 0)
            {
                return actual;
            }

            if (PowerGetEffectiveOverlayScheme(out var effective) == 0)
            {
                return effective;
            }
        }
        catch (EntryPointNotFoundException)
        {
            // Older Windows 10 builds without power overlay API.
        }

        return null;
    }

    public bool SetActiveOverlayScheme(Guid overlayScheme)
    {
        try
        {
            return PowerSetActiveOverlayScheme(overlayScheme) == 0;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    public bool IsModernStandbySupported() => GetActiveOverlayScheme() is not null;

    private static string ReadName(Guid scheme)
    {
        uint size = 0;
        if (PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size) != 0 || size == 0)
        {
            return scheme.ToString();
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, buffer, ref size) != 0)
            {
                return scheme.ToString();
            }

            return Marshal.PtrToStringUni(buffer)?.TrimEnd('\0') ?? scheme.ToString();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerEnumerate(IntPtr rootPowerKey, IntPtr schemeGuid, IntPtr subGroupOfPowerSettingsGuid, uint accessFlags, uint index, IntPtr buffer, ref uint bufferSize);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadFriendlyName(IntPtr rootPowerKey, ref Guid schemeGuid, IntPtr subGroupOfPowerSettingsGuid, IntPtr powerSettingGuid, IntPtr buffer, ref uint bufferSize);

    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteFriendlyName(IntPtr rootPowerKey, ref Guid schemeGuid, IntPtr subGroupOfPowerSettingsGuid, IntPtr powerSettingGuid, byte[] buffer, uint bufferSize);

    [DllImport("powrprof.dll")]
    private static extern uint PowerDuplicateScheme(IntPtr rootPowerKey, ref Guid sourceSchemeGuid, ref IntPtr destinationSchemeGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerDeleteScheme(IntPtr rootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, out uint acValueIndex);

    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, uint acValueIndex);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActualOverlayScheme(out Guid actualOverlayGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetEffectiveOverlayScheme(out Guid effectiveOverlayGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveOverlayScheme(Guid overlaySchemeGuid);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
