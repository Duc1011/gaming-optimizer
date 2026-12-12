using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameOptimizer.Core.Contracts;

namespace GameOptimizer.Core.Platform;

/// <summary>
/// Dynamic P/Invoke wrapper for NVIDIA NVAPI Driver Settings (DRS) using nvapi64.dll.
/// Gracefully reports <see cref="IsAvailable"/> = false when no NVIDIA driver is installed.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class NvApiDrsService : INvApiService, IDisposable
{
    // Verified nvapi_QueryInterface IDs (NVIDIA NVAPI SDK nvapi.h).
    private const uint IdInitialize = 0x0150E828;
    private const uint IdUnload = 0xD22BDD7E;
    private const uint IdDrsCreateSession = 0x0694D52E;
    private const uint IdDrsDestroySession = 0xDAD9CFF8;
    private const uint IdDrsLoadSettings = 0x375DBD6B;
    private const uint IdDrsSaveSettings = 0xFCBC7E14;
    private const uint IdDrsGetBaseProfile = 0xDA8466A0;
    private const uint IdDrsGetSetting = 0x73BF8338;
    private const uint IdDrsSetSetting = 0x577DD202;
    private const uint IdDrsRestoreProfileDefaultSetting = 0x53F0381E;

    // Verified _NVDRS_SETTING_V1 memory layout (nvapi.h, #pragma pack(push, 4)):
    //   [0]    uint version (sizeof=12320 | (1 << 16) = 0x00013020)
    //   [4]    wchar_t settingName[2048] (4096 bytes)
    //   [4100] uint settingId
    //   [4104] uint settingType (0 = NVDRS_DWORD_TYPE)
    //   [4108] uint settingLocation
    //   [4112] uint isCurrentPredefined
    //   [4116] uint isPredefinedValid
    //   [4120] Predefined value union (4100 bytes; u32PredefinedValue at +4120)
    //   [8220] Current value union    (4100 bytes; u32CurrentValue at +8220)
    private const int NvDrsSettingV1Size = 12320;
    private const uint NvDrsSettingVer1 = NvDrsSettingV1Size | (1u << 16);
    private const int OffsetSettingId = 4100;
    private const int OffsetSettingType = 4104;
    private const int OffsetCurrentValue = 8220;
    private const uint SettingTypeDword = 0;

    private readonly object _gate = new();
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(10);

    private IntPtr _libraryHandle;
    private bool _initialized;
    private bool _disposed;
    private DateTime _lastLoadAttemptUtc;

    private NvApiNoArgDelegate? _initialize;
    private NvApiNoArgDelegate? _unload;
    private NvApiCreateSessionDelegate? _createSession;
    private NvApiSessionDelegate? _destroySession;
    private NvApiSessionDelegate? _loadSettings;
    private NvApiSessionDelegate? _saveSettings;
    private NvApiGetBaseProfileDelegate? _getBaseProfile;
    private NvApiGetSettingDelegate? _getSetting;
    private NvApiSetSettingDelegate? _setSetting;
    private NvApiRestoreDefaultDelegate? _restoreDefault;

    public NvApiDrsService()
    {
        _lastLoadAttemptUtc = DateTime.UtcNow;
        TryLoad();
    }

    /// <summary>
    /// Lazily retries NVAPI initialization (at most every 10 s). Right after boot on Optimus laptops the NVIDIA
    /// driver can still be starting when the app opens; without a retry NVAPI-based tweaks stayed "not optimal"
    /// for the whole session after a reboot.
    /// </summary>
    public bool IsAvailable
    {
        get
        {
            lock (_gate)
            {
                return EnsureInitialized();
            }
        }
    }

    // Called inside every operation's lock so Dispose cannot unload the library between the check and a native call.
    private bool EnsureInitialized()
    {
        if (_disposed || _initialized || DateTime.UtcNow - _lastLoadAttemptUtc < RetryInterval)
        {
            return _initialized;
        }

        _lastLoadAttemptUtc = DateTime.UtcNow;
        TryLoad();
        return _initialized;
    }

    public uint? GetBaseProfileDword(uint settingId)
    {
        lock (_gate)
        {
            if (!EnsureInitialized())
            {
                return null;
            }

            return WithBaseProfile(
                save: false,
                (session, profile) =>
                {
                    var buffer = AllocSettingBuffer(settingId, 0);
                    try
                    {
                        if (_getSetting!(session, profile, settingId, buffer) != 0)
                        {
                            return (uint?)null;
                        }

                        var type = (uint)Marshal.ReadInt32(buffer, OffsetSettingType);
                        if (type != SettingTypeDword)
                        {
                            return null;
                        }

                        return unchecked((uint)Marshal.ReadInt32(buffer, OffsetCurrentValue));
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buffer);
                    }
                });
        }
    }

    public bool SetBaseProfileDword(uint settingId, uint value)
    {
        lock (_gate)
        {
            if (!EnsureInitialized())
            {
                return false;
            }

            return WithBaseProfile(
                save: true,
                (session, profile) =>
                {
                    var buffer = AllocSettingBuffer(settingId, value);
                    try
                    {
                        return _setSetting!(session, profile, buffer) == 0;
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buffer);
                    }
                });
        }
    }

    public bool RestoreBaseProfileDefault(uint settingId)
    {
        lock (_gate)
        {
            if (!EnsureInitialized() || _restoreDefault is null)
            {
                return false;
            }

            return WithBaseProfile(
                save: true,
                (session, profile) => _restoreDefault(session, profile, settingId) == 0);
        }
    }

    private T WithBaseProfile<T>(bool save, Func<IntPtr, IntPtr, T> action) => WithSession(save, session =>
    {
        if (_getBaseProfile is null || _getBaseProfile(session, out var profile) != 0 || profile == IntPtr.Zero)
        {
            return default!;
        }

        return action(session, profile);
    });

    private T WithSession<T>(bool save, Func<IntPtr, T> action)
    {
        if (_createSession is null || _destroySession is null || _loadSettings is null)
        {
            return default!;
        }

        if (_createSession(out var session) != 0 || session == IntPtr.Zero)
        {
            return default!;
        }

        try
        {
            if (_loadSettings(session) != 0)
            {
                return default!;
            }

            var result = action(session);
            if (save && result is bool ok && ok)
            {
                if (_saveSettings is null || _saveSettings(session) != 0)
                {
                    return (T)(object)false;
                }
            }

            return result;
        }
        finally
        {
            _destroySession(session);
        }
    }

    private static IntPtr AllocSettingBuffer(uint settingId, uint value)
    {
        var buffer = Marshal.AllocHGlobal(NvDrsSettingV1Size);
        ZeroMemory(buffer, NvDrsSettingV1Size);
        Marshal.WriteInt32(buffer, 0, unchecked((int)NvDrsSettingVer1));
        Marshal.WriteInt32(buffer, OffsetSettingId, unchecked((int)settingId));
        Marshal.WriteInt32(buffer, OffsetSettingType, unchecked((int)SettingTypeDword));
        Marshal.WriteInt32(buffer, OffsetCurrentValue, unchecked((int)value));
        return buffer;
    }

    private static readonly byte[] ZeroChunk = new byte[1024];

    private static void ZeroMemory(IntPtr ptr, int length)
    {
        var offset = 0;
        while (offset < length)
        {
            var chunk = Math.Min(ZeroChunk.Length, length - offset);
            Marshal.Copy(ZeroChunk, 0, IntPtr.Add(ptr, offset), chunk);
            offset += chunk;
        }
    }

    private void TryLoad()
    {
        if (!Environment.Is64BitProcess)
        {
            return;
        }

        try
        {
            // The elevated app must load the Windows-installed driver, never a DLL placed beside the app.
            var driverLibrary = Path.Combine(Environment.SystemDirectory, "nvapi64.dll");
            if (!NativeLibrary.TryLoad(driverLibrary, out _libraryHandle))
            {
                return;
            }

            if (!NativeLibrary.TryGetExport(_libraryHandle, "nvapi_QueryInterface", out var queryPtr))
            {
                CleanupLibrary();
                return;
            }

            var query = Marshal.GetDelegateForFunctionPointer<NvApiQueryInterfaceDelegate>(queryPtr);
            _initialize = Resolve<NvApiNoArgDelegate>(query, IdInitialize);
            _unload = Resolve<NvApiNoArgDelegate>(query, IdUnload);
            _createSession = Resolve<NvApiCreateSessionDelegate>(query, IdDrsCreateSession);
            _destroySession = Resolve<NvApiSessionDelegate>(query, IdDrsDestroySession);
            _loadSettings = Resolve<NvApiSessionDelegate>(query, IdDrsLoadSettings);
            _saveSettings = Resolve<NvApiSessionDelegate>(query, IdDrsSaveSettings);
            _getBaseProfile = Resolve<NvApiGetBaseProfileDelegate>(query, IdDrsGetBaseProfile);
            _getSetting = Resolve<NvApiGetSettingDelegate>(query, IdDrsGetSetting);
            _setSetting = Resolve<NvApiSetSettingDelegate>(query, IdDrsSetSetting);
            _restoreDefault = Resolve<NvApiRestoreDefaultDelegate>(query, IdDrsRestoreProfileDefaultSetting);
            ResolveGameProfileFunctions(query);

            if (_initialize is null || _createSession is null || _destroySession is null
                || _loadSettings is null || _saveSettings is null || _getBaseProfile is null
                || _getSetting is null || _setSetting is null)
            {
                CleanupLibrary();
                return;
            }

            if (_initialize() != 0)
            {
                CleanupLibrary();
                return;
            }

            _initialized = true;
        }
        catch
        {
            CleanupLibrary();
        }
    }

    private static T? Resolve<T>(NvApiQueryInterfaceDelegate query, uint id) where T : Delegate
    {
        var fnPtr = query(id);
        return fnPtr == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(fnPtr);
    }

    private void CleanupLibrary()
    {
        if (_initialized)
        {
            try
            {
                _unload?.Invoke();
            }
            catch
            {
                // best effort
            }

            _initialized = false;
        }

        if (_libraryHandle != IntPtr.Zero)
        {
            NativeLibrary.Free(_libraryHandle);
            _libraryHandle = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            CleanupLibrary();
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr NvApiQueryInterfaceDelegate(uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiNoArgDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiCreateSessionDelegate(out IntPtr hSession);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiSessionDelegate(IntPtr hSession);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiGetBaseProfileDelegate(IntPtr hSession, out IntPtr hProfile);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiGetSettingDelegate(IntPtr hSession, IntPtr hProfile, uint settingId, IntPtr pSetting);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiSetSettingDelegate(IntPtr hSession, IntPtr hProfile, IntPtr pSetting);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvApiRestoreDefaultDelegate(IntPtr hSession, IntPtr hProfile, uint settingId);
}
