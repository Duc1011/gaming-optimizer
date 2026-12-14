using System.Collections.Concurrent;
using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.Core.Contracts;

/// <summary>Bundle of system services a tweak may use.</summary>
public sealed class SystemServices
{
    public SystemServices(
        IRegistryAccess registry,
        IPowerService power,
        INetworkService network,
        INativeSystem native,
        bool isReadOnly = false,
        INvApiService? nvApi = null,
        IMachinePolicyService? machinePolicy = null,
        IWindowsServiceController? serviceController = null,
        IScheduledTaskService? scheduledTasks = null,
        ILsaPrivilegeService? lsaPrivileges = null,
        ISystemCommandService? systemCommands = null)
    {
        Registry = registry;
        Power = power;
        Network = network;
        Native = native;
        NvApi = nvApi ?? NullNvApiService.Instance;
        MachinePolicy = machinePolicy ?? NullMachinePolicyService.Instance;
        ServiceController = serviceController ?? NullServiceController.Instance;
        ScheduledTasks = scheduledTasks ?? NullScheduledTaskService.Instance;
        LsaPrivileges = lsaPrivileges ?? NullLsaPrivilegeService.Instance;
        SystemCommands = systemCommands ?? NullSystemCommandService.Instance;
        IsReadOnly = isReadOnly;
    }

    public IRegistryAccess Registry { get; }

    public IPowerService Power { get; }

    public INetworkService Network { get; }

    public INativeSystem Native { get; }

    public INvApiService NvApi { get; }

    /// <summary>Local Group Policy fallback for OS-protected HKLM\Software\Policies values.</summary>
    public IMachinePolicyService MachinePolicy { get; }

    /// <summary>Native Win32 Service Control Manager operations.</summary>
    public IWindowsServiceController ServiceController { get; }

    /// <summary>Windows Scheduled Tasks query / toggle.</summary>
    public IScheduledTaskService ScheduledTasks { get; }

    /// <summary>LSA user privilege grants (e.g., SeLockMemoryPrivilege).</summary>
    public ILsaPrivilegeService LsaPrivileges { get; }

    /// <summary>Allowlisted system commands (bcdedit, Defender exclusions, CFG, MMAgent).</summary>
    public ISystemCommandService SystemCommands { get; }

    /// <summary>True for the Dry-Run view: every write throws <see cref="DryRunViolationException"/>.</summary>
    public bool IsReadOnly { get; }

    public SystemServices AsReadOnly() =>
        IsReadOnly
            ? this
            : new SystemServices(
                new ReadOnlyRegistryAccess(Registry),
                new ReadOnlyPowerService(Power),
                new ReadOnlyNetworkService(Network),
                new ReadOnlyNativeSystem(Native),
                isReadOnly: true,
                nvApi: new ReadOnlyNvApiService(NvApi),
                machinePolicy: new ReadOnlyMachinePolicyService(MachinePolicy),
                serviceController: new ReadOnlyServiceController(ServiceController),
                scheduledTasks: new ReadOnlyScheduledTaskService(ScheduledTasks),
                lsaPrivileges: new ReadOnlyLsaPrivilegeService(LsaPrivileges),
                systemCommands: new ReadOnlySystemCommandService(SystemCommands));
}

public sealed class TweakOptions
{
    public DnsProvider Dns { get; set; } = DnsProvider.Cloudflare;

    /// <summary>Overrides temp roots (tests). Null = %TEMP% and %SystemRoot%\Temp.</summary>
    public IReadOnlyList<string>? TempRootsOverride { get; set; }

    /// <summary>Overrides shader cache roots (tests). Null = vendor defaults under %LOCALAPPDATA%.</summary>
    public IReadOnlyList<string>? ShaderRootsOverride { get; set; }

    public TimeSpan TempMinAge { get; set; } = TimeSpan.FromHours(24);

    /// <summary>Full paths to game executables for Per-Game High Performance GPU preference (gpu.gamepref).</summary>
    public List<string> GameExecutablePaths { get; set; } = new();

    /// <summary>Subset of <see cref="GameExecutablePaths"/> the user added (persisted; Gaming Boost targets).</summary>
    public List<string> UserGameExecutablePaths { get; set; } = new();

    /// <summary>Exes the user removed: excluded from UserGpuPreferences re-loading and from auto-discovery.</summary>
    public List<string> ExcludedGameExecutablePaths { get; set; } = new();

    /// <summary>Desired NVIDIA Shader Disk Cache max size in MB (default 10 GB; 0xFFFFFFFF = Unlimited).</summary>
    public uint NvidiaShaderCacheMb { get; set; } = NvApiConstants.ShaderCache10Gb;

    /// <summary>Explicit user override to allow VBS/HVCI toggle even when Vanguard/FACEIT anti-cheat is detected.</summary>
    public bool ForceVbsWithAntiCheat { get; set; }

    // Registry values ("HKLM\path\value") whose write was denied by OS ACLs. Persisted in state.json so a fresh
    // app instance after a reboot still knows they are OS-locked and does not report "not optimal" for them.
    private readonly ConcurrentDictionary<string, byte> _osLockedKeys = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> OsLockedRegistryKeys => _osLockedKeys.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();

    public bool IsOsLocked(string display) => _osLockedKeys.ContainsKey(display);

    public void MarkOsLocked(string display) => _osLockedKeys.TryAdd(display, 0);

    public void ClearOsLocked(string display) => _osLockedKeys.TryRemove(display, out _);

    public void LoadOsLockedKeys(IEnumerable<string> keys)
    {
        _osLockedKeys.Clear();
        foreach (var k in keys.Where(k => !string.IsNullOrWhiteSpace(k)))
        {
            _osLockedKeys.TryAdd(k, 0);
        }
    }
}

public sealed class TweakContext
{
    public TweakContext(
        HardwareProfile profile,
        SystemServices services,
        UserPreset preset,
        TweakOptions options,
        ILogSink log)
    {
        Profile = profile;
        Services = services;
        Preset = preset;
        Options = options;
        Log = log;
    }

    public HardwareProfile Profile { get; }

    public SystemServices Services { get; }

    public UserPreset Preset { get; }

    public TweakOptions Options { get; }

    public ILogSink Log { get; }

    public bool IsReadOnly => Services.IsReadOnly;

    /// <summary>The targets captured for this apply, before any write by this tweak.</summary>
    internal TweakSnapshot? CapturedSnapshot { get; init; }

    /// <summary>The persisted original state, including owned resources from earlier runs.</summary>
    internal TweakSnapshot? BaselineSnapshot { get; init; }
}
