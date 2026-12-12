using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Safety;

/// <summary>Thrown when anything tries to modify the system while in Dry-Run mode.</summary>
public sealed class DryRunViolationException : InvalidOperationException
{
    public DryRunViolationException(string operation)
        : base($"Dry-Run: thao tác ghi bị chặn ({operation}).")
    {
    }
}

// Defense in depth for Dry-Run: even if a tweak forgot to honor dryRun, these wrappers make any
// write impossible. Reads pass straight through so the preview shows the real current values.

internal sealed class ReadOnlyRegistryAccess : IRegistryAccess
{
    private readonly IRegistryAccess _inner;

    public ReadOnlyRegistryAccess(IRegistryAccess inner) => _inner = inner;

    public bool KeyExists(RegHive hive, string keyPath) => _inner.KeyExists(hive, keyPath);

    public RegValue? GetValue(RegHive hive, string keyPath, string valueName) => _inner.GetValue(hive, keyPath, valueName);

    public IReadOnlyList<string> GetSubKeyNames(RegHive hive, string keyPath) => _inner.GetSubKeyNames(hive, keyPath);

    public IReadOnlyList<string> GetValueNames(RegHive hive, string keyPath) => _inner.GetValueNames(hive, keyPath);

    public void SetValue(RegHive hive, string keyPath, string valueName, RegValue value) =>
        throw new DryRunViolationException($"SetValue {keyPath}\\{valueName}");

    public void DeleteValue(RegHive hive, string keyPath, string valueName) =>
        throw new DryRunViolationException($"DeleteValue {keyPath}\\{valueName}");

    public void DeleteKeyIfEmpty(RegHive hive, string keyPath) =>
        throw new DryRunViolationException($"DeleteKey {keyPath}");
}

internal sealed class ReadOnlyPowerService : IPowerService
{
    private readonly IPowerService _inner;

    public ReadOnlyPowerService(IPowerService inner) => _inner = inner;

    public Guid? GetActiveScheme() => _inner.GetActiveScheme();

    public IReadOnlyList<PowerSchemeInfo> ListSchemes() => _inner.ListSchemes();

    public uint? ReadAcValueIndex(Guid scheme, Guid subgroup, Guid setting) => _inner.ReadAcValueIndex(scheme, subgroup, setting);

    public Guid? GetActiveOverlayScheme() => _inner.GetActiveOverlayScheme();

    public bool IsModernStandbySupported() => _inner.IsModernStandbySupported();

    public bool SetActiveScheme(Guid scheme) => throw new DryRunViolationException("SetActiveScheme");

    public bool SetActiveOverlayScheme(Guid overlayScheme) => throw new DryRunViolationException("SetActiveOverlayScheme");

    public Guid? DuplicateScheme(Guid source) => throw new DryRunViolationException("DuplicateScheme");

    public Guid? DuplicateScheme(Guid source, Guid destination) => throw new DryRunViolationException("DuplicateScheme");

    public bool RenameScheme(Guid scheme, string name) => throw new DryRunViolationException("RenameScheme");

    public bool DeleteScheme(Guid scheme) => throw new DryRunViolationException("DeleteScheme");

    public bool WriteAcValueIndex(Guid scheme, Guid subgroup, Guid setting, uint value) =>
        throw new DryRunViolationException("WriteAcValueIndex");
}

internal sealed class ReadOnlyNetworkService : INetworkService
{
    private readonly INetworkService _inner;

    public ReadOnlyNetworkService(INetworkService inner) => _inner = inner;

    public string? GetTcpAutoTuningLevel() => _inner.GetTcpAutoTuningLevel();

    public bool? GetRssEnabled() => _inner.GetRssEnabled();

    public int? ResolveInterfaceIndex(string adapterId) => _inner.ResolveInterfaceIndex(adapterId);

    public bool SetTcpAutoTuningLevel(string level) => throw new DryRunViolationException("SetTcpAutoTuningLevel");

    public bool SetRssEnabled(bool enabled) => throw new DryRunViolationException("SetRssEnabled");

    public bool SetDnsStatic(int interfaceIndex, IReadOnlyList<string> servers) => throw new DryRunViolationException("SetDnsStatic");

    public bool SetDnsDhcp(int interfaceIndex) => throw new DryRunViolationException("SetDnsDhcp");

    public bool FlushDnsCache() => throw new DryRunViolationException("FlushDnsCache");

    public bool FlushArpCache(int interfaceIndex) => throw new DryRunViolationException("FlushArpCache");
}

internal sealed class ReadOnlyNativeSystem : INativeSystem
{
    private readonly INativeSystem _inner;

    public ReadOnlyNativeSystem(INativeSystem inner) => _inner = inner;

    public MemoryStatus GetMemoryStatus() => _inner.GetMemoryStatus();

    public TimerResolutionInfo? QueryTimerResolution() => _inner.QueryTimerResolution();

    public PowerSource GetCurrentPowerSource() => _inner.GetCurrentPowerSource();

    public SystemLoadInfo? GetSystemLoad() => _inner.GetSystemLoad();

    public CpuClockReading? SampleCpuClock() => _inner.SampleCpuClock();

    public GpuTelemetry? QueryNvidiaGpu() => _inner.QueryNvidiaGpu();

    public bool PurgeStandbyList(out string error) => throw new DryRunViolationException("PurgeStandbyList");

    public bool SetTimerResolution(uint desired100ns, bool enable, out uint current100ns) =>
        throw new DryRunViolationException("SetTimerResolution");

    public bool ApplyVisualEffects(bool disableAnimations, bool keepFontSmoothing = true) =>
        throw new DryRunViolationException("ApplyVisualEffects");

    public bool BroadcastSettingChange(string area = "ImmersiveColorSet") =>
        throw new DryRunViolationException("BroadcastSettingChange");
}

public sealed class NullNvApiService : INvApiService
{
    public static readonly NullNvApiService Instance = new();

    private NullNvApiService()
    {
    }

    public bool IsAvailable => false;

    public uint? GetBaseProfileDword(uint settingId) => null;

    public bool SetBaseProfileDword(uint settingId, uint value) => false;

    public bool RestoreBaseProfileDefault(uint settingId) => false;
}

internal sealed class ReadOnlyNvApiService : INvApiService
{
    private readonly INvApiService _inner;

    public ReadOnlyNvApiService(INvApiService inner) => _inner = inner;

    public bool IsAvailable => _inner.IsAvailable;

    public uint? GetBaseProfileDword(uint settingId) => _inner.GetBaseProfileDword(settingId);

    public bool SetBaseProfileDword(uint settingId, uint value) =>
        throw new DryRunViolationException($"NvApi.SetBaseProfileDword(0x{settingId:X8})");

    public bool RestoreBaseProfileDefault(uint settingId) =>
        throw new DryRunViolationException($"NvApi.RestoreBaseProfileDefault(0x{settingId:X8})");

    public NvidiaGameProfileDword? ReadGameProfileDword(string executablePath, uint settingId) =>
        _inner.ReadGameProfileDword(executablePath, settingId);

    public bool WriteGameProfileDword(string executablePath, uint settingId, NvidiaGameProfileDword expected, uint? value) =>
        throw new DryRunViolationException($"NvApi.WriteGameProfileDword(0x{settingId:X8})");
}

public sealed class NullMachinePolicyService : IMachinePolicyService
{
    public static readonly NullMachinePolicyService Instance = new();

    private NullMachinePolicyService()
    {
    }

    public bool IsAvailable => false;

    public void SetDword(string policySubKey, string valueName, uint value) =>
        throw new InvalidOperationException("Local Group Policy is not available.");

    public void DeleteValue(string policySubKey, string valueName) =>
        throw new InvalidOperationException("Local Group Policy is not available.");

    public bool Refresh(TimeSpan timeout) => false;
}

internal sealed class ReadOnlyMachinePolicyService : IMachinePolicyService
{
    private readonly IMachinePolicyService _inner;

    public ReadOnlyMachinePolicyService(IMachinePolicyService inner) => _inner = inner;

    public bool IsAvailable => _inner.IsAvailable;

    public void SetDword(string policySubKey, string valueName, uint value) =>
        throw new DryRunViolationException($"MachinePolicy.SetDword({policySubKey}\\{valueName})");

    public void DeleteValue(string policySubKey, string valueName) =>
        throw new DryRunViolationException($"MachinePolicy.DeleteValue({policySubKey}\\{valueName})");

    public bool Refresh(TimeSpan timeout) => throw new DryRunViolationException("MachinePolicy.Refresh");
}
