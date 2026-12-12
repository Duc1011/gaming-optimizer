using System.Runtime.InteropServices;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Platform;

public sealed partial class NvApiDrsService
{
    // NVIDIA NVAPI SDK: nvapi_interface.h / nvapi.h / nvapi_lite_common.h.
    private const uint IdFindApplication = 0xEEE566B2;
    private const uint IdGetProfileInfo = 0x61CD6FD6;
    private const uint IdEnumApplications = 0x7FA2173A;
    private const uint IdGetCurrentGlobalProfile = 0x617BFF9F;
    private const uint IdDeleteProfileSetting = 0xE4A26362;
    private const int ExecutableNotFound = -166;
    private const int SettingNotFound = -160;

    private const int UnicodeStringBytes = 2048 * sizeof(char);
    private const int ApplicationV4Size = 3 * sizeof(uint) + 5 * UnicodeStringBytes;
    private const int ProfileV1Size = 5 * sizeof(uint) + UnicodeStringBytes;
    private const int ProfileAppCountOffset = 3 * sizeof(uint) + UnicodeStringBytes;
    private const int SettingLocationOffset = 4108;
    private const int IsCurrentPredefinedOffset = 4112;
    private const int CurrentProfileLocation = 0;

    private NvApiFindApplicationDelegate? _findApplication;
    private NvApiProfileInfoDelegate? _getProfileInfo;
    private NvApiEnumApplicationsDelegate? _enumApplications;
    private NvApiGetBaseProfileDelegate? _getCurrentGlobalProfile;
    private NvApiRestoreDefaultDelegate? _deleteProfileSetting;

    private void ResolveGameProfileFunctions(NvApiQueryInterfaceDelegate query)
    {
        _findApplication = Resolve<NvApiFindApplicationDelegate>(query, IdFindApplication);
        _getProfileInfo = Resolve<NvApiProfileInfoDelegate>(query, IdGetProfileInfo);
        _enumApplications = Resolve<NvApiEnumApplicationsDelegate>(query, IdEnumApplications);
        _getCurrentGlobalProfile = Resolve<NvApiGetBaseProfileDelegate>(query, IdGetCurrentGlobalProfile);
        _deleteProfileSetting = Resolve<NvApiRestoreDefaultDelegate>(query, IdDeleteProfileSetting);
    }

    public NvidiaGameProfileDword? ReadGameProfileDword(string executablePath, uint settingId)
    {
        lock (_gate)
        {
            return EnsureInitialized()
                ? WithSession(save: false, session => ReadGameSetting(session, executablePath, settingId, out _))
                : null;
        }
    }

    public bool WriteGameProfileDword(string executablePath, uint settingId, NvidiaGameProfileDword expected, uint? value)
    {
        lock (_gate)
        {
            if (!EnsureInitialized())
            {
                return false;
            }

            return WithSession(save: true, session =>
            {
                if (ReadGameSetting(session, executablePath, settingId, out var profile) != expected)
                {
                    return false;
                }

                if (value is null)
                {
                    return _deleteProfileSetting?.Invoke(session, profile, settingId) is 0 or SettingNotFound;
                }

                var setting = AllocSettingBuffer(settingId, value.Value);
                try
                {
                    return _setSetting!(session, profile, setting) == 0;
                }
                finally
                {
                    Marshal.FreeHGlobal(setting);
                }
            });
        }
    }

    private NvidiaGameProfileDword? ReadGameSetting(IntPtr session, string path, uint settingId, out IntPtr profile)
    {
        profile = IntPtr.Zero;
        if (_findApplication is null || _getProfileInfo is null || _enumApplications is null
            || _getBaseProfile is null || _getCurrentGlobalProfile is null || _deleteProfileSetting is null
            || !Path.IsPathFullyQualified(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || path.Length >= UnicodeStringBytes / sizeof(char) || path.Contains('\0'))
        {
            return null;
        }

        var application = AllocVersionedBuffer(ApplicationV4Size, 4);
        var info = AllocVersionedBuffer(ProfileV1Size, 1);
        var setting = AllocSettingBuffer(settingId, 0);
        try
        {
            var result = _findApplication(session, path.Replace('\\', '/'), out profile, application);
            if (result == ExecutableNotFound)
            {
                return null;
            }

            RequireSuccess(result, "FindApplicationByName");
            RequireSuccess(_getBaseProfile(session, out var baseProfile), "GetBaseProfile");
            RequireSuccess(_getCurrentGlobalProfile(session, out var globalProfile), "GetCurrentGlobalProfile");
            if (profile == IntPtr.Zero || profile == baseProfile || profile == globalProfile)
            {
                return null;
            }

            RequireSuccess(_getProfileInfo(session, profile, info), "GetProfileInfo");
            var name = ReadFixedString(info, sizeof(uint));
            var entries = Marshal.ReadInt32(info, ProfileAppCountOffset);
            if (entries is < 1 or > 32 || name.Length == 0)
            {
                return null;
            }

            var applications = new string[entries];
            for (uint index = 0; index < entries; index++)
            {
                ZeroMemory(application, ApplicationV4Size);
                Marshal.WriteInt32(application, ApplicationV4Size | (4 << 16));
                uint count = 1;
                RequireSuccess(_enumApplications(session, profile, index, ref count, application), "EnumApplications");
                if (count != 1)
                {
                    return null;
                }

                applications[index] = ReadFixedString(application, 2 * sizeof(uint));
            }

            Array.Sort(applications, StringComparer.OrdinalIgnoreCase);
            var scope = string.Join("\n", applications);
            var status = _getSetting!(session, profile, settingId, setting);
            if (status == SettingNotFound)
            {
                return new NvidiaGameProfileDword(name, scope, null, null);
            }

            RequireSuccess(status, "GetSetting");
            if (Marshal.ReadInt32(setting, OffsetSettingType) != SettingTypeDword)
            {
                return null;
            }

            var value = unchecked((uint)Marshal.ReadInt32(setting, OffsetCurrentValue));
            var localOverride = Marshal.ReadInt32(setting, SettingLocationOffset) == CurrentProfileLocation
                && Marshal.ReadInt32(setting, IsCurrentPredefinedOffset) == 0;
            return new NvidiaGameProfileDword(name, scope, value, localOverride ? value : null);
        }
        finally
        {
            Marshal.FreeHGlobal(setting);
            Marshal.FreeHGlobal(info);
            Marshal.FreeHGlobal(application);
        }
    }

    private static IntPtr AllocVersionedBuffer(int size, int version)
    {
        var buffer = Marshal.AllocHGlobal(size);
        ZeroMemory(buffer, size);
        Marshal.WriteInt32(buffer, size | (version << 16));
        return buffer;
    }

    private static string ReadFixedString(IntPtr buffer, int offset) =>
        (Marshal.PtrToStringUni(IntPtr.Add(buffer, offset), UnicodeStringBytes / sizeof(char)) ?? string.Empty).Split('\0')[0];

    private static void RequireSuccess(int status, string operation)
    {
        if (status != 0)
        {
            throw new InvalidOperationException($"NVIDIA NVAPI {operation}: {status}.");
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private delegate int NvApiFindApplicationDelegate(IntPtr session, string applicationPath, out IntPtr profile, IntPtr application);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiProfileInfoDelegate(IntPtr session, IntPtr profile, IntPtr info);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiEnumApplicationsDelegate(IntPtr session, IntPtr profile, uint index, ref uint count, IntPtr application);
}
