using System.Text;
using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Tests;

/// <summary>In-memory registry that counts every write.</summary>
public sealed class FakeRegistry : IRegistryAccess
{
    private readonly Dictionary<string, Dictionary<string, RegValue>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public int WriteCount { get; private set; }

    public HashSet<string> ReadDeniedKeys { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> WriteDeniedKeys { get; } = new(StringComparer.OrdinalIgnoreCase);

    private static string K(RegHive hive, string path) => (hive == RegHive.LocalMachine ? "HKLM\\" : "HKCU\\") + path.Trim('\\');

    public void DenyRead(RegHive hive, string keyPath) => ReadDeniedKeys.Add(K(hive, keyPath));

    public void DenyWrite(RegHive hive, string keyPath) => WriteDeniedKeys.Add(K(hive, keyPath));

    public FakeRegistry SeedKey(RegHive hive, string path)
    {
        if (!_keys.ContainsKey(K(hive, path)))
        {
            _keys[K(hive, path)] = new Dictionary<string, RegValue>(StringComparer.OrdinalIgnoreCase);
        }

        return this;
    }

    public FakeRegistry Seed(RegHive hive, string path, string name, RegValue value)
    {
        SeedKey(hive, path);
        _keys[K(hive, path)][name] = value;
        return this;
    }

    public bool KeyExists(RegHive hive, string keyPath)
    {
        var k = K(hive, keyPath);
        if (ReadDeniedKeys.Contains(k))
        {
            throw new UnauthorizedAccessException($"Access denied (read): {k}");
        }

        return _keys.ContainsKey(k) || _keys.Keys.Any(x => x.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase));
    }

    public RegValue? GetValue(RegHive hive, string keyPath, string valueName)
    {
        var k = K(hive, keyPath);
        if (ReadDeniedKeys.Contains(k))
        {
            throw new UnauthorizedAccessException($"Access denied (read): {k}");
        }

        return _keys.TryGetValue(k, out var values) && values.TryGetValue(valueName, out var v) ? v : null;
    }

    public void SetValue(RegHive hive, string keyPath, string valueName, RegValue value)
    {
        var k = K(hive, keyPath);
        if (WriteDeniedKeys.Contains(k))
        {
            throw new UnauthorizedAccessException($"Access denied (write): {k}");
        }

        WriteCount++;
        SeedKey(hive, keyPath);
        _keys[k][valueName] = value;
    }

    public void DeleteValue(RegHive hive, string keyPath, string valueName)
    {
        var k = K(hive, keyPath);
        if (WriteDeniedKeys.Contains(k))
        {
            throw new UnauthorizedAccessException($"Access denied (delete): {k}");
        }

        WriteCount++;
        if (_keys.TryGetValue(k, out var values))
        {
            values.Remove(valueName);
        }
    }

    public void DeleteKeyIfEmpty(RegHive hive, string keyPath)
    {
        var k = K(hive, keyPath);
        if (WriteDeniedKeys.Contains(k))
        {
            throw new UnauthorizedAccessException($"Access denied (delete key): {k}");
        }

        WriteCount++;
        if (_keys.TryGetValue(k, out var values) && values.Count == 0
            && !_keys.Keys.Any(x => x.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase)))
        {
            _keys.Remove(k);
        }
    }

    public IReadOnlyList<string> GetSubKeyNames(RegHive hive, string keyPath)
    {
        var prefix = K(hive, keyPath) + "\\";
        return _keys.Keys
            .Where(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(x => x[prefix.Length..].Split('\\')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<string> GetValueNames(RegHive hive, string keyPath) =>
        _keys.TryGetValue(K(hive, keyPath), out var values) ? values.Keys.ToList() : Array.Empty<string>();

    /// <summary>Write performed by a Windows system component (Group Policy service): ignores app-level denials.</summary>
    public void SystemSet(RegHive hive, string keyPath, string valueName, RegValue value)
    {
        SeedKey(hive, keyPath);
        _keys[K(hive, keyPath)][valueName] = value;
    }

    /// <summary>Delete by a system component; removes the key when it becomes empty (Registry CSE cleanup).</summary>
    public void SystemDelete(RegHive hive, string keyPath, string valueName)
    {
        var k = K(hive, keyPath);
        if (_keys.TryGetValue(k, out var values))
        {
            values.Remove(valueName);
            if (values.Count == 0 && !_keys.Keys.Any(x => x.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                _keys.Remove(k);
            }
        }
    }

    /// <summary>Canonical text dump for "state equals initial state" assertions.</summary>
    public string Dump()
    {
        var sb = new StringBuilder();
        foreach (var key in _keys.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append('[').Append(key.ToUpperInvariant()).AppendLine("]");
            foreach (var (name, value) in _keys[key].OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase))
            {
                var data = value.Data switch
                {
                    string[] arr => string.Join("|", arr),
                    byte[] bytes => Convert.ToBase64String(bytes),
                    _ => Convert.ToString(value.Data, System.Globalization.CultureInfo.InvariantCulture),
                };
                sb.Append("  ").Append(name).Append('=').Append(value.Kind).Append(':').AppendLine(data);
            }
        }

        return sb.ToString();
    }
}

public sealed class FakePower : IPowerService
{
    public Dictionary<Guid, string> Schemes { get; } = new()
    {
        [PowerGuids.Balanced] = "Balanced",
        [PowerGuids.HighPerformance] = "High performance",
    };

    /// <summary>Hidden templates that can be duplicated but are not listed (Ultimate).</summary>
    public HashSet<Guid> HiddenTemplates { get; } = new() { PowerGuids.UltimatePerformance };

    public Dictionary<(Guid, Guid, Guid), uint> AcValues { get; } = new();

    public HashSet<Guid> DeniedAcWriteSchemes { get; } = new();

    public uint DefaultAcValue { get; set; } = 1;

    public Guid Active { get; set; } = PowerGuids.Balanced;

    public bool ModernStandby { get; set; }

    public Guid? ActiveOverlay { get; set; } = PowerGuids.OverlayBalanced;

    public int Mutations { get; private set; }

    public Guid? GetActiveScheme() => Active;

    public Guid? GetActiveOverlayScheme() => ModernStandby ? ActiveOverlay : null;

    public bool SetActiveOverlayScheme(Guid overlayScheme)
    {
        Mutations++;
        if (!ModernStandby)
        {
            return false;
        }

        ActiveOverlay = overlayScheme;
        return true;
    }

    public bool IsModernStandbySupported() => ModernStandby;

    public IReadOnlyList<PowerSchemeInfo> ListSchemes() => Schemes.Select(s => new PowerSchemeInfo(s.Key, s.Value)).ToList();

    public bool SetActiveScheme(Guid scheme)
    {
        Mutations++;
        if (!Schemes.ContainsKey(scheme))
        {
            return false;
        }

        Active = scheme;
        return true;
    }

    public Guid? DuplicateScheme(Guid source) => DuplicateScheme(source, Guid.NewGuid());

    public Guid? DuplicateScheme(Guid source, Guid destination)
    {
        Mutations++;
        if ((!Schemes.ContainsKey(source) && !HiddenTemplates.Contains(source)) || Schemes.ContainsKey(destination))
        {
            return null;
        }

        Schemes[destination] = source == PowerGuids.UltimatePerformance ? "Ultimate Performance" : "Copy";
        return destination;
    }

    public bool RenameScheme(Guid scheme, string name)
    {
        Mutations++;
        Schemes[scheme] = name;
        return true;
    }

    public bool DeleteScheme(Guid scheme)
    {
        Mutations++;
        AcValues.Keys.Where(k => k.Item1 == scheme).ToList().ForEach(k => AcValues.Remove(k));
        return Schemes.Remove(scheme);
    }

    public uint? ReadAcValueIndex(Guid scheme, Guid subgroup, Guid setting) =>
        !Schemes.ContainsKey(scheme) ? null : AcValues.TryGetValue((scheme, subgroup, setting), out var v) ? v : DefaultAcValue;

    public bool WriteAcValueIndex(Guid scheme, Guid subgroup, Guid setting, uint value)
    {
        Mutations++;
        if (!Schemes.ContainsKey(scheme) || DeniedAcWriteSchemes.Contains(scheme))
        {
            return false;
        }

        AcValues[(scheme, subgroup, setting)] = value;
        return true;
    }

    public string Dump() =>
        $"active={Active};overlay={(ModernStandby ? ActiveOverlay?.ToString() : "none")};" + string.Join(";", Schemes.OrderBy(s => s.Key).Select(s => $"{s.Key}={s.Value}"))
        + ";" + string.Join(";", AcValues.Where(a => a.Value != DefaultAcValue).OrderBy(a => a.Key.ToString()).Select(a => $"{a.Key}={a.Value}"));
}

public sealed class FakeNetwork : INetworkService
{
    private readonly FakeRegistry _registry;
    private readonly Dictionary<int, string> _indexToAdapter = new();

    public FakeNetwork(FakeRegistry registry) => _registry = registry;

    public string? AutoTuning { get; set; } = "normal";

    public bool? Rss { get; set; } = true;

    public int Mutations { get; private set; }

    public int DnsFlushes { get; private set; }

    public void MapAdapter(int index, string adapterId) => _indexToAdapter[index] = adapterId;

    public string? GetTcpAutoTuningLevel() => AutoTuning;

    public bool SetTcpAutoTuningLevel(string level)
    {
        Mutations++;
        AutoTuning = level;
        return true;
    }

    public bool? GetRssEnabled() => Rss;

    public bool SetRssEnabled(bool enabled)
    {
        Mutations++;
        Rss = enabled;
        return true;
    }

    public bool SetDnsStatic(int interfaceIndex, IReadOnlyList<string> servers) => WriteDns(interfaceIndex, string.Join(",", servers));

    public bool SetDnsDhcp(int interfaceIndex) => WriteDns(interfaceIndex, string.Empty);

    private bool WriteDns(int index, string value)
    {
        Mutations++;
        if (!_indexToAdapter.TryGetValue(index, out var adapter))
        {
            return false;
        }

        _registry.SetValue(RegHive.LocalMachine, $@"{RegistryPaths.TcpipInterfaces}\{adapter}", RegistryPaths.NameServer, RegValue.Text(value));
        return true;
    }

    public bool FlushDnsCache()
    {
        Mutations++;
        DnsFlushes++;
        return true;
    }

    public bool FlushArpCache(int interfaceIndex)
    {
        Mutations++;
        return true;
    }

    public int? ResolveInterfaceIndex(string adapterId) =>
        _indexToAdapter.Where(p => string.Equals(p.Value, adapterId, StringComparison.OrdinalIgnoreCase)).Select(p => (int?)p.Key).FirstOrDefault();
}

public sealed class FakeNative : INativeSystem
{
    public MemoryStatus Memory { get; set; } = new(16384, 9000, 6000, 1500);

    public int Purges { get; private set; }

    public int TimerCalls { get; private set; }

    public bool TimerHeld { get; private set; }

    public PowerSource CurrentPowerSource { get; set; } = PowerSource.Ac;

    public int VisualEffectsCalls { get; private set; }

    public bool? LastAnimationsDisabled { get; private set; }

    public int BroadcastCalls { get; private set; }

    public SystemLoadInfo? LoadInfo { get; set; } = new(40, 2, 1024, new[] { "chrome", "Spotify" });

    public MemoryStatus GetMemoryStatus() => Memory;

    public PowerSource GetCurrentPowerSource() => CurrentPowerSource;

    public bool ApplyVisualEffects(bool disableAnimations, bool keepFontSmoothing = true)
    {
        VisualEffectsCalls++;
        LastAnimationsDisabled = disableAnimations;
        return true;
    }

    public bool BroadcastSettingChange(string area = "ImmersiveColorSet")
    {
        BroadcastCalls++;
        return true;
    }

    public SystemLoadInfo? GetSystemLoad() => LoadInfo;

    /// <summary>Scripted CPU clock readings (cycled); null list = counter unavailable.</summary>
    public List<CpuClockReading>? CpuReadings { get; set; } = new() { new CpuClockReading(2900, 3200, 90.6) };

    public int CpuSamples { get; private set; }

    public CpuClockReading? SampleCpuClock()
    {
        if (CpuReadings is null || CpuReadings.Count == 0)
        {
            return null;
        }

        Thread.Sleep(5);
        return CpuReadings[CpuSamples++ % CpuReadings.Count];
    }

    public GpuTelemetry? Gpu { get; set; } = new(52, 1395, 18.5);

    public int GpuQueries { get; private set; }

    public CpuThermalSample? CpuThermal { get; set; } = new(65.0, 4100, 3200, 128.0, 22.0, 100.0);

    public CpuThermalSample? SampleCpuThermal() => CpuThermal;

    public GpuTelemetry? QueryNvidiaGpu()
    {
        GpuQueries++;
        return Gpu;
    }

    public bool PurgeStandbyList(out string error)
    {
        error = string.Empty;
        Purges++;
        Memory = Memory with { FreeMb = Memory.FreeMb + Memory.StandbyMb, StandbyMb = 0 };
        return true;
    }

    public TimerResolutionInfo? QueryTimerResolution() => new(15.625, 0.5, TimerHeld ? 0.5 : 15.625);

    public bool SetTimerResolution(uint desired100ns, bool enable, out uint current100ns)
    {
        TimerCalls++;
        TimerHeld = enable;
        current100ns = enable ? desired100ns : 156250;
        return true;
    }
}

public sealed class FakeNvApi : INvApiService
{
    public bool IsAvailable { get; set; } = true;

    public Dictionary<uint, uint> BaseSettings { get; } = new();

    public int Mutations { get; private set; }

    public Dictionary<(string Path, uint SettingId), NvidiaGameProfileDword> GameSettings { get; } = new();

    private readonly Dictionary<(string Path, uint SettingId), uint?> _inheritedGameValues = new();

    public bool RejectGameWrites { get; set; }

    public int GameMutations { get; private set; }

    public void SeedGameSetting(string path, uint settingId, string profileName, string applications, uint? inheritedValue, uint? localOverride = null)
    {
        _inheritedGameValues[(path, settingId)] = inheritedValue;
        GameSettings[(path, settingId)] = new NvidiaGameProfileDword(profileName, applications, localOverride ?? inheritedValue, localOverride);
    }

    public NvidiaGameProfileDword? ReadGameProfileDword(string executablePath, uint settingId) =>
        IsAvailable ? GameSettings.GetValueOrDefault((executablePath, settingId)) : null;

    public bool WriteGameProfileDword(string executablePath, uint settingId, NvidiaGameProfileDword expected, uint? value)
    {
        var key = (executablePath, settingId);
        if (RejectGameWrites || ReadGameProfileDword(executablePath, settingId) != expected)
        {
            return false;
        }

        GameMutations++;
        GameSettings[key] = expected with { Value = value ?? _inheritedGameValues.GetValueOrDefault(key), LocalOverride = value };
        return true;
    }

    public uint? GetBaseProfileDword(uint settingId) =>
        IsAvailable && BaseSettings.TryGetValue(settingId, out var v) ? v : null;

    public bool SetBaseProfileDword(uint settingId, uint value)
    {
        if (!IsAvailable)
        {
            return false;
        }

        Mutations++;
        BaseSettings[settingId] = value;
        return true;
    }

    public bool RestoreBaseProfileDefault(uint settingId)
    {
        if (!IsAvailable)
        {
            return false;
        }

        Mutations++;
        BaseSettings.Remove(settingId);
        return true;
    }

    public string Dump() =>
        string.Join(";", BaseSettings.OrderBy(kv => kv.Key).Select(kv => $"0x{kv.Key:X8}={kv.Value}"));
}

public sealed class FakeProcessBoost : IProcessBoostService
{
    public ForegroundProcessInfo? Foreground { get; set; }

    public List<BackgroundCpuSample> Running { get; } = new();

    public Dictionary<int, uint> Priorities { get; } = new();

    public Dictionary<int, bool?> EcoQos { get; } = new();

    public Dictionary<int, long> Identities { get; } = new();

    public CpuSetTopology? CpuSetTopology { get; set; }

    public Dictionary<int, uint[]?> DefaultCpuSets { get; } = new();

    public Dictionary<int, int> IoPriorities { get; } = new();

    public Dictionary<int, int> PagePriorities { get; } = new();

    public ForegroundProcessInfo? GetForegroundProcess() => Foreground;

    public IReadOnlyList<BackgroundCpuSample> SampleBackgroundCpu() => Running;

    public long? GetProcessIdentity(int processId) => Identities.GetValueOrDefault(processId, processId);

    public uint? GetPriorityClass(int processId) =>
        Priorities.TryGetValue(processId, out var p) ? p : GameOptimizer.Core.Engine.ProcessBoostRules.NormalPriorityClass;

    public bool SetPriorityClass(int processId, uint priorityClass, long expectedIdentity)
    {
        if (GetProcessIdentity(processId) != expectedIdentity)
        {
            return false;
        }

        Priorities[processId] = priorityClass;
        return true;
    }

    public bool TryGetEcoQos(int processId, out bool? enabled)
    {
        enabled = EcoQos.GetValueOrDefault(processId);
        return true;
    }

    public bool SetEcoQos(int processId, bool? enabled, long expectedIdentity)
    {
        if (GetProcessIdentity(processId) != expectedIdentity)
        {
            return false;
        }

        EcoQos[processId] = enabled;
        return true;
    }

    public CpuSetTopology? GetCpuSetTopology() => CpuSetTopology;

    public bool SetProcessDefaultCpuSets(int processId, uint[]? cpuSetIds, long expectedIdentity)
    {
        if (GetProcessIdentity(processId) != expectedIdentity)
        {
            return false;
        }

        DefaultCpuSets[processId] = cpuSetIds is { Length: > 0 } ? cpuSetIds.ToArray() : null;
        return true;
    }

    public int? GetIoPriority(int processId) =>
        IoPriorities.TryGetValue(processId, out var p) ? p : GameOptimizer.Core.Engine.ProcessBoostRules.IoPriorityNormal;

    public bool SetIoPriority(int processId, int ioPriority, long expectedIdentity)
    {
        if (GetProcessIdentity(processId) != expectedIdentity)
        {
            return false;
        }

        IoPriorities[processId] = ioPriority;
        return true;
    }

    public int? GetPagePriority(int processId) =>
        PagePriorities.TryGetValue(processId, out var p) ? p : GameOptimizer.Core.Engine.ProcessBoostRules.PagePriorityNormal;

    public bool SetPagePriority(int processId, int pagePriority, long expectedIdentity)
    {
        if (GetProcessIdentity(processId) != expectedIdentity)
        {
            return false;
        }

        PagePriorities[processId] = pagePriority;
        return true;
    }
}

public sealed class FakeServiceController : IWindowsServiceController
{
    public Dictionary<string, (WindowsServiceStartType StartType, bool Running)> Services { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int Mutations { get; private set; }

    public int StopCalls { get; private set; }

    public bool FailStop { get; set; }

    public FakeServiceController Seed(string name, WindowsServiceStartType startType, bool running)
    {
        Services[name] = (startType, running);
        return this;
    }

    public bool Exists(string serviceName) => Services.ContainsKey(serviceName);

    public WindowsServiceStartType? GetStartType(string serviceName) =>
        Services.TryGetValue(serviceName, out var s) ? s.StartType : null;

    public bool SetStartType(string serviceName, WindowsServiceStartType startType)
    {
        if (!Services.TryGetValue(serviceName, out var s))
        {
            return false;
        }

        Mutations++;
        Services[serviceName] = (startType, s.Running);
        return true;
    }

    public bool IsRunning(string serviceName) =>
        Services.TryGetValue(serviceName, out var s) && s.Running;

    public bool Stop(string serviceName, TimeSpan? timeout = null)
    {
        StopCalls++;
        if (FailStop || !Services.TryGetValue(serviceName, out var s))
        {
            return false;
        }

        Mutations++;
        Services[serviceName] = (s.StartType, false);
        return true;
    }

    public bool Start(string serviceName, TimeSpan? timeout = null)
    {
        if (!Services.TryGetValue(serviceName, out var s))
        {
            return false;
        }

        Mutations++;
        Services[serviceName] = (s.StartType, true);
        return true;
    }

    public string Dump() =>
        string.Join(";", Services.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => $"{kv.Key}={kv.Value.StartType}:{(kv.Value.Running ? 1 : 0)}"));
}

public sealed class FakeScheduledTaskService : IScheduledTaskService
{
    public Dictionary<string, bool> Tasks { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int Mutations { get; private set; }

    public FakeScheduledTaskService Seed(string taskPath, bool enabled)
    {
        Tasks[taskPath] = enabled;
        return this;
    }

    public bool? IsEnabled(string taskPath) =>
        Tasks.TryGetValue(taskPath, out var enabled) ? enabled : null;

    public bool SetEnabled(string taskPath, bool enabled)
    {
        if (!Tasks.ContainsKey(taskPath))
        {
            return false;
        }

        Mutations++;
        Tasks[taskPath] = enabled;
        return true;
    }

    public string Dump() =>
        string.Join(";", Tasks.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => $"{kv.Key}={(kv.Value ? 1 : 0)}"));
}

public sealed class FakeLsaPrivilegeService : ILsaPrivilegeService
{
    public HashSet<string> Privileges { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int Mutations { get; private set; }

    public bool FailWrites { get; set; }

    public bool HasPrivilege(string privilegeName) => Privileges.Contains(privilegeName);

    public bool GrantPrivilege(string privilegeName)
    {
        if (FailWrites)
        {
            return false;
        }

        Mutations++;
        Privileges.Add(privilegeName);
        return true;
    }

    public bool RevokePrivilege(string privilegeName)
    {
        if (FailWrites)
        {
            return false;
        }

        Mutations++;
        Privileges.Remove(privilegeName);
        return true;
    }

    public string Dump() =>
        string.Join(";", Privileges.OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
}

public sealed class FakeSystemCommandService : ISystemCommandService
{
    public Dictionary<string, string> BcdValues { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> DefenderExclusions { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> CfgDisabledExes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool? MemoryCompressionEnabled { get; set; } = true;

    public int Mutations { get; private set; }

    public bool FailWrites { get; set; }

    public bool SimulateDefenderReadFailure { get; set; }

    public bool? BitLockerProtected { get; set; } = false;

    public bool SuspendBitLockerSucceeds { get; set; } = true;

    public int BitLockerSuspendCalls { get; private set; }

    public string? ReadBcdValue(string key) =>
        BcdValues.TryGetValue(key, out var val) ? val : null;

    public bool SetBcdValue(string key, string value)
    {
        if (FailWrites)
        {
            return false;
        }

        Mutations++;
        BcdValues[key] = value;
        return true;
    }

    public bool DeleteBcdValue(string key)
    {
        if (FailWrites)
        {
            return false;
        }

        Mutations++;
        BcdValues.Remove(key);
        return true;
    }

    public bool? IsSystemDriveBitLockerProtected() => BitLockerProtected;

    public bool SuspendSystemDriveBitLocker(int rebootCount = 1)
    {
        BitLockerSuspendCalls++;
        if (FailWrites || !SuspendBitLockerSucceeds)
        {
            return false;
        }

        Mutations++;
        return true;
    }

    public IReadOnlyList<string>? GetDefenderExclusions() =>
        SimulateDefenderReadFailure ? null : DefenderExclusions.ToList();

    public bool AddDefenderExclusion(string folderPath)
    {
        if (FailWrites)
        {
            return false;
        }

        Mutations++;
        DefenderExclusions.Add(folderPath);
        return true;
    }

    public bool RemoveDefenderExclusion(string folderPath)
    {
        if (FailWrites)
        {
            return false;
        }

        Mutations++;
        DefenderExclusions.Remove(folderPath);
        return true;
    }

    public bool? GetProcessCfgDisabled(string executableName) => CfgDisabledExes.Contains(executableName);

    public bool SetProcessCfgDisabled(string executableName, bool disabled)
    {
        if (FailWrites)
        {
            return false;
        }

        Mutations++;
        if (disabled)
        {
            CfgDisabledExes.Add(executableName);
        }
        else
        {
            CfgDisabledExes.Remove(executableName);
        }

        return true;
    }

    public bool? GetMemoryCompressionEnabled() => MemoryCompressionEnabled;

    public bool SetMemoryCompressionEnabled(bool enabled)
    {
        if (FailWrites)
        {
            return false;
        }

        Mutations++;
        MemoryCompressionEnabled = enabled;
        return true;
    }

    public string Dump() =>
        "bcd=" + string.Join(",", BcdValues.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => $"{kv.Key}:{kv.Value}"))
        + "|def=" + string.Join(",", DefenderExclusions.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        + "|cfg=" + string.Join(",", CfgDisabledExes.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        + "|comp=" + (MemoryCompressionEnabled?.ToString() ?? "null");
}

public sealed class FakeRestorePoint : IRestorePointService
{
    public int Calls { get; private set; }

    public (bool Success, string Message) Create(string description)
    {
        Calls++;
        return (true, "fake restore point");
    }
}

/// <summary>Throws on every call: used to prove fault isolation.</summary>
public sealed class ExplodingTweak : GameOptimizer.Core.Engine.TweakBase
{
    public ExplodingTweak()
        : base("test.explode", TweakCategory.System, RiskLevel.Safe, PresetLevel.Balanced, false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    public override TweakState GetCurrentState(TweakContext context) => throw new InvalidOperationException("boom");

    public override TweakSnapshot? CaptureSnapshot(TweakContext context) => NewSnapshot();

    public override TweakResult Apply(TweakContext context, bool dryRun) => throw new InvalidOperationException("boom");

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot) => Reverted();

    public override bool Verify(TweakContext context) => false;
}

/// <summary>Deliberately ignores dryRun: the read-only guard must still block it.</summary>
public sealed class RogueTweak : GameOptimizer.Core.Engine.TweakBase
{
    public RogueTweak()
        : base("test.rogue", TweakCategory.System, RiskLevel.Safe, PresetLevel.Balanced, false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    public override TweakState GetCurrentState(TweakContext context) => new(false, "rogue");

    public override TweakSnapshot? CaptureSnapshot(TweakContext context) => NewSnapshot();

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        context.Services.Registry.SetValue(RegHive.LocalMachine, @"SOFTWARE\Rogue", "x", RegValue.DWord(1));
        return Result(TweakOutcome.Applied, "rogue wrote");
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot) => Reverted();

    public override bool Verify(TweakContext context) => true;
}

/// <summary>
/// Local Group Policy stand-in: <see cref="SetDword"/>/<see cref="DeleteValue"/> edit the GPO store only; <see cref="Refresh"/>
/// plays the Registry client-side extension (applies GPO values as SYSTEM, deletes values it applied before but that
/// are no longer configured).
/// </summary>
public sealed class FakeMachinePolicy : IMachinePolicyService
{
    private readonly FakeRegistry _registry;
    private readonly HashSet<string> _applied = new(StringComparer.OrdinalIgnoreCase);

    public FakeMachinePolicy(FakeRegistry registry) => _registry = registry;

    /// <summary>Default false = Windows Home (no local GPO): old behaviour, no policy calls.</summary>
    public bool IsAvailable { get; set; }

    /// <summary>False simulates gpupdate failing / the policy never landing.</summary>
    public bool RefreshApplies { get; set; } = true;

    public Dictionary<string, uint> Gpo { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int Saves { get; private set; }

    public int Refreshes { get; private set; }

    private static string Key(string subKey, string name) => subKey + "\\" + name;

    public void SetDword(string policySubKey, string valueName, uint value)
    {
        if (!IsAvailable)
        {
            throw new InvalidOperationException("no GPO");
        }

        Saves++;
        Gpo[Key(policySubKey, valueName)] = value;
    }

    public void DeleteValue(string policySubKey, string valueName)
    {
        if (!IsAvailable)
        {
            throw new InvalidOperationException("no GPO");
        }

        Saves++;
        Gpo.Remove(Key(policySubKey, valueName));
    }

    public bool Refresh(TimeSpan timeout)
    {
        Refreshes++;
        if (!RefreshApplies)
        {
            return false;
        }

        foreach (var stale in _applied.Where(k => !Gpo.ContainsKey(k)).ToList())
        {
            var cut = stale.LastIndexOf('\\');
            _registry.SystemDelete(RegHive.LocalMachine, stale[..cut], stale[(cut + 1)..]);
            _applied.Remove(stale);
        }

        foreach (var (k, v) in Gpo)
        {
            var cut = k.LastIndexOf('\\');
            _registry.SystemSet(RegHive.LocalMachine, k[..cut], k[(cut + 1)..], RegValue.DWord(v));
            _applied.Add(k);
        }

        return true;
    }
}

public sealed class FakeAfterburnerController : IAfterburnerController
{
    public bool IsAfterburnerRunning { get; set; }

    public bool IsOverlayRunning { get; set; }

    public string? LocatedPath { get; set; } = @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe";

    public bool FailApplyProfile { get; set; }

    public List<int> AppliedProfiles { get; } = new();

    public string? Locate(string? customPath) => customPath ?? LocatedPath;

    public bool Start(string afterburnerExe, out string error)
    {
        error = string.Empty;
        IsAfterburnerRunning = true;
        return true;
    }

    public bool ApplyProfile(string afterburnerExe, int profileNumber, out string error)
    {
        if (FailApplyProfile || profileNumber is < 1 or > 5)
        {
            error = "simulated failure";
            return false;
        }

        error = string.Empty;
        AppliedProfiles.Add(profileNumber);
        return true;
    }

    public int Stop(out string error)
    {
        error = string.Empty;
        IsAfterburnerRunning = false;
        return 1;
    }
}
