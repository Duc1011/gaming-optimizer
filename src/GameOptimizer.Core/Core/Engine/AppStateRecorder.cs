using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;
using GameOptimizer.Tweaks.Gpu;

namespace GameOptimizer.Core.Engine;

/// <summary>
/// Pure glue between <see cref="AppState"/> (state.json) and a run: what to remember after optimize / restore and
/// what to load back into <see cref="TweakOptions"/> on start-up. Kept out of the UI so it is unit-testable.
/// </summary>
public static class AppStateRecorder
{
    /// <summary>
    /// Game lists read from disk + registry. <see cref="UserGames"/> = added by the user (state.json);
    /// <see cref="WindowsGames"/> = already set to High Performance in UserGpuPreferences by someone else.
    /// Only user games become Gaming Boost targets.
    /// </summary>
    public sealed record GameListLoad(IReadOnlyList<string> UserGames, IReadOnlyList<string> WindowsGames)
    {
        public IReadOnlyList<string> All => UserGames.Concat(WindowsGames).ToList();
    }

    /// <summary>
    /// Reads the game lists (registry + <c>File.Exists</c>). Pure and thread-safe: the App runs it on a background
    /// thread so paths on a sleeping external drive never freeze the UI.
    /// </summary>
    public static GameListLoad LoadGameLists(AppState state, IRegistryAccess registry, Func<string, bool>? fileExists = null)
    {
        var excluded = new HashSet<string>(state.ExcludedGameExecutablePaths.Select(Clean), StringComparer.OrdinalIgnoreCase);
        var saved = state.GameExecutablePaths.Where(p => !excluded.Contains(Clean(p))).ToList();

        // Older versions saved UserGpuPreferences entries as if the user had added them. Move obvious non-games
        // (browsers, OBS, Blender, launchers…) back to the Windows list so they are not boosted.
        var migrated = new List<string>();
        if (state.GameListSchema < AppState.CurrentGameListSchema)
        {
            migrated = saved.Where(p => ProcessBoostRules.IsKnownNonGameApp(FileNameOf(p))).ToList();
            saved = saved.Except(migrated, StringComparer.OrdinalIgnoreCase).ToList();
        }

        var user = MergeGameExecutables(saved, Array.Empty<string>(), fileExists);
        var fromWindows = GameGpuPreferenceTweak.ReadRegisteredHighPerformanceGames(registry, fileExists)
            .Concat(migrated)
            .Where(p => !excluded.Contains(Clean(p)) && !user.Contains(Clean(p), StringComparer.OrdinalIgnoreCase));
        var windows = MergeGameExecutables(Array.Empty<string>(), fromWindows, fileExists);
        return new GameListLoad(user, windows);
    }

    /// <summary>Puts loaded game lists + exclusions into the options. Cheap; call on any thread.</summary>
    public static void ApplyGameLists(AppState state, TweakOptions options, GameListLoad games)
    {
        options.UserGameExecutablePaths = games.UserGames.ToList();
        options.GameExecutablePaths = games.All.ToList();
        options.ExcludedGameExecutablePaths = state.ExcludedGameExecutablePaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Process names Gaming Boost may raise to High: user-added games only, never known non-game apps.</summary>
    public static IReadOnlyList<string> BoostProcessNames(IEnumerable<string> userGames) =>
        userGames
            .Select(p => ProcessBoostRules.NormalizeName(FileNameOf(p)))
            .Where(n => n.Length > 0 && !ProcessBoostRules.IsKnownNonGameApp(n) && !ProcessBoostRules.IsProtectedProcess(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Loads OS-locked keys and both game lists into the options (synchronous convenience for tests/tools).</summary>
    public static IReadOnlyList<string> ApplyToOptions(
        AppState state,
        TweakOptions options,
        IRegistryAccess registry,
        Func<string, bool>? fileExists = null)
    {
        options.LoadOsLockedKeys(state.OsLockedRegistryKeys);
        var games = LoadGameLists(state, registry, fileExists);
        ApplyGameLists(state, options, games);
        return games.All;
    }

    /// <summary>User clicked "+": the exe is a user game again (and no longer excluded).</summary>
    public static void AddUserGame(TweakOptions options, string path)
    {
        var clean = Clean(path);
        options.ExcludedGameExecutablePaths.RemoveAll(p => string.Equals(Clean(p), clean, StringComparison.OrdinalIgnoreCase));
        if (!options.UserGameExecutablePaths.Contains(clean, StringComparer.OrdinalIgnoreCase))
        {
            options.UserGameExecutablePaths.Add(clean);
        }

        if (!options.GameExecutablePaths.Contains(clean, StringComparer.OrdinalIgnoreCase))
        {
            options.GameExecutablePaths.Add(clean);
        }
    }

    /// <summary>User clicked "×": drop it everywhere and remember the exclusion so it does not come back on restart.</summary>
    public static void RemoveGame(TweakOptions options, string path)
    {
        var clean = Clean(path);
        options.UserGameExecutablePaths.RemoveAll(p => string.Equals(Clean(p), clean, StringComparison.OrdinalIgnoreCase));
        options.GameExecutablePaths.RemoveAll(p => string.Equals(Clean(p), clean, StringComparison.OrdinalIgnoreCase));
        if (!options.ExcludedGameExecutablePaths.Contains(clean, StringComparer.OrdinalIgnoreCase))
        {
            options.ExcludedGameExecutablePaths.Add(clean);
        }
    }

    private static string Clean(string? path) => (path ?? string.Empty).Trim().Trim('"');

    /// <summary>File name of a Windows path; splits on both separators so it behaves the same on every OS.</summary>
    private static string FileNameOf(string? path)
    {
        var clean = Clean(path);
        return clean[(clean.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
    }

    public static IReadOnlyList<string> MergeGameExecutables(
        IEnumerable<string> saved,
        IEnumerable<string> fromRegistry,
        Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        var result = new List<string>();
        foreach (var raw in saved.Concat(fromRegistry))
        {
            var path = raw?.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(path)
                || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                || result.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            bool exists;
            try
            {
                exists = fileExists(path);
            }
            catch
            {
                exists = false;
            }

            if (exists)
            {
                result.Add(path);
            }
        }

        return result;
    }

    /// <summary>Copies the persistable parts of the options (game list, OS-locked keys) into the state.</summary>
    public static void CaptureOptions(AppState state, TweakOptions options)
    {
        // Only user-added games are persisted as games; UserGpuPreferences entries are re-read on start-up.
        state.GameExecutablePaths = options.UserGameExecutablePaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        state.ExcludedGameExecutablePaths = options.ExcludedGameExecutablePaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        state.GameListSchema = AppState.CurrentGameListSchema;
        state.OsLockedRegistryKeys = options.OsLockedRegistryKeys.ToList();
    }

    /// <summary>Records a real optimization run (dry-runs are ignored).</summary>
    public static void RecordApply(
        AppState state,
        RunReport report,
        UserPreset preset,
        IEnumerable<string>? customSelection,
        TweakOptions options,
        DateTime nowUtc)
    {
        if (report.DryRun)
        {
            return;
        }

        // A run that changed nothing (user switched to another, already-optimal preset and just checked) must not
        // overwrite which preset is actually in effect — the app re-opens on LastAppliedPreset.
        var changedSomething = report.Results.Any(r => r.Outcome is TweakOutcome.Applied or TweakOutcome.Reverted);
        if (changedSomething || state.LastAppliedPreset is null)
        {
            state.LastAppliedPreset = preset;
            state.LastAppliedUtc = nowUtc;
            state.LastCustomSelection = preset == UserPreset.Custom && customSelection is not null
                ? customSelection.Distinct(StringComparer.Ordinal).ToList()
                : new List<string>();
        }

        RebootTracker.MarkPending(
            state,
            report.Results.Where(r => r.Outcome is TweakOutcome.Applied or TweakOutcome.Reverted && r.RebootRequired).Select(r => r.TweakId),
            nowUtc);
        CaptureOptions(state, options);
    }

    /// <summary>Records a restore: reverted reboot-bound tweaks need a reboot to be fully undone.</summary>
    /// <summary>
    /// Remembers the power settings after a run that applied (or re-checked) power tweaks, so a later change by another
    /// program can be reported. Runs without power tweaks leave the previous fingerprint alone.
    /// </summary>
    public static void RecordPowerFingerprint(AppState state, IEnumerable<string> appliedTweakIds, PowerFingerprint? fingerprint, bool dryRun)
    {
        if (dryRun || fingerprint is null || !appliedTweakIds.Any(PowerDrift.PowerTweakIds.Contains))
        {
            return;
        }

        state.PowerAfterApply = fingerprint;
    }

    public static void RecordRestore(
        AppState state,
        RunReport report,
        bool backupRemains,
        IReadOnlyList<ITweak> catalog,
        TweakOptions options,
        DateTime nowUtc)
    {
        var revertedNeedingReboot = report.Results
            .Where(r => r.Outcome == TweakOutcome.Reverted && catalog.FirstOrDefault(t => t.Id == r.TweakId)?.RequiresReboot == true)
            .Select(r => r.TweakId)
            .ToList();

        if (!backupRemains)
        {
            state.LastAppliedPreset = null;
            state.LastAppliedUtc = null;
            state.LastCustomSelection.Clear();
            state.PendingRebootTweakIds.Clear();
        }

        // Power settings are back to the user's own: nothing to compare against any more.
        state.PowerAfterApply = null;

        RebootTracker.MarkPending(state, revertedNeedingReboot, nowUtc);
        CaptureOptions(state, options);
    }
}
