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
}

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
