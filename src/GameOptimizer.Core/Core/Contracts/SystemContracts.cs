using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Contracts;

/// <summary>64-bit registry access (implementations must use RegistryView.Registry64, AI.md §6.1).</summary>
public interface IRegistryAccess
{
    bool KeyExists(RegHive hive, string keyPath);

    RegValue? GetValue(RegHive hive, string keyPath, string valueName);

    /// <summary>Writes a value, creating the key when needed.</summary>
    void SetValue(RegHive hive, string keyPath, string valueName, RegValue value);

    void DeleteValue(RegHive hive, string keyPath, string valueName);

    /// <summary>Deletes the key only if it has no values and no sub-keys.</summary>
    void DeleteKeyIfEmpty(RegHive hive, string keyPath);

    IReadOnlyList<string> GetSubKeyNames(RegHive hive, string keyPath);

    /// <summary>Value names of a key (empty when the key does not exist).</summary>
    IReadOnlyList<string> GetValueNames(RegHive hive, string keyPath) => Array.Empty<string>();
}

/// <summary>Power schemes and AC setting indexes (native powrprof.dll API, not powercfg text parsing).</summary>
public interface IPowerService
{
    Guid? GetActiveScheme();

    IReadOnlyList<PowerSchemeInfo> ListSchemes();

    bool SetActiveScheme(Guid scheme);

    /// <summary>Duplicates a (possibly hidden) scheme template and returns the new scheme GUID.</summary>
    Guid? DuplicateScheme(Guid source);

    /// <summary>Duplicates to a reserved GUID. Must fail when that GUID already exists.</summary>
    Guid? DuplicateScheme(Guid source, Guid destination) => null;

    bool RenameScheme(Guid scheme, string name);

    bool DeleteScheme(Guid scheme);

    uint? ReadAcValueIndex(Guid scheme, Guid subgroup, Guid setting);

    bool WriteAcValueIndex(Guid scheme, Guid subgroup, Guid setting, uint value);

    /// <summary>Windows 10/11 Modern Standby power overlay (Effective/Actual overlay GUID).</summary>
    Guid? GetActiveOverlayScheme() => null;

    /// <summary>Sets Windows 10/11 Modern Standby power overlay (e.g. Best Performance).</summary>
    bool SetActiveOverlayScheme(Guid overlayScheme) => false;

    /// <summary>True when the OS exposes Modern Standby power overlays.</summary>
    bool IsModernStandbySupported() => false;
}

public interface INetworkService
{
    /// <summary>"normal", "disabled", "highlyrestricted", "restricted", "experimental" or null when unknown.</summary>
    string? GetTcpAutoTuningLevel();

    bool SetTcpAutoTuningLevel(string level);

    bool? GetRssEnabled();

    bool SetRssEnabled(bool enabled);

    bool SetDnsStatic(int interfaceIndex, IReadOnlyList<string> servers);

    bool SetDnsDhcp(int interfaceIndex);

    bool FlushDnsCache();

    bool FlushArpCache(int interfaceIndex);

    /// <summary>Current IPv4 interface index of an adapter GUID (indexes can change across reboots).</summary>
    int? ResolveInterfaceIndex(string adapterId);
}

public interface INativeSystem
{
    MemoryStatus GetMemoryStatus();

    bool PurgeStandbyList(out string error);

    TimerResolutionInfo? QueryTimerResolution();

    /// <param name="desired100ns">Requested resolution in 100-ns units (5000 = 0.5 ms).</param>
    bool SetTimerResolution(uint desired100ns, bool enable, out uint current100ns);

    /// <summary>Current AC/Battery power state (used by GamingBoostService battery guard).</summary>
    PowerSource GetCurrentPowerSource() => PowerSource.Ac;

    /// <summary>Applies visual effects / window animation settings live via SystemParametersInfo.</summary>
    bool ApplyVisualEffects(bool disableAnimations, bool keepFontSmoothing = true) => false;

    /// <summary>Broadcasts WM_SETTINGCHANGE so themes / transparency refresh immediately.</summary>
    bool BroadcastSettingChange(string area = "ImmersiveColorSet") => false;

    /// <summary>Lightweight snapshot of background resource hogs for FPS health diagnostics.</summary>
    SystemLoadInfo? GetSystemLoad() => null;

    /// <summary>Samples the real CPU clock (blocks ~250 ms: the counter needs two readings). Null when unavailable.</summary>
    CpuClockReading? SampleCpuClock() => null;

    /// <summary>Samples CPU clock, utilization, performance limit, and ACPI thermal sensor (when exposed).</summary>
    CpuThermalSample? SampleCpuThermal() => null;

    /// <summary>NVIDIA telemetry via nvidia-smi. Wakes a sleeping laptop dGPU, so callers decide when to ask.</summary>
    GpuTelemetry? QueryNvidiaGpu() => null;
}

/// <summary>Dynamic NVIDIA NVAPI DRS interface (gracefully unavailable when nvapi64.dll is absent).</summary>
public interface INvApiService
{
    bool IsAvailable { get; }

    uint? GetBaseProfileDword(uint settingId);

    bool SetBaseProfileDword(uint settingId, uint value);

    bool RestoreBaseProfileDefault(uint settingId);

    NvidiaGameProfileDword? ReadGameProfileDword(string executablePath, uint settingId) => null;

    /// <summary>Sets a local override (null removes it) only if the observed setting still matches.</summary>
    bool WriteGameProfileDword(string executablePath, uint settingId, NvidiaGameProfileDword expected, uint? value) => false;
}

/// <summary>
/// Safe Win32 process priority &amp; EcoQoS control for runtime Gaming Boost.
/// Never injects DLLs, never opens system or anti-cheat processes.
/// </summary>
public interface IProcessBoostService
{
    ForegroundProcessInfo? GetForegroundProcess();

    IReadOnlyList<BackgroundCpuSample> SampleBackgroundCpu();

    long? GetProcessIdentity(int processId);

    uint? GetPriorityClass(int processId);

    bool SetPriorityClass(int processId, uint priorityClass, long expectedIdentity);

    bool TryGetEcoQos(int processId, out bool? enabled);

    /// <param name="enabled">true = EcoQoS ON (throttle), false = EcoQoS OFF (exempt game), null = OS default.</param>
    /// <param name="expectedIdentity">The expected process creation time, to reject reused PIDs.</param>
    bool SetEcoQos(int processId, bool? enabled, long expectedIdentity);

    /// <summary>Queries Intel Hybrid P/E-core or AMD Dual-CCD CPU Set IDs for process pinning.</summary>
    CpuSetTopology? GetCpuSetTopology() => null;

    /// <summary>Pins a process to the given CPU Set IDs, or clears pinning when cpuSetIds is null/empty.</summary>
    bool SetProcessDefaultCpuSets(int processId, uint[]? cpuSetIds, long expectedIdentity) => false;

    /// <summary>Reads ProcessIoPriority (0 = VeryLow, 1 = Low, 2 = Normal).</summary>
    int? GetIoPriority(int processId) => null;

    /// <summary>Sets ProcessIoPriority (0 = VeryLow, 2 = Normal) via NtSetInformationProcess.</summary>
    bool SetIoPriority(int processId, int ioPriority, long expectedIdentity) => false;

    /// <summary>Reads ProcessPagePriority (1 = VeryLow .. 5 = Normal).</summary>
    int? GetPagePriority(int processId) => null;

    /// <summary>Sets ProcessPagePriority (1 = VeryLow .. 5 = Normal) via NtSetInformationProcess.</summary>
    bool SetPagePriority(int processId, int pagePriority, long expectedIdentity) => false;
}

/// <summary>
/// Writes <c>HKLM\Software\Policies</c> DWORDs through the <b>local Group Policy object</b> (the store gpedit.msc
/// edits) and asks Windows' own Group Policy service to apply them. Used only as a fallback when Windows refuses a
/// direct registry write to a policy value (seen for <c>Dsh\AllowNewsAndInterests</c>): the Group Policy service is a
/// Microsoft-signed system component, so the documented policy path still works. Atlas OS uses the same approach.
/// </summary>
public interface IMachinePolicyService
{
    /// <summary>False on editions without the local GPO COM server (for example Windows Home) or outside Windows.</summary>
    bool IsAvailable { get; }

    /// <param name="policySubKey">Path below HKLM, must start with <c>SOFTWARE\Policies\</c>.</param>
    void SetDword(string policySubKey, string valueName, uint value);

    /// <summary>Removes the value from the local GPO ("Not configured"); Windows deletes it from the registry on refresh.</summary>
    void DeleteValue(string policySubKey, string valueName);

    /// <summary>Runs a synchronous computer-policy refresh (gpupdate). Returns false on timeout or failure.</summary>
    bool Refresh(TimeSpan timeout);
}

/// <summary>Helpers deciding which registry targets may use the local Group Policy fallback.</summary>
public static class MachinePolicyPaths
{
    public const string PoliciesPrefix = @"SOFTWARE\Policies\";

    public static bool IsPolicyDword(RegHive hive, string keyPath, RegValue? desired) =>
        hive == RegHive.LocalMachine
        && keyPath.StartsWith(PoliciesPrefix, StringComparison.OrdinalIgnoreCase)
        && !keyPath.Contains("..", StringComparison.Ordinal)
        && (desired is null || desired.Kind == RegKind.DWord);

    /// <summary>Marker stored in <see cref="TweakOptions"/> when even the Group Policy route failed.</summary>
    public static string PolicyFailedMarker(string display) => display + "#gpo";

    /// <summary>Marker stored when a value was applied through the local GPO, so Restore removes the GPO entry too.</summary>
    public static string PolicyAppliedMarker(string display) => display + "#viagpo";

    public static string Display(RegHive hive, string keyPath, string valueName) =>
        $"{(hive == RegHive.LocalMachine ? "HKLM" : "HKCU")}\\{keyPath}\\{valueName}";
}

/// <summary>
/// Starts / stops MSI Afterburner and its RivaTuner Statistics Server (RTSS, the in-game FPS / temperature overlay).
/// The app only launches and closes the user's own installed programs; it never injects anything into games.
/// </summary>
public interface IAfterburnerController
{
    /// <summary>Full path of MSIAfterburner.exe, or null when not found (customPath wins when it exists).</summary>
    string? Locate(string? customPath);

    bool IsAfterburnerRunning { get; }

    bool IsOverlayRunning { get; }

    bool Start(string afterburnerExe, out string error);

    /// <summary>Applies a saved MSI Afterburner profile (1..5) via MSIAfterburner.exe -Profile{n}.</summary>
    bool ApplyProfile(string afterburnerExe, int profileNumber, out string error)
    {
        error = "Không hỗ trợ chuyển profile Afterburner.";
        return false;
    }

    /// <summary>Closes Afterburner and RTSS (graceful first, then forced). Returns how many processes were closed.</summary>
    int Stop(out string error);
}

public enum WindowsServiceStartType : uint
{
    Boot = 0,
    System = 1,
    Automatic = 2,
    Manual = 3,
    Disabled = 4,
}

/// <summary>Native Win32 Service Control Manager operations (never touches anti-cheat or core Windows Update).</summary>
public interface IWindowsServiceController
{
    bool Exists(string serviceName);

    WindowsServiceStartType? GetStartType(string serviceName);

    bool SetStartType(string serviceName, WindowsServiceStartType startType);

    bool IsRunning(string serviceName);

    bool Stop(string serviceName, TimeSpan? timeout = null);

    bool Start(string serviceName, TimeSpan? timeout = null);
}

/// <summary>Safe Windows Scheduled Task query &amp; enable/disable operations.</summary>
public interface IScheduledTaskService
{
    bool? IsEnabled(string taskPath);

    bool SetEnabled(string taskPath, bool enabled);
}

/// <summary>Local Security Authority privilege operations (e.g., SeLockMemoryPrivilege for Large Pages).</summary>
public interface ILsaPrivilegeService
{
    bool HasPrivilege(string privilegeName);

    bool GrantPrivilege(string privilegeName);

    bool RevokePrivilege(string privilegeName);
}

/// <summary>Allowlisted system commands (bcdedit, Defender folder exclusions, per-game CFG, MMAgent compression).</summary>
public interface ISystemCommandService
{
    string? ReadBcdValue(string key);

    bool SetBcdValue(string key, string value);

    bool DeleteBcdValue(string key);

    IReadOnlyList<string>? GetDefenderExclusions();

    bool AddDefenderExclusion(string folderPath);

    bool RemoveDefenderExclusion(string folderPath);

    bool? GetProcessCfgDisabled(string executableName);

    bool SetProcessCfgDisabled(string executableName, bool disabled);

    bool? GetMemoryCompressionEnabled();

    bool SetMemoryCompressionEnabled(bool enabled);

    /// <summary>True when BitLocker protection is active on the system drive, false when off, null when unknown.</summary>
    bool? IsSystemDriveBitLockerProtected() => null;

    /// <summary>Temporarily suspends BitLocker on the system drive for rebootCount reboots before BCD changes.</summary>
    bool SuspendSystemDriveBitLocker(int rebootCount = 1) => false;
}

public interface ICommandRunner
{
    CommandResult Run(string executable, IEnumerable<string> arguments, TimeSpan timeout);
}

public sealed record CommandResult(int ExitCode, string StdOut, string StdErr, bool TimedOut)
{
    public bool Success => !TimedOut && ExitCode == 0;
}

public interface ILogSink
{
    void Write(LogEntry entry);
}

public interface IBackupStore
{
    bool HasBackup { get; }

    string Directory { get; }

    BackupDocument? Load();

    /// <summary>Loads the baseline or creates an empty one. Throws if the file exists but is corrupt.</summary>
    BackupDocument LoadOrCreate();

    void Save(BackupDocument document);

    /// <summary>Moves the baseline to an archive file after a full restore. Returns the archive path.</summary>
    string? Archive();
}

public interface IRestorePointService
{
    (bool Success, string Message) Create(string description);
}

public interface IHardwareDetector
{
    Task<HardwareProfile> DetectAsync(CancellationToken cancellationToken = default);

    Task<HardwareProfile> RefreshRuntimeAsync(HardwareProfile profile, CancellationToken cancellationToken = default);
}

public interface IDiagnosticService
{
    Task<DiagnosticSnapshot> CaptureAsync(
        HardwareProfile profile,
        IReadOnlyList<TweakPlanItem> plan,
        UserPreset preset,
        TweakOptions options,
        CancellationToken cancellationToken = default);

    Task<DiagnosticSnapshot> CaptureAsync(
        HardwareProfile profile,
        IReadOnlyList<TweakPlanItem> plan,
        UserPreset preset,
        TweakOptions options,
        bool includeNetworkPing,
        CancellationToken cancellationToken = default) =>
        CaptureAsync(profile, plan, preset, options, cancellationToken);
}
