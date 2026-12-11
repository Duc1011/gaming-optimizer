using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace GameOptimizer.Core.Platform;

/// <summary>
/// Edits the local Group Policy object through the documented <c>IGroupPolicyObject</c> COM API (GPEdit.h) — the
/// same store gpedit.msc edits — then runs <c>gpupdate /target:computer /force</c> so Windows' Group Policy service
/// writes the value into <c>HKLM\SOFTWARE\Policies</c>. Only ever used for <c>SOFTWARE\Policies</c> DWORDs.
/// <para>
/// Windows Home ships without the local GPO COM server: <see cref="IsAvailable"/> is then false and callers keep the
/// existing "skip, OS-locked" behaviour.
/// </para>
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsMachinePolicyService : IMachinePolicyService
{
    // GPEdit.h constants.
    private static readonly Guid ClsidGroupPolicyObject = new("EA502722-A23D-11D1-A7D3-0000F87571E3");
    private static readonly Guid RegistryExtensionGuid = new("35378EAC-683F-11D2-A89A-00C04FBBCFA2");
    private static readonly Guid ClsidGpeSnapIn = new("8FC0B734-A0E1-11D1-A7D3-0000F87571E3");
    private const uint GpoOpenLoadRegistry = 0x00000001;
    private const uint GpoSectionMachine = 2;

    private static readonly TimeSpan ComTimeout = TimeSpan.FromSeconds(60);

    private readonly ICommandRunner _runner;
    private readonly Lazy<bool> _available;

    public WindowsMachinePolicyService(ICommandRunner runner)
    {
        _runner = runner;
        _available = new Lazy<bool>(ProbeAvailability);
    }

    public bool IsAvailable => _available.Value;

    public void SetDword(string policySubKey, string valueName, uint value) =>
        Edit(policySubKey, valueName, key => key.SetValue(valueName, unchecked((int)value), RegistryValueKind.DWord));

    public void DeleteValue(string policySubKey, string valueName) =>
        Edit(policySubKey, valueName, key => key.DeleteValue(valueName, throwOnMissingValue: false));

    public bool Refresh(TimeSpan timeout)
    {
        var waitSeconds = Math.Max(10, (int)timeout.TotalSeconds);
        var result = _runner.Run(
            ProcessRunner.System32("gpupdate.exe"),
            new[] { "/target:computer", "/force", $"/wait:{waitSeconds}" },
            timeout + TimeSpan.FromSeconds(15));
        return result.Success;
    }

    private static bool ProbeAvailability()
    {
        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey($@"CLSID\{{{ClsidGroupPolicyObject}}}\InprocServer32");
            if (key?.GetValue(null) is not string dll || string.IsNullOrWhiteSpace(dll))
            {
                return false;
            }

            return File.Exists(Environment.ExpandEnvironmentVariables(dll));
        }
        catch
        {
            return false;
        }
    }

    private static void Validate(string policySubKey, string valueName)
    {
        if (!MachinePolicyPaths.IsPolicyDword(RegHive.LocalMachine, policySubKey, null))
        {
            throw new ArgumentException($"Chỉ chấp nhận khóa HKLM\\SOFTWARE\\Policies: {policySubKey}", nameof(policySubKey));
        }

        if (string.IsNullOrWhiteSpace(valueName) || valueName.StartsWith("**", StringComparison.Ordinal) || valueName.Contains('\0'))
        {
            throw new ArgumentException("Tên giá trị chính sách không hợp lệ.", nameof(valueName));
        }
    }

    private void Edit(string policySubKey, string valueName, Action<RegistryKey> change)
    {
        Validate(policySubKey, valueName);
        if (!IsAvailable)
        {
            throw new InvalidOperationException("Local Group Policy không có trên phiên bản Windows này.");
        }

        Exception? failure = null;
        var worker = new Thread(() =>
        {
            IGroupPolicyObject? gpo = null;
            try
            {
                var type = Type.GetTypeFromCLSID(ClsidGroupPolicyObject, throwOnError: true)!;
                gpo = (IGroupPolicyObject)Activator.CreateInstance(type)!;
                gpo.OpenLocalMachineGPO(GpoOpenLoadRegistry);
                gpo.GetRegistryKey(GpoSectionMachine, out var hKey);

                using (var handle = new SafeRegistryHandle(hKey, ownsHandle: true))
                using (var root = RegistryKey.FromHandle(handle))
                using (var key = root.CreateSubKey(policySubKey, writable: true))
                {
                    change(key);
                }

                var extension = RegistryExtensionGuid;
                var snapIn = ClsidGpeSnapIn;
                gpo.Save(true, true, ref extension, ref snapIn);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                if (gpo is not null)
                {
                    try
                    {
                        Marshal.FinalReleaseComObject(gpo);
                    }
                    catch
                    {
                        // Release failures never mask the real outcome.
                    }
                }
            }
        })
        {
            IsBackground = true,
            Name = "LocalGpoEditor",
        };

        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        if (!worker.Join(ComTimeout))
        {
            throw new TimeoutException("Ghi Local Group Policy quá thời gian.");
        }

        if (failure is not null)
        {
            throw new InvalidOperationException($"Ghi Local Group Policy thất bại: {failure.Message}", failure);
        }
    }

    /// <summary>IGroupPolicyObject, vtable order as declared in GPEdit.h (only the leading methods are called).</summary>
    [ComImport]
    [Guid("EA502723-A23D-11D1-A7D3-0000F87571E3")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGroupPolicyObject
    {
        void New([MarshalAs(UnmanagedType.LPWStr)] string domainName, [MarshalAs(UnmanagedType.LPWStr)] string displayName, uint flags);

        void OpenDSGPO([MarshalAs(UnmanagedType.LPWStr)] string path, uint flags);

        void OpenLocalMachineGPO(uint flags);

        void OpenRemoteMachineGPO([MarshalAs(UnmanagedType.LPWStr)] string computerName, uint flags);

        void Save(
            [MarshalAs(UnmanagedType.Bool)] bool machine,
            [MarshalAs(UnmanagedType.Bool)] bool add,
            ref Guid extension,
            ref Guid snapIn);

        void Delete();

        void GetName(IntPtr name, int maxLength);

        void GetDisplayName(IntPtr name, int maxLength);

        void SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name);

        void GetPath(IntPtr path, int maxLength);

        void GetDSPath(uint section, IntPtr path, int maxPath);

        void GetFileSysPath(uint section, IntPtr path, int maxPath);

        void GetRegistryKey(uint section, out IntPtr key);
    }
}
