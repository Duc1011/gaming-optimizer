namespace GameOptimizer.Core.Models;

/// <summary>Original state captured by one tweak right before it touched the system.</summary>
public sealed class TweakSnapshot
{
    public string TweakId { get; set; } = string.Empty;

    public DateTime CapturedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Registry values (in the order they were captured).</summary>
    public List<RegistryValueSnapshot> Registry { get; set; } = new();

    /// <summary>Non-registry state (active power scheme GUID, DNS list, netsh levels...).</summary>
    public Dictionary<string, string> Data { get; set; } = new(StringComparer.Ordinal);

    public List<PowerAcValueSnapshot>? PowerAcValues { get; set; }

    public Dictionary<string, string>? Ipv4DnsByAdapter { get; set; }

    /// <summary>Optimizer copy GUIDs reserved before any duplication. Null in existing backups.</summary>
    public List<Guid>? OwnedPowerSchemeIds { get; set; }

    public NvidiaGameSettingSnapshot? NvidiaGameSetting { get; set; }

    /// <summary>Set when a partially completed revert narrows this snapshot to unresolved targets.</summary>
    internal bool RestoreProgressChanged { get; set; }

    internal TweakSnapshot Copy() => new()
    {
        TweakId = TweakId,
        CapturedAtUtc = CapturedAtUtc,
        Data = new Dictionary<string, string>(Data, StringComparer.Ordinal),
        Registry = Registry.ToList(),
        PowerAcValues = PowerAcValues?.ToList(),
        Ipv4DnsByAdapter = Ipv4DnsByAdapter is { } dns ? new Dictionary<string, string>(dns, StringComparer.OrdinalIgnoreCase) : null,
        OwnedPowerSchemeIds = OwnedPowerSchemeIds?.ToList(),
        NvidiaGameSetting = NvidiaGameSetting,
    };
}

public sealed record PowerAcValueSnapshot(Guid Scheme, Guid Subgroup, Guid Setting, uint Value);

/// <summary>A DWORD can be inherited from another profile or predefined by the driver instead of being locally overridden.</summary>
public sealed record NvidiaGameProfileDword(string ProfileName, string Applications, uint? Value, uint? LocalOverride);

public sealed record NvidiaGameSettingSnapshot(string ExecutablePath, NvidiaGameProfileDword Original);

/// <summary>
/// The "baseline" document: the very first original state of every tweak that was applied.
/// Re-running the optimizer never overwrites an existing entry, so Restore always returns to
/// the pre-optimizer state even after several runs.
/// </summary>
public sealed class BackupDocument
{
    public int SchemaVersion { get; set; } = 1;

    public string AppVersion { get; set; } = string.Empty;

    public string MachineName { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Tweak ids in the order they were first applied (restore runs in reverse).</summary>
    public List<string> AppliedOrder { get; set; } = new();

    public Dictionary<string, TweakSnapshot> Snapshots { get; set; } = new(StringComparer.Ordinal);
}
