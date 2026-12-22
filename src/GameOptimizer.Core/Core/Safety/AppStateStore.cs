using System.Text.Json;
using System.Text.Json.Serialization;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Safety;

/// <summary>
/// User settings and run history that must survive app restarts and reboots
/// (%ProgramData%\GameOptimizer\state.json). Contains no system snapshot data — that lives in backups\baseline.json.
/// </summary>
public sealed class AppState
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = 1;

    /// <summary>
    /// Game executables the USER added (gpu.gamepref + Gaming Boost). Exes discovered in Windows' UserGpuPreferences
    /// are not stored here (since <see cref="CurrentGameListSchema"/>), so they never become boost targets by accident.
    /// </summary>
    public List<string> GameExecutablePaths { get; set; } = new();

    /// <summary>Exes the user removed with "×": never re-loaded from UserGpuPreferences or auto-discovery.</summary>
    public List<string> ExcludedGameExecutablePaths { get; set; } = new();

    /// <summary>0 = written by an older version whose game list mixed user and UserGpuPreferences entries.</summary>
    public int GameListSchema { get; set; }

    public const int CurrentGameListSchema = 2;

    /// <summary>Power settings right after the last run that applied power tweaks (null = none / restored).</summary>
    public PowerFingerprint? PowerAfterApply { get; set; }

    /// <summary>MSIAfterburner.exe chosen by the user when it is not found automatically.</summary>
    public string? AfterburnerPath { get; set; }

    /// <summary>Automatically switch MSI Afterburner profile on game launch / exit while Gaming Boost is active.</summary>
    public bool EnableAfterburnerAutoProfile { get; set; }

    /// <summary>MSI Afterburner profile (1..5) applied when a game enters the foreground.</summary>
    public int AfterburnerGameProfile { get; set; } = 1;

    /// <summary>MSI Afterburner profile (0 = keep current, 1..5 = restore) applied when leaving a game or stopping Boost.</summary>
    public int AfterburnerIdleProfile { get; set; }

    /// <summary>Preset of the most recent real (non dry-run) optimization.</summary>
    public UserPreset? LastAppliedPreset { get; set; }

    public DateTime? LastAppliedUtc { get; set; }

    /// <summary>Custom selection used for the last Custom optimization (restored with the preset).</summary>
    public List<string> LastCustomSelection { get; set; } = new();

    /// <summary>Set when an optimization/restore changed something that needs a reboot; cleared once the PC rebooted.</summary>
    public DateTime? PendingRebootSinceUtc { get; set; }

    /// <summary>Tweaks waiting for a reboot to complete either an apply or a restore.</summary>
    public List<string> PendingRebootTweakIds { get; set; } = new();

    /// <summary>The subset of pending tweaks already active in this boot and waiting to be undone.</summary>
    public List<string> PendingRestoreRebootTweakIds { get; set; } = new();

    /// <summary>
    /// Reboot-bound tweaks undone by a preset switch (Esports → Cân bằng / Siêu mát) during the boot session
    /// <see cref="DeferredRevertBootUtc"/>: their original value is back in place but the tweak stays in effect until the next
    /// restart. No reboot is asked for; re-applying one in the same session needs no reboot either.
    /// </summary>
    public List<string> DeferredRevertTweakIds { get; set; } = new();

    public DateTime? DeferredRevertBootUtc { get; set; }

    /// <summary>Time of the last deferred revert, distinguishing a real restart from the initial boot estimate.</summary>
    public DateTime? DeferredRevertSinceUtc { get; set; }

    /// <summary>Boot time (UTC) of the session in which a pending reboot was detected as completed.</summary>
    public DateTime? RebootCompletedBootUtc { get; set; }

    /// <summary>Turn Gaming Boost on automatically when the app opens.</summary>
    public bool AutoStartGamingBoost { get; set; }

    public bool EnableGameProcessPriority { get; set; }

    public bool EnableMeasuredBackgroundThrottle { get; set; } = true;

    /// <summary>Pin foreground game to P-Cores / V-Cache CCD and push hogs to E-Cores / secondary CCD.</summary>
    public bool EnableCpuSetPinning { get; set; } = true;

    /// <summary>Opt-in AC-only 0.5 ms timer resolution while Gaming Boost is active.</summary>
    public bool EnableTimerResolution { get; set; }

    /// <summary>Opt-in threshold-gated Standby List auto-purge while Gaming Boost is active.</summary>
    public bool EnableAutoStandbyPurge { get; set; }

    /// <summary>Opt-in pause of WSearch during active gameplay (auto-resumes on game exit / Boost stop).</summary>
    public bool EnableServicePause { get; set; }

    /// <summary>Persisted crash-recovery flag: true while Windows Search (WSearch) is currently paused by Gaming Boost.</summary>
    public bool WSearchPausedByApp { get; set; }

    /// <summary>Real-time CPU &amp; GPU overheating / thermal throttling alert monitor.</summary>
    public bool EnableThermalAlerts { get; set; } = false;

    /// <summary>Closing the window (X) hides the app in the tray so Gaming Boost keeps running; "Thoát hẳn" quits.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>The one-time "app is still running in the tray" balloon was shown.</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>Registry values ("HKLM\path\value") whose write Windows denied (ACL-locked); see TweakOptions.</summary>
    public List<string> OsLockedRegistryKeys { get; set; } = new();
}

public interface IAppStateStore
{
    string FilePath { get; }

    /// <summary>Never throws: a missing or corrupt file yields defaults (a corrupt file is kept aside for inspection).</summary>
    AppState Load();

    void Save(AppState state);
}

public sealed class JsonAppStateStore : IAppStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();

    public JsonAppStateStore(string filePath) => FilePath = filePath;

    public string FilePath { get; }

    public static string Serialize(AppState state) => JsonSerializer.Serialize(state, JsonOptions);

    public static AppState Deserialize(string json) => JsonSerializer.Deserialize<AppState>(json, JsonOptions) ?? new AppState();

    public AppState Load()
    {
        lock (_gate)
        {
            if (!File.Exists(FilePath))
            {
                return new AppState { SchemaVersion = AppState.CurrentSchemaVersion };
            }

            try
            {
                var state = Deserialize(File.ReadAllText(FilePath));
                state.GameExecutablePaths ??= new();
                state.ExcludedGameExecutablePaths ??= new();
                state.LastCustomSelection ??= new();
                state.PendingRebootTweakIds ??= new();
                state.PendingRestoreRebootTweakIds ??= new();
                state.DeferredRevertTweakIds ??= new();
                state.OsLockedRegistryKeys ??= new();
                return state;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                TryMoveCorrupt();
                return new AppState { SchemaVersion = AppState.CurrentSchemaVersion };
            }
        }
    }

    public void Save(AppState state)
    {
        lock (_gate)
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, Serialize(state));
            File.Move(tmp, FilePath, overwrite: true);
        }
    }

    private void TryMoveCorrupt()
    {
        try
        {
            File.Move(FilePath, $"{FilePath}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true);
        }
        catch
        {
            // Best effort; defaults are used either way.
        }
    }
}
