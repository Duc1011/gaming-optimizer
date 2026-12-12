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

    /// <summary>
    /// Records an optimize run. Reboot rules (one ladder Siêu mát ↔ Cân bằng ↔ Esports, see <see cref="PresetRules"/>):
    /// <list type="bullet">
    /// <item>A reboot-bound tweak undone by a preset switch never asks for a reboot. If it was already in effect it is
    /// "deferred": original value back, still active until the next restart. If it was applied but still waiting for a
    /// reboot, it never took effect — nothing is pending any more.</item>
    /// <item>A reboot-bound tweak applied while it is still active from before (deferred in this boot session) needs no
    /// reboot. Otherwise applying it asks for one, as before.</item>
    /// </list>
    /// </summary>
    public static void RecordApply(
        AppState state,
        RunReport report,
        UserPreset preset,
        IEnumerable<string>? customSelection,
        TweakOptions options,
        DateTime nowUtc,
        DateTime? bootTimeUtc = null)
    {
        if (report.DryRun)
        {
            return;
        }

        var boot = bootTimeUtc ?? RebootTracker.CurrentBootTimeUtc();
        // A run that changed nothing (user switched to another, already-optimal preset and just checked) must not
        // overwrite which preset is actually in effect — the app re-opens on LastAppliedPreset.
        var changedSomething = report.Results.Any(r => r.Outcome is TweakOutcome.Applied or TweakOutcome.Reverted);
        if (changedSomething || (state.LastAppliedPreset is null && report.Count(TweakOutcome.AlreadyOptimal) > 0))
        {
            state.LastAppliedPreset = preset;
            state.LastAppliedUtc = nowUtc;
            state.LastCustomSelection = preset == UserPreset.Custom && customSelection is not null
                ? customSelection.Distinct(StringComparer.Ordinal).ToList()
                : new List<string>();
        }

        RecordOptimizationReboot(state, report, nowUtc, boot);
        CaptureOptions(state, options);
    }

    /// <summary>Records a one-off tool without changing the optimization preset or Custom selection.</summary>
    public static void RecordQuickApply(AppState state, RunReport report, TweakOptions options, DateTime nowUtc, DateTime? bootTimeUtc = null)
    {
        if (report.DryRun)
        {
            return;
        }

        RecordOptimizationReboot(state, report, nowUtc, bootTimeUtc ?? RebootTracker.CurrentBootTimeUtc());
        CaptureOptions(state, options);
    }

    private static void RecordOptimizationReboot(AppState state, RunReport report, DateTime nowUtc, DateTime boot)
    {
        RebootTracker.Evaluate(state, boot, out _);
        foreach (var id in report.Results.Where(r => r.Outcome == TweakOutcome.Reverted && r.RebootRequired).Select(r => r.TweakId))
        {
            if (RebootTracker.IsApplyPending(state, id))
            {
                RebootTracker.Unmark(state, id); // applied, never took effect, now back to original: nothing to wait for
            }
            else if (!RebootTracker.IsRestorePending(state, id) && !state.DeferredRevertTweakIds.Contains(id, StringComparer.Ordinal))
            {
                state.DeferredRevertTweakIds.Add(id);
                state.DeferredRevertBootUtc = boot;
                state.DeferredRevertSinceUtc = nowUtc;
            }
        }

        var needReboot = new List<string>();
        foreach (var id in report.Results.Where(r => r.Outcome == TweakOutcome.Applied && r.RebootRequired).Select(r => r.TweakId))
        {
            var wasDeferred = state.DeferredRevertTweakIds.Remove(id);
            if (wasDeferred || RebootTracker.IsRestorePending(state, id))
            {
                RebootTracker.Unmark(state, id);
                continue; // still in effect from before the undo: the running system already has it
            }

            needReboot.Add(id);
        }

        if (state.DeferredRevertTweakIds.Count == 0)
        {
            state.DeferredRevertBootUtc = null;
            state.DeferredRevertSinceUtc = null;
        }

        RebootTracker.MarkPending(state, needReboot, nowUtc);
    }

    /// <summary>
    /// One-time repair for state written by older builds, which asked for a reboot after a preset switch undid a
    /// reboot-bound item (e.g. Esports → Siêu mát: "Cần khởi động lại… Timer Resolution"). Such an item is no longer applied
    /// (not in the backup) while a ladder preset is still in effect: move it to the deferred list. Returns true when changed.
    /// </summary>
    public static bool HealPresetSwitchRebootFlags(AppState state, IEnumerable<string> backedUpTweakIds, DateTime bootTimeUtc)
    {
        if (state.SchemaVersion >= AppState.CurrentSchemaVersion)
        {
            return false;
        }

        state.SchemaVersion = AppState.CurrentSchemaVersion;
        if (state.PendingRebootSinceUtc is not { } since
            || RebootTracker.HasRebootedSince(since, bootTimeUtc))
        {
            return false;
        }

        var applied = backedUpTweakIds.ToHashSet(StringComparer.Ordinal);
        var undone = state.PendingRebootTweakIds.Where(id => !applied.Contains(id)).ToList();
        if (state.LastAppliedPreset is not { } preset || !PresetRules.Ladder.Contains(preset)
            || state.LastAppliedUtc is { } appliedAt && since > appliedAt)
        {
            // An explicit restore either cleared the last preset or happened later than the most recent ladder apply.
            state.PendingRestoreRebootTweakIds = undone;
            return false;
        }

        if (undone.Count == 0)
        {
            return false;
        }

        foreach (var id in undone)
        {
            RebootTracker.Unmark(state, id);
            if (!state.DeferredRevertTweakIds.Contains(id, StringComparer.Ordinal))
            {
                state.DeferredRevertTweakIds.Add(id);
            }
        }

        state.DeferredRevertBootUtc = bootTimeUtc;
        state.DeferredRevertSinceUtc = since;
        return true;
    }

    /// <summary>
    /// Keeps <see cref="AppState.PowerAfterApply"/> in step with what this app itself did to the power settings, so
    /// only a change made by another program is reported as drift:
    /// - the run planned a power tweak, or undid one (preset switch, e.g. Siêu mát → Cân bằng) → record the new state;
    /// - after the run no power tweak is managed (none planned, none left in the backup) → forget it, even when this run
    ///   undid nothing (a stale record from an older build is cleared by the next optimize);
    /// - otherwise (the run did not touch the power settings) → keep the previous record.
    /// </summary>
    public static void RecordPowerFingerprint(
        AppState state,
        IEnumerable<string> plannedTweakIds,
        IEnumerable<string> revertedTweakIds,
        IEnumerable<string> backedUpTweakIds,
        PowerFingerprint? fingerprint,
        bool dryRun)
    {
        if (dryRun)
        {
            return;
        }

        var planned = plannedTweakIds.Any(PowerDrift.PowerTweakIds.Contains);
        var reverted = revertedTweakIds.Any(PowerDrift.PowerTweakIds.Contains);
        var stillManaged = planned || backedUpTweakIds.Any(PowerDrift.PowerTweakIds.Contains);

        if (!stillManaged)
        {
            // Nothing of ours lives in the power settings any more (also heals a stale record left by older builds).
            state.PowerAfterApply = null;
            return;
        }

        if ((planned || reverted) && fingerprint is not null)
        {
            state.PowerAfterApply = fingerprint;
        }
    }

    /// <summary>
    /// Records a restore: reverted reboot-bound tweaks need a reboot to be fully undone — and so do items a preset switch
    /// undid earlier in this boot session (still active until a restart).
    /// </summary>
    public static void RecordRestore(
        AppState state,
        RunReport report,
        bool backupRemains,
        IReadOnlyList<ITweak> catalog,
        TweakOptions options,
        DateTime nowUtc,
        DateTime? bootTimeUtc = null)
    {
        if (report.DryRun)
        {
            return;
        }

        RebootTracker.Evaluate(state, bootTimeUtc ?? RebootTracker.CurrentBootTimeUtc(), out _);
        var revertedNeedingReboot = state.DeferredRevertTweakIds.ToHashSet(StringComparer.Ordinal);
        state.DeferredRevertTweakIds.Clear();
        state.DeferredRevertBootUtc = null;
        state.DeferredRevertSinceUtc = null;

        foreach (var result in report.Results.Where(r => r.Outcome == TweakOutcome.Reverted))
        {
            var id = result.TweakId;
            if (!result.RebootRequired && catalog.FirstOrDefault(t => t.Id == id)?.RequiresReboot != true)
            {
                continue;
            }

            if (RebootTracker.IsApplyPending(state, id))
            {
                RebootTracker.Unmark(state, id);
            }
            else
            {
                revertedNeedingReboot.Add(id);
            }
        }

        if (!backupRemains)
        {
            state.LastAppliedPreset = null;
            state.LastAppliedUtc = null;
            state.LastCustomSelection.Clear();
            foreach (var id in state.PendingRebootTweakIds.Where(id => RebootTracker.IsApplyPending(state, id)).ToList())
            {
                RebootTracker.Unmark(state, id);
            }

            state.PowerAfterApply = null;
        }

        RebootTracker.MarkPending(state, revertedNeedingReboot, nowUtc, restoring: true);
        CaptureOptions(state, options);
    }
}
