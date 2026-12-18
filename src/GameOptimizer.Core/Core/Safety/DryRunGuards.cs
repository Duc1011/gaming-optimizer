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

    public CpuThermalSample? SampleCpuThermal() => _inner.SampleCpuThermal();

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

public sealed class NullServiceController : IWindowsServiceController
{
    public static readonly NullServiceController Instance = new();

    private NullServiceController()
    {
    }

    public bool Exists(string serviceName) => false;

    public WindowsServiceStartType? GetStartType(string serviceName) => null;

    public bool SetStartType(string serviceName, WindowsServiceStartType startType) => false;

    public bool IsRunning(string serviceName) => false;

    public bool Stop(string serviceName, TimeSpan? timeout = null) => false;

    public bool Start(string serviceName, TimeSpan? timeout = null) => false;
}

internal sealed class ReadOnlyServiceController : IWindowsServiceController
{
    private readonly IWindowsServiceController _inner;

    public ReadOnlyServiceController(IWindowsServiceController inner) => _inner = inner;

    public bool Exists(string serviceName) => _inner.Exists(serviceName);

    public WindowsServiceStartType? GetStartType(string serviceName) => _inner.GetStartType(serviceName);

    public bool IsRunning(string serviceName) => _inner.IsRunning(serviceName);

    public bool SetStartType(string serviceName, WindowsServiceStartType startType) =>
        throw new DryRunViolationException($"WindowsService.SetStartType({serviceName}, {startType})");

    public bool Stop(string serviceName, TimeSpan? timeout = null) =>
        throw new DryRunViolationException($"WindowsService.Stop({serviceName})");

    public bool Start(string serviceName, TimeSpan? timeout = null) =>
        throw new DryRunViolationException($"WindowsService.Start({serviceName})");
}

public sealed class NullScheduledTaskService : IScheduledTaskService
{
    public static readonly NullScheduledTaskService Instance = new();

    private NullScheduledTaskService()
    {
    }

    public bool? IsEnabled(string taskPath) => null;

    public bool SetEnabled(string taskPath, bool enabled) => false;
}

internal sealed class ReadOnlyScheduledTaskService : IScheduledTaskService
{
    private readonly IScheduledTaskService _inner;

    public ReadOnlyScheduledTaskService(IScheduledTaskService inner) => _inner = inner;

    public bool? IsEnabled(string taskPath) => _inner.IsEnabled(taskPath);

    public bool SetEnabled(string taskPath, bool enabled) =>
        throw new DryRunViolationException($"ScheduledTask.SetEnabled({taskPath}, {enabled})");
}

public sealed class NullLsaPrivilegeService : ILsaPrivilegeService
{
    public static readonly NullLsaPrivilegeService Instance = new();

    private NullLsaPrivilegeService()
    {
    }

    public bool HasPrivilege(string privilegeName) => false;

    public bool GrantPrivilege(string privilegeName) => false;

    public bool RevokePrivilege(string privilegeName) => false;
}

internal sealed class ReadOnlyLsaPrivilegeService : ILsaPrivilegeService
{
    private readonly ILsaPrivilegeService _inner;

    public ReadOnlyLsaPrivilegeService(ILsaPrivilegeService inner) => _inner = inner;

    public bool HasPrivilege(string privilegeName) => _inner.HasPrivilege(privilegeName);

    public bool GrantPrivilege(string privilegeName) =>
        throw new DryRunViolationException($"LsaPrivilege.Grant({privilegeName})");

    public bool RevokePrivilege(string privilegeName) =>
        throw new DryRunViolationException($"LsaPrivilege.Revoke({privilegeName})");
}

public sealed class NullSystemCommandService : ISystemCommandService
{
    public static readonly NullSystemCommandService Instance = new();

    private NullSystemCommandService()
    {
    }

    public string? ReadBcdValue(string key) => null;

    public bool SetBcdValue(string key, string value) => false;

    public bool DeleteBcdValue(string key) => false;

    public IReadOnlyList<string>? GetDefenderExclusions() => null;

    public bool AddDefenderExclusion(string folderPath) => false;

    public bool RemoveDefenderExclusion(string folderPath) => false;

    public bool? GetProcessCfgDisabled(string executableName) => null;

    public bool SetProcessCfgDisabled(string executableName, bool disabled) => false;

    public bool? GetMemoryCompressionEnabled() => null;

    public bool SetMemoryCompressionEnabled(bool enabled) => false;

    public bool? IsSystemDriveBitLockerProtected() => null;

    public bool SuspendSystemDriveBitLocker(int rebootCount = 1) => false;
}

internal sealed class ReadOnlySystemCommandService : ISystemCommandService
{
    private readonly ISystemCommandService _inner;

    public ReadOnlySystemCommandService(ISystemCommandService inner) => _inner = inner;

    public string? ReadBcdValue(string key) => _inner.ReadBcdValue(key);

    public IReadOnlyList<string>? GetDefenderExclusions() => _inner.GetDefenderExclusions();

    public bool? GetProcessCfgDisabled(string executableName) => _inner.GetProcessCfgDisabled(executableName);

    public bool? GetMemoryCompressionEnabled() => _inner.GetMemoryCompressionEnabled();

    public bool? IsSystemDriveBitLockerProtected() => _inner.IsSystemDriveBitLockerProtected();

    public bool SetBcdValue(string key, string value) =>
        throw new DryRunViolationException($"SystemCommand.SetBcdValue({key}={value})");

    public bool DeleteBcdValue(string key) =>
        throw new DryRunViolationException($"SystemCommand.DeleteBcdValue({key})");

    public bool AddDefenderExclusion(string folderPath) =>
        throw new DryRunViolationException($"SystemCommand.AddDefenderExclusion({folderPath})");

    public bool RemoveDefenderExclusion(string folderPath) =>
        throw new DryRunViolationException($"SystemCommand.RemoveDefenderExclusion({folderPath})");

    public bool SetProcessCfgDisabled(string executableName, bool disabled) =>
        throw new DryRunViolationException($"SystemCommand.SetProcessCfgDisabled({executableName}, {disabled})");

    public bool SetMemoryCompressionEnabled(bool enabled) =>
        throw new DryRunViolationException($"SystemCommand.SetMemoryCompressionEnabled({enabled})");

    public bool SuspendSystemDriveBitLocker(int rebootCount = 1) =>
        throw new DryRunViolationException($"SystemCommand.SuspendSystemDriveBitLocker({rebootCount})");
}
