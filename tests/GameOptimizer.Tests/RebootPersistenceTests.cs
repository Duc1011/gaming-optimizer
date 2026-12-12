using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;
using GameOptimizer.Diagnostics;
using GameOptimizer.Tweaks.Cpu;
using GameOptimizer.Tweaks.Gpu;
using GameOptimizer.Tweaks.SystemOps;

namespace GameOptimizer.Tests;

/// <summary>
/// "Optimize → reboot → reopen app" scenarios: the state must stay "Đã tối ưu" with fresh tweak instances,
/// state.json must round-trip, the reboot flag must clear after a real reboot, and X/Y must follow the preset.
/// </summary>
public sealed class RebootPersistenceTests
{
    private static TweakContext Ctx(TestEnvironment env, TweakOptions options, UserPreset preset = UserPreset.Balanced) =>
        new(env.Profile, env.Services, preset, options, env.Log);

    /// <summary>Simulates "app closed, PC rebooted, app reopened": options are rebuilt from state.json only.</summary>
    private static TweakOptions ReopenOptions(TestEnvironment env, TweakOptions before)
    {
        var store = new JsonAppStateStore(Path.Combine(env.WorkDir, "state.json"));
        var state = new AppState();
        AppStateRecorder.CaptureOptions(state, before);
        store.Save(state);

        var reloaded = store.Load();
        var fresh = new TweakOptions
        {
            TempRootsOverride = before.TempRootsOverride,
            ShaderRootsOverride = before.ShaderRootsOverride,
        };
        AppStateRecorder.ApplyToOptions(reloaded, fresh, env.Registry, _ => true);
        return fresh;
    }

    // ------------------------------------------------------------------ 1. sys.bgbloat after reboot

    [Test]
    public void BackgroundBloat_DshWriteLocked_NewInstanceAfterReboot_StaysOptimal()
    {
        using var env = new TestEnvironment();
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);

        var session1 = new BackgroundBloatTweak();
        var ctx1 = Ctx(env, env.Options);
        Assert.Equal(TweakOutcome.Applied, session1.Apply(ctx1, false).Outcome, "writable keys applied, Dsh skipped");
        Assert.True(env.Options.IsOsLocked(BackgroundBloatTweak.DshDisplay), "Dsh remembered as OS-locked");
        Assert.True(session1.GetCurrentState(ctx1).IsOptimal, "optimal right after apply");

        // Reboot: brand-new tweak instance + options rebuilt from state.json.
        var reopened = ReopenOptions(env, env.Options);
        var session2 = new BackgroundBloatTweak();
        var ctx2 = Ctx(env, reopened);
        var state = session2.GetCurrentState(ctx2);
        Assert.True(state.IsOptimal, "still optimal after reboot: " + state.Summary);
        Assert.True(session2.Verify(ctx2), "Verify() still true after reboot");
        Assert.True(state.Summary.Contains("TaskbarDa", StringComparison.Ordinal), "explains Widgets are off via TaskbarDa");
    }

    [Test]
    public void BackgroundBloat_DshMissing_TaskbarDaZero_IsOptimalEvenWithoutPersistedLock()
    {
        using var env = new TestEnvironment();
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
        new BackgroundBloatTweak().Apply(Ctx(env, env.Options), false);

        // Even if state.json was lost: Dsh is best-effort, TaskbarDa = 0 is what disables Widgets.
        var ctx = Ctx(env, new TweakOptions());
        Assert.True(env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.DshPolicy, RegistryPaths.AllowNewsAndInterests) is null, "Dsh really absent");
        Assert.True(new BackgroundBloatTweak().GetCurrentState(ctx).IsOptimal, "Dsh not required for IsOptimal");
        Assert.True(new BackgroundBloatTweak().Verify(ctx), "Dsh not required for Verify");
    }

    [Test]
    public void BackgroundBloat_TaskbarDaBackOn_DoesNotBlockOptimal_ButIsReported()
    {
        // TaskbarDa is UCPD-protected on current Windows 11 (only Settings may change it), so it is best-effort:
        // it must never make the tweak flip to "not optimal", but the state text must say Widgets are on.
        using var env = new TestEnvironment();
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
        new BackgroundBloatTweak().Apply(Ctx(env, env.Options), false);
        env.Registry.Seed(RegHive.CurrentUser, BackgroundBloatTweak.ExplorerAdvancedKey, BackgroundBloatTweak.TaskbarDaValue, RegValue.DWord(1));

        var state = new BackgroundBloatTweak().GetCurrentState(Ctx(env, env.Options));
        Assert.True(state.IsOptimal, "best-effort Widgets switch does not decide optimal");
        Assert.True(state.Summary.Contains("Widgets chưa tắt", StringComparison.Ordinal), "state tells the truth: " + state.Summary);
    }

    [Test]
    public void GameDvrPolicy_WriteLocked_IsBestEffort_TweakStillOptimal()
    {
        using var env = new TestEnvironment();
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.GameDvrPolicy);
        var tweak = new GameDvrTweak();
        var ctx = Ctx(env, env.Options);

        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, false).Outcome, "user-level keys applied despite locked policy");
        var reopened = ReopenOptions(env, env.Options);
        Assert.True(new GameDvrTweak().GetCurrentState(Ctx(env, reopened)).IsOptimal, "optimal after reboot");
        Assert.True(new GameDvrTweak().Verify(Ctx(env, reopened)), "verify after reboot");
    }

    // ------------------------------------------------------------------ other reboot-prone tweaks

    [Test]
    public void NvidiaShaderCache_FreeSpaceChangesAfterReboot_StaysOptimal()
    {
        var origProbe = GpuShaderCacheTweak.FreeDiskGbProbe;
        try
        {
            using var env = new TestEnvironment();
            GpuShaderCacheTweak.FreeDiskGbProbe = () => 60.0; // applied as Unlimited
            Assert.Equal(TweakOutcome.Applied, new GpuShaderCacheTweak().Apply(Ctx(env, env.Options), false).Outcome);

            GpuShaderCacheTweak.FreeDiskGbProbe = () => 20.0; // after reboot: pagefile/hiberfil grew
            Assert.True(new GpuShaderCacheTweak().GetCurrentState(Ctx(env, env.Options)).IsOptimal, "Unlimited still optimal with 20 GB free");
            Assert.Equal(TweakOutcome.AlreadyOptimal, new GpuShaderCacheTweak().Apply(Ctx(env, env.Options), false).Outcome, "no flip-flop rewrite");

            env.NvApi.SetBaseProfileDword(NvApiConstants.ShaderDiskCacheMaxSizeId, NvApiConstants.ShaderCache10Gb);
            GpuShaderCacheTweak.FreeDiskGbProbe = () => 80.0;
            Assert.True(new GpuShaderCacheTweak().GetCurrentState(Ctx(env, env.Options)).IsOptimal, "10 GB still optimal with 80 GB free");
        }
        finally
        {
            GpuShaderCacheTweak.FreeDiskGbProbe = origProbe;
        }
    }

    [Test]
    public void HagsOff_AfterTheRebootThatDisabledHags_StaysSupportedAndOptimal()
    {
        var afterReboot = Profiles.Desktop(gpu: Profiles.Rtx3060Ti_8Gb, currentHagsEnabled: false);
        using var env = new TestEnvironment(afterReboot);
        env.Registry.Seed(RegHive.LocalMachine, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode, RegValue.DWord(1));

        var item = TweakOrchestrator.BuildPlan(TweakCatalog.CreateDefault(), afterReboot, UserPreset.Custom, new[] { HagsOffTweak.TweakId })
            .Single(p => p.Tweak.Id == HagsOffTweak.TweakId);
        Assert.True(item.Supported && item.Selected, "still available in Custom after reboot: " + item.Reason);
        Assert.True(new HagsOffTweak().GetCurrentState(Ctx(env, env.Options, UserPreset.Custom)).IsOptimal, "HAGS off is configured");
    }

    [Test]
    public void FullBalancedRun_ThenSimulatedReboot_AllItemsStillOptimal()
    {
        using var env = new TestEnvironment();
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.GameDvrPolicy);

        var report = env.Run(UserPreset.Balanced, dryRun: false);
        Assert.Equal(0, report.Count(TweakOutcome.Failed), "no failures: " + string.Join(" | ", report.Results.Where(r => r.Outcome == TweakOutcome.Failed).Select(r => r.TweakId + ":" + r.Message)));

        // Reopen: new catalog instances, options only from state.json.
        var reopened = ReopenOptions(env, env.Options);
        var plan = TweakOrchestrator.BuildPlan(TweakCatalog.CreateDefault(), env.Profile, UserPreset.Balanced);
        var ctx = Ctx(env, reopened);
        var notOptimal = plan.Where(p => p.Selected && !p.Tweak.IsStateless && !p.Tweak.GetCurrentState(ctx).IsOptimal).Select(p => p.Tweak.Id).ToList();
        Assert.True(notOptimal.Count == 0, "not optimal after reboot: " + string.Join(", ", notOptimal));
    }

    // ------------------------------------------------------------------ 2. state.json

    [Test]
    public void AppState_RoundTrips_AllFields()
    {
        using var env = new TestEnvironment();
        var store = new JsonAppStateStore(Path.Combine(env.WorkDir, "state.json"));
        var pending = new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);
        store.Save(new AppState
        {
            GameExecutablePaths = { @"D:\Games\WWM\wwm.exe" },
            LastAppliedPreset = UserPreset.Competitive,
            LastAppliedUtc = pending,
            LastCustomSelection = { "gpu.msi" },
            PendingRebootSinceUtc = pending,
            PendingRebootTweakIds = { "gpu.hags.off" },
            AutoStartGamingBoost = true,
            OsLockedRegistryKeys = { BackgroundBloatTweak.DshDisplay },
        });

        var back = store.Load();
        Assert.Equal(@"D:\Games\WWM\wwm.exe", back.GameExecutablePaths.Single());
        Assert.Equal(UserPreset.Competitive, back.LastAppliedPreset);
        Assert.Equal(pending, back.LastAppliedUtc);
        Assert.Equal("gpu.msi", back.LastCustomSelection.Single());
        Assert.Equal(pending, back.PendingRebootSinceUtc);
        Assert.Equal("gpu.hags.off", back.PendingRebootTweakIds.Single());
        Assert.True(back.AutoStartGamingBoost, "auto-start persisted");
        Assert.Equal(BackgroundBloatTweak.DshDisplay, back.OsLockedRegistryKeys.Single());
    }

    [Test]
    public void AppState_CorruptOrMissingFile_YieldsDefaults_AndKeepsCorruptCopy()
    {
        using var env = new TestEnvironment();
        var path = Path.Combine(env.WorkDir, "state.json");
        var store = new JsonAppStateStore(path);
        Assert.True(store.Load().LastAppliedPreset is null, "missing file → defaults");

        File.WriteAllText(path, "{ not json");
        var state = store.Load();
        Assert.True(state.GameExecutablePaths.Count == 0 && !state.AutoStartGamingBoost, "corrupt file → defaults");
        Assert.True(Directory.GetFiles(env.WorkDir, "state.json.corrupt-*").Length == 1, "corrupt copy kept for inspection");
    }

    [Test]
    public void GameList_ReloadsSavedExes_PlusUserGpuPreferences_OnlyExistingFiles()
    {
        using var env = new TestEnvironment();
        const string wwm = @"D:\Games\WWM\wwm.exe";
        const string fromWindows = @"C:\Games\Valorant\VALORANT-Win64-Shipping.exe";
        const string deleted = @"E:\Old\gone.exe";
        const string powerSaving = @"C:\Apps\browser.exe";
        env.Registry.Seed(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, fromWindows, RegValue.Text("GpuPreference=2;"));
        env.Registry.Seed(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, deleted, RegValue.Text("GpuPreference=2;"));
        env.Registry.Seed(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, powerSaving, RegValue.Text("GpuPreference=1;"));
        env.Registry.Seed(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, RegistryPaths.DirectXUserGlobalSettings, RegValue.Text("SwapEffectUpgradeEnable=1;"));

        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { wwm, fromWindows, powerSaving };
        var state = new AppState { GameExecutablePaths = { wwm, deleted } };
        var options = new TweakOptions();
        var games = AppStateRecorder.ApplyToOptions(state, options, env.Registry, existing.Contains);

        Assert.Equal($"{wwm}|{fromWindows}", string.Join("|", games));
        Assert.Equal(2, options.GameExecutablePaths.Count);
    }

    [Test]
    public void RecordApply_And_RebootTracker_ClearPendingOnlyAfterRealReboot()
    {
        var applyTime = new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);
        var state = new AppState();
        var report = new RunReport();
        report.Results.Add(new TweakResult("gpu.hags.off", TweakOutcome.Applied, "ok", rebootRequired: true));
        report.Results.Add(new TweakResult("mem.mmcss", TweakOutcome.Applied, "ok"));
        report.Results.Add(new TweakResult("cpu.globaltimer", TweakOutcome.AlreadyOptimal, "ok"));

        AppStateRecorder.RecordApply(state, report, UserPreset.Competitive, null, new TweakOptions(), applyTime);
        Assert.Equal(UserPreset.Competitive, state.LastAppliedPreset);
        Assert.Equal(applyTime, state.LastAppliedUtc);
        Assert.Equal("gpu.hags.off", string.Join(",", state.PendingRebootTweakIds));

        // Same boot (booted an hour before applying): still pending.
        var sameBoot = applyTime.AddHours(-1);
        Assert.Equal(RebootStatus.Pending, RebootTracker.Evaluate(state, sameBoot, out var changed1));
        Assert.False(changed1, "nothing to save while pending");

        // Rebooted after applying: completed, flags cleared, notice remembered for this boot session.
        var newBoot = applyTime.AddMinutes(30);
        Assert.Equal(RebootStatus.Completed, RebootTracker.Evaluate(state, newBoot, out var changed2));
        Assert.True(changed2 && state.PendingRebootSinceUtc is null && state.PendingRebootTweakIds.Count == 0, "pending cleared");

        // Reopening the app in the same boot keeps showing "applied after reboot"; the next boot hides it.
        Assert.Equal(RebootStatus.Completed, RebootTracker.Evaluate(state, newBoot.AddSeconds(3), out _));
        Assert.Equal(RebootStatus.None, RebootTracker.Evaluate(state, newBoot.AddDays(1), out var changed3));
        Assert.True(changed3 && state.RebootCompletedBootUtc is null, "notice cleared on later boot");

        // Dry runs are never recorded.
        var dry = new RunReport { DryRun = true };
        AppStateRecorder.RecordApply(state, dry, UserPreset.Balanced, null, new TweakOptions(), applyTime.AddDays(2));
        Assert.Equal(UserPreset.Competitive, state.LastAppliedPreset);
    }

    [Test]
    public void RebootTracker_BootTimeFromTickCount()
    {
        var now = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(now.AddHours(-2), RebootTracker.CurrentBootTimeUtc(now, (long)TimeSpan.FromHours(2).TotalMilliseconds));
        Assert.True(RebootTracker.HasRebootedSince(now.AddHours(-3), now.AddHours(-2)), "boot after apply = rebooted");
        Assert.False(RebootTracker.HasRebootedSince(now.AddHours(-1), now.AddHours(-2)), "boot before apply = not rebooted");
    }

    [Test]
    public void RecordRestore_WithoutRemainingBackup_ClearsLastApplied()
    {
        var state = new AppState { LastAppliedPreset = UserPreset.Balanced, LastAppliedUtc = DateTime.UtcNow, PendingRebootTweakIds = { "x" } };
        var report = new RunReport { IsRestore = true };
        report.Results.Add(new TweakResult(HagsOffTweak.TweakId, TweakOutcome.Reverted, "ok"));
        AppStateRecorder.RecordRestore(state, report, backupRemains: false, TweakCatalog.CreateDefault(), new TweakOptions(), DateTime.UtcNow);

        Assert.True(state.LastAppliedPreset is null && state.LastAppliedUtc is null, "last applied cleared");
        Assert.Equal(HagsOffTweak.TweakId, state.PendingRebootTweakIds.Single(), "undoing HAGS needs a reboot too");
    }

    [Test]
    public void Restore_BeforeTheFirstReboot_CancelsPendingApplies()
    {
        using var env = new TestEnvironment();
        var state = new AppState { SchemaVersion = AppState.CurrentSchemaVersion };
        var boot = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        var applied = env.Run(UserPreset.Competitive, dryRun: false);
        AppStateRecorder.RecordApply(state, applied, UserPreset.Competitive, null, env.Options, boot.AddMinutes(10), boot);
        Assert.True(RebootTracker.IsApplyPending(state, GlobalTimerResolutionTweak.TweakId));

        var restored = env.Orchestrator.Restore(env.Profile, options: env.Options);
        AppStateRecorder.RecordRestore(state, restored, env.Orchestrator.Backup.HasBackup, env.Catalog, env.Options, boot.AddMinutes(20), boot);
        Assert.Equal(RebootStatus.None, RebootTracker.Evaluate(state, boot, out _));
        Assert.Equal(0, state.PendingRestoreRebootTweakIds.Count);
    }

    [Test]
    public void Restore_ReapplyAndDowngradeInSameBoot_TracksStillActiveTimer()
    {
        using var env = new TestEnvironment();
        const string timer = GlobalTimerResolutionTweak.TweakId;
        var afterBoot = new DateTime(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc);
        var state = new AppState { SchemaVersion = AppState.CurrentSchemaVersion };
        var first = env.Run(UserPreset.Competitive, dryRun: false);
        AppStateRecorder.RecordApply(state, first, UserPreset.Competitive, null, env.Options, afterBoot.AddMinutes(-20), afterBoot.AddHours(-1));

        var firstRestore = env.Orchestrator.Restore(env.Profile, options: env.Options);
        AppStateRecorder.RecordRestore(state, firstRestore, env.Orchestrator.Backup.HasBackup, env.Catalog, env.Options, afterBoot.AddMinutes(5), afterBoot);
        Assert.True(RebootTracker.IsRestorePending(state, timer), "after reboot, the timer is still active until the restore is completed");
        state = JsonAppStateStore.Deserialize(JsonAppStateStore.Serialize(state));
        Assert.False(AppStateRecorder.HealPresetSwitchRebootFlags(state, Array.Empty<string>(), afterBoot));

        AppStateRecorder.RecordApply(state, env.Run(UserPreset.Competitive, dryRun: false), UserPreset.Competitive, null, env.Options, afterBoot.AddMinutes(10), afterBoot);
        Assert.False(state.PendingRebootTweakIds.Contains(timer), "the timer was already active in this boot");

        AppStateRecorder.RecordApply(state, env.Run(UserPreset.Balanced, dryRun: false), UserPreset.Balanced, null, env.Options, afterBoot.AddMinutes(15), afterBoot);
        Assert.True(state.DeferredRevertTweakIds.Contains(timer));
        Assert.False(state.PendingRebootTweakIds.Contains(timer), "a preset downgrade does not ask for a reboot");

        var finalRestore = env.Orchestrator.Restore(env.Profile, options: env.Options);
        AppStateRecorder.RecordRestore(state, finalRestore, env.Orchestrator.Backup.HasBackup, env.Catalog, env.Options, afterBoot.AddMinutes(20), afterBoot);
        Assert.True(RebootTracker.IsRestorePending(state, timer), "full restore asks for a reboot for the still-active timer");
        AppStateRecorder.RecordRestore(state, new RunReport { IsRestore = true }, backupRemains: false, env.Catalog, env.Options, afterBoot.AddMinutes(25), afterBoot);
        Assert.True(RebootTracker.IsRestorePending(state, timer), "a repeated restore must not erase the pending reboot");
        Assert.Equal(RebootStatus.Completed, RebootTracker.Evaluate(state, afterBoot.AddHours(1), out _));
        Assert.False(RebootTracker.IsRestorePending(state, timer));
    }

    [Test]
    public void LegacyFullRestorePending_StaysAnUndoAfterMigration()
    {
        var state = JsonAppStateStore.Deserialize("""
            {"SchemaVersion":1,"PendingRebootSinceUtc":"2026-01-01T09:00:00Z","PendingRebootTweakIds":["cpu.globaltimer"]}
            """);
        var boot = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        Assert.False(AppStateRecorder.HealPresetSwitchRebootFlags(state, Array.Empty<string>(), boot));
        Assert.Equal(AppState.CurrentSchemaVersion, state.SchemaVersion);
        Assert.True(RebootTracker.IsRestorePending(state, GlobalTimerResolutionTweak.TweakId));
        Assert.False(RebootTracker.IsApplyPending(state, GlobalTimerResolutionTweak.TweakId));
    }

    [Test]
    public void LegacyPartialRestorePending_StaysVisibleWithPresetStillSet()
    {
        var boot = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        var state = new AppState
        {
            LastAppliedPreset = UserPreset.Competitive,
            LastAppliedUtc = boot.AddMinutes(5),
            PendingRebootSinceUtc = boot.AddMinutes(10),
            PendingRebootTweakIds = { GlobalTimerResolutionTweak.TweakId },
        };

        Assert.False(AppStateRecorder.HealPresetSwitchRebootFlags(state, new[] { "unrestored" }, boot));
        Assert.True(RebootTracker.IsRestorePending(state, GlobalTimerResolutionTweak.TweakId));
        Assert.Equal(RebootStatus.Pending, RebootTracker.Evaluate(state, boot, out _));
    }

    [Test]
    public void DeferredRevert_ExpiresWhenARestartOccursWithinTwoMinutes()
    {
        var boot = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        var state = new AppState();
        var report = new RunReport();
        report.Results.Add(new TweakResult(GlobalTimerResolutionTweak.TweakId, TweakOutcome.Reverted, "ok", rebootRequired: true));
        AppStateRecorder.RecordApply(state, report, UserPreset.Balanced, null, new TweakOptions(), boot.AddSeconds(30), boot);
        Assert.Equal(1, state.DeferredRevertTweakIds.Count);

        RebootTracker.Evaluate(state, boot.AddMinutes(1), out _);
        Assert.Equal(0, state.DeferredRevertTweakIds.Count);
    }

    [Test]
    public void QuickApply_RecordsRebootWithoutChangingTheLastPreset()
    {
        var boot = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        var state = new AppState { LastAppliedPreset = UserPreset.Cool, LastAppliedUtc = boot.AddMinutes(5) };
        var report = new RunReport();
        report.Results.Add(new TweakResult(GlobalTimerResolutionTweak.TweakId, TweakOutcome.Applied, "ok", rebootRequired: true));
        AppStateRecorder.RecordQuickApply(state, report, new TweakOptions(), boot.AddMinutes(15), boot);
        Assert.True(RebootTracker.IsApplyPending(state, GlobalTimerResolutionTweak.TweakId));
        Assert.Equal<UserPreset?>(UserPreset.Cool, state.LastAppliedPreset);
        Assert.Equal<DateTime?>(boot.AddMinutes(5), state.LastAppliedUtc);
    }

    // ------------------------------------------------------------------ 3. X/Y counter per preset

    [Test]
    public void PresetProgress_CountsSelectedConfigItems_AndPendingSeparately()
    {
        var profile = Profiles.Desktop(gpu: Profiles.Rtx3060Ti_8Gb);
        var catalog = TweakCatalog.CreateDefault();
        var balanced = TweakOrchestrator.BuildPlan(catalog, profile, UserPreset.Balanced);
        var esports = TweakOrchestrator.BuildPlan(catalog, profile, UserPreset.Competitive);

        int ConfigCount(IReadOnlyList<TweakPlanItem> plan) => plan.Count(p => p.Selected && !p.Tweak.IsStateless);
        var balancedIds = balanced.Where(p => p.Selected && !p.Tweak.IsStateless).Select(p => p.Tweak.Id).ToHashSet();

        // All Balanced items optimal; Esports extras not yet applied.
        var p1 = PresetProgress.Compute(balanced, balancedIds.Contains);
        Assert.Equal(ConfigCount(balanced), p1.Total, "Y = config items of Balanced");
        Assert.True(p1.IsComplete && p1.Pending == 0, "Balanced complete");
        Assert.Equal($"Tất cả {p1.Total} mục đã tối ưu · 0 mục cần chạy", p1.Summary);
        Assert.Equal($"Đã tối ưu ({p1.Total}/{p1.Total})", p1.StatusText);

        var p2 = PresetProgress.Compute(esports, balancedIds.Contains);
        Assert.Equal(ConfigCount(esports), p2.Total, "Y follows the selected preset");
        Assert.Equal(p2.Total - balancedIds.Count, p2.Pending, "only non-optimal items count as 'cần chạy'");
        Assert.False(p2.IsComplete, "Esports not complete");
        var rebootPending = esports.Count(p => p.Selected && !p.Tweak.IsStateless && p.Tweak.RequiresReboot && !balancedIds.Contains(p.Tweak.Id));
        Assert.Equal(rebootPending, p2.PendingNeedingReboot, "reboot count only for items still to run");
        Assert.True(p2.Summary.StartsWith($"{balancedIds.Count}/{p2.Total} đã tối ưu · {p2.Pending} mục cần chạy", StringComparison.Ordinal), p2.Summary);
        Assert.True(p2.CleanupTasks > 0 && p2.Total + p2.CleanupTasks == esports.Count(p => p.Selected), "stateless cleanup tasks not counted in X/Y");

        // Fully optimized Esports: nothing to run, reboot-bound items awaiting a reboot are shown as such.
        var p3 = PresetProgress.Compute(esports, _ => true, id => id == GlobalTimerResolutionTweak.TweakId);
        Assert.True(p3.IsComplete && p3.PendingNeedingReboot == 0, "complete");
        Assert.True(p3.Summary.StartsWith($"Tất cả {p3.Total} mục đã tối ưu · 0 mục cần chạy", StringComparison.Ordinal), p3.Summary);
        Assert.Equal(1, p3.AwaitingReboot);
    }

    [Test]
    public void SnapshotRecount_MatchesSelectedPreset_AndTimerRowExplainsBoost()
    {
        var profile = Profiles.Desktop();
        var catalog = TweakCatalog.CreateDefault();
        var balanced = TweakOrchestrator.BuildPlan(catalog, profile, UserPreset.Balanced);
        var esports = TweakOrchestrator.BuildPlan(catalog, profile, UserPreset.Competitive);
        var states = esports.Where(p => p.Supported && !p.Tweak.IsStateless)
            .ToDictionary(p => p.Tweak.Id, p => balanced.Any(b => b.Selected && b.Tweak.Id == p.Tweak.Id));

        var snap = new DiagnosticSnapshot { TweakOptimal = states, TimerResolutionMs = 1.0 };
        var b = DiagnosticComparer.Recount(snap, balanced);
        var e = DiagnosticComparer.Recount(snap, esports);
        Assert.Equal(b.ApplicableCount, b.OptimizedCount, "Balanced X == Y");
        Assert.True(e.ApplicableCount > e.OptimizedCount, "Esports X < Y");
        Assert.Equal(PresetProgress.FromSnapshot(snap, esports).Total, e.ApplicableCount, "same source as the status chip");

        Assert.Equal("1 ms", DiagnosticComparer.FormatTimer(snap));
        Assert.Equal("0.5 ms", DiagnosticComparer.FormatTimer(snap with { TimerResolutionMs = 0.5, BoostActive = true }));
        var row = DiagnosticComparer.Compare(snap, snap with { TimerResolutionMs = 0.5, BoostActive = true }).Single(r => r.Key == "timer");
        Assert.Equal("0.5 ms", row.AfterText);
    }

    [Test]
    public async Task Diagnostics_ChipCount_EqualsPresetProgress_AfterReboot()
    {
        using var env = new TestEnvironment();
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
        env.Run(UserPreset.Balanced, dryRun: false);

        var reopened = ReopenOptions(env, env.Options);
        var plan = TweakOrchestrator.BuildPlan(TweakCatalog.CreateDefault(), env.Profile, UserPreset.Balanced);
        var diag = new DiagnosticService(env.Services, env.Log);
        var snap = await diag.CaptureAsync(env.Profile, plan, UserPreset.Balanced, reopened);

        Assert.True(snap.ApplicableCount > 0, "has items");
        Assert.Equal(snap.ApplicableCount, snap.OptimizedCount, $"after reboot: {snap.OptimizedCount}/{snap.ApplicableCount}");
        var progress = PresetProgress.FromSnapshot(snap, plan);
        Assert.Equal(snap.ApplicableCount, progress.Total);
        Assert.Equal(snap.OptimizedCount, progress.Optimized);
    }
}
