using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Localization;
using GameOptimizer.Core.Models;
using GameOptimizer.Diagnostics;
using GameOptimizer.Tweaks.Gpu;
using GameOptimizer.Tweaks.SystemOps;

namespace GameOptimizer.Tests;

/// <summary>
/// Checks for the changes made after comparing with WinUtil (Chris Titus), Win11Debloat (Raphire) and Atlas OS:
/// local Group Policy fallback for OS-protected policy values, UCPD-protected TaskbarDa as best-effort, visual-effects
/// values both tools agree on, backup top-up for new targets, and user-facing texts that match published benchmarks.
/// </summary>
public sealed class PolicyFallbackTests
{
    private static TweakContext Ctx(TestEnvironment env, TweakOptions? options = null) =>
        new(env.Profile, env.Services, UserPreset.Balanced, options ?? env.Options, env.Log);

    private static RegValue? Dsh(TestEnvironment env) =>
        env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.DshPolicy, RegistryPaths.AllowNewsAndInterests);

    // ------------------------------------------------------------------ local Group Policy fallback

    [Test]
    public void Dsh_DirectWriteDenied_GpoAvailable_AppliedThroughPolicy_AndRestoredThroughPolicy()
    {
        using var env = new TestEnvironment();
        env.MachinePolicy.IsAvailable = true;
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
        var before = env.Registry.Dump();

        var tweak = new BackgroundBloatTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;
        var res = tweak.Apply(ctx, false);

        Assert.Equal(TweakOutcome.Applied, res.Outcome, res.Message);
        Assert.Equal(0L, Dsh(env)?.AsNumber, "policy landed through gpupdate");
        Assert.Equal(1, env.MachinePolicy.Refreshes, "one gpupdate");
        Assert.False(env.Options.IsOsLocked(BackgroundBloatTweak.DshDisplay), "not reported as locked any more");
        Assert.True(env.Options.IsOsLocked(MachinePolicyPaths.PolicyAppliedMarker(BackgroundBloatTweak.DshDisplay)), "remembers GPO route");
        Assert.Contains(res.Changes, c => c.Target.Contains("Local Group Policy", StringComparison.Ordinal), "change list says GPO");
        Assert.Equal("Đã tối ưu", tweak.GetCurrentState(ctx).Summary, "Widgets fully off → no caveat");

        var rev = tweak.Revert(ctx, snap);
        Assert.Equal(TweakOutcome.Reverted, rev.Outcome, rev.Message);
        Assert.Equal(0, env.MachinePolicy.Gpo.Count, "GPO entry removed (Not configured)");
        Assert.True(Dsh(env) is null, "registry value removed by the policy engine");
        Assert.Equal(before, env.Registry.Dump(), "exact initial registry state");
        Assert.False(env.Options.IsOsLocked(MachinePolicyPaths.PolicyAppliedMarker(BackgroundBloatTweak.DshDisplay)), "markers cleared");
    }

    [Test]
    public void Dsh_AppliedViaGpo_LockLaterLifted_RestoreStillClearsGpo_ValueNeverComesBack()
    {
        using var env = new TestEnvironment();
        env.MachinePolicy.IsAvailable = true;
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
        var tweak = new BackgroundBloatTweak();
        var snap = tweak.CaptureSnapshot(Ctx(env))!;
        tweak.Apply(Ctx(env), false);

        env.Registry.WriteDeniedKeys.Clear(); // e.g. a Windows update relaxed the protection
        tweak.Revert(Ctx(env), snap);
        Assert.Equal(0, env.MachinePolicy.Gpo.Count, "GPO entry removed even though a direct delete would have worked");

        env.MachinePolicy.Refresh(TimeSpan.FromSeconds(1)); // next background policy refresh
        Assert.True(Dsh(env) is null, "optimized value must not be re-applied by Group Policy after Restore");
    }

    [Test]
    public void Dsh_GpoRefreshFails_GpoEntryRolledBack_NoRetryStorm()
    {
        using var env = new TestEnvironment();
        env.MachinePolicy.IsAvailable = true;
        env.MachinePolicy.RefreshApplies = false;
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);

        var res = new BackgroundBloatTweak().Apply(Ctx(env), false);
        Assert.Equal(TweakOutcome.Applied, res.Outcome, "writable keys still applied");
        Assert.Equal(0, env.MachinePolicy.Gpo.Count, "unapplied GPO entry rolled back");
        Assert.True(env.Options.IsOsLocked(BackgroundBloatTweak.DshDisplay), "Dsh locked");
        Assert.True(env.Options.IsOsLocked(MachinePolicyPaths.PolicyFailedMarker(BackgroundBloatTweak.DshDisplay)), "GPO route marked failed");

        var refreshes = env.MachinePolicy.Refreshes;
        new BackgroundBloatTweak().Apply(Ctx(env), false);
        Assert.Equal(refreshes, env.MachinePolicy.Refreshes, "no gpupdate on every run once the route failed");
    }

    [Test]
    public void Dsh_PersistedLockFromOldVersion_GpoAvailable_TriesPolicyOnce()
    {
        // state.json from the previous version already says "Dsh locked": the new GPO route must still be tried.
        using var env = new TestEnvironment();
        env.MachinePolicy.IsAvailable = true;
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
        env.Options.MarkOsLocked(BackgroundBloatTweak.DshDisplay);

        new BackgroundBloatTweak().Apply(Ctx(env), false);
        Assert.Equal(0L, Dsh(env)?.AsNumber, "applied through GPO despite old lock mark");
    }

    [Test]
    public void Dsh_WindowsHome_NoGpo_KeepsOldSkipBehaviour()
    {
        using var env = new TestEnvironment(); // MachinePolicy.IsAvailable = false
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);

        var tweak = new BackgroundBloatTweak();
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(Ctx(env), false).Outcome);
        Assert.Equal(0, env.MachinePolicy.Saves + env.MachinePolicy.Refreshes, "no policy calls");
        Assert.True(tweak.GetCurrentState(Ctx(env)).Summary.Contains("không có Local Group Policy", StringComparison.Ordinal), "explains why");
    }

    [Test]
    public void DryRun_WithGpoAvailable_NeverTouchesPolicy()
    {
        using var env = new TestEnvironment();
        env.MachinePolicy.IsAvailable = true;
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.GameDvrPolicy);
        var before = env.Registry.Dump();

        var report = env.Run(UserPreset.Competitive, dryRun: true);
        Assert.Equal(0, report.Count(TweakOutcome.Failed), "dry-run clean");
        Assert.Equal(0, env.MachinePolicy.Saves + env.MachinePolicy.Refreshes, "no GPO edit / gpupdate in dry-run");
        Assert.Equal(before, env.Registry.Dump(), "registry untouched");
    }

    [Test]
    public void GameDvrPolicy_DeniedDirect_AppliedViaGpo_FullRunAndRestoreExact()
    {
        using var env = new TestEnvironment();
        env.MachinePolicy.IsAvailable = true;
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.GameDvrPolicy);
        var before = env.Registry.Dump();

        var report = env.Run(UserPreset.Balanced, dryRun: false);
        Assert.Equal(0, report.Count(TweakOutcome.Failed), string.Join(" | ", report.Results.Where(r => r.Outcome == TweakOutcome.Failed).Select(r => r.TweakId + ":" + r.Message)));
        Assert.Equal(0L, env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.GameDvrPolicy, RegistryPaths.AllowGameDvr)?.AsNumber, "AllowGameDVR via GPO");
        Assert.Equal(0L, Dsh(env)?.AsNumber, "Dsh via GPO");

        var restore = env.Orchestrator.Restore(env.Profile);
        Assert.Equal(0, restore.Count(TweakOutcome.Failed), "restore clean");
        Assert.Equal(0, env.MachinePolicy.Gpo.Count, "local GPO left as found");
        Assert.Equal(before, env.Registry.Dump(), "registry exactly as before");
    }

    [Test]
    public void OrchestratorRestore_WithLiveOptions_ClearsGpo_EvenAfterLockLifted_AndLeavesNoMarkers()
    {
        // Same path as the App: MainViewModel passes its live _options to RestoreAsync.
        using var env = new TestEnvironment();
        env.MachinePolicy.IsAvailable = true;
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
        var before = env.Registry.Dump();

        env.Run(UserPreset.Balanced, dryRun: false);
        Assert.Equal(0L, Dsh(env)?.AsNumber, "applied through GPO");
        Assert.True(env.Options.OsLockedRegistryKeys.Any(k => k.EndsWith("#viagpo", StringComparison.Ordinal)), "GPO marker recorded");

        env.Registry.WriteDeniedKeys.Clear(); // protection lifted: a direct delete would now "succeed"
        var restore = env.Orchestrator.Restore(env.Profile, options: env.Options);
        Assert.Equal(0, restore.Count(TweakOutcome.Failed), "restore clean");

        // (a) the local GPO is cleaned, so the next policy refresh cannot write the optimized value back.
        Assert.Equal(0, env.MachinePolicy.Gpo.Count, "Registry.pol entry removed");
        env.MachinePolicy.Refresh(TimeSpan.FromSeconds(1));
        Assert.True(Dsh(env) is null, "value stays gone after the next gpupdate");
        Assert.Equal(before, env.Registry.Dump(), "registry exactly as before");

        // (b) no stale markers survive in the caller's options (→ state.json).
        var leftovers = env.Options.OsLockedRegistryKeys.Where(k =>
            k.Contains('#') || k.Contains(RegistryPaths.DshPolicy, StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(0, leftovers.Count, "leftover markers: " + string.Join(", ", leftovers));
    }

    [Test]
    public void OrchestratorRestore_WithoutOptions_StillWorks_BackwardCompatible()
    {
        using var env = new TestEnvironment();
        var before = env.Registry.Dump();
        env.Run(UserPreset.Balanced, dryRun: false);
        var restore = env.Orchestrator.Restore(env.Profile);
        Assert.Equal(0, restore.Count(TweakOutcome.Failed), "restore clean");
        Assert.Equal(before, env.Registry.Dump(), "registry exactly as before");
    }

    [Test]
    public void BackgroundBloat_OneRequiredOptimal_AnotherRequiredDenied_IsNotAlreadyOptimal()
    {
        using var env = new TestEnvironment();
        var r = env.Registry;
        r.Seed(RegHive.CurrentUser, RegistryPaths.BackgroundAccessApplications, RegistryPaths.GlobalUserDisabled, RegValue.DWord(1));
        r.Seed(RegHive.CurrentUser, RegistryPaths.ContentDeliveryManager, RegistryPaths.SystemPaneSuggestionsEnabled, RegValue.DWord(0));
        r.Seed(RegHive.CurrentUser, RegistryPaths.ContentDeliveryManager, RegistryPaths.SoftLandingEnabled, RegValue.DWord(0));
        r.Seed(RegHive.CurrentUser, BackgroundBloatTweak.ExplorerAdvancedKey, BackgroundBloatTweak.TaskbarDaValue, RegValue.DWord(0));
        r.Seed(RegHive.LocalMachine, RegistryPaths.DshPolicy, RegistryPaths.AllowNewsAndInterests, RegValue.DWord(0));
        r.Seed(RegHive.CurrentUser, RegistryPaths.SearchSettings, RegistryPaths.IsDynamicSearchBoxEnabled, RegValue.DWord(1));
        r.DenyWrite(RegHive.CurrentUser, RegistryPaths.SearchSettings); // required key refused

        var res = new BackgroundBloatTweak().Apply(Ctx(env), false);
        Assert.True(res.Outcome != TweakOutcome.AlreadyOptimal, "a refused required key must not be reported as already optimal: " + res.Message);
        Assert.Equal(TweakOutcome.Skipped, res.Outcome, res.Message);
    }

    [Test]
    public void GpoRoute_LogsGpupdateNotice_BeforeRefreshing()
    {
        using var env = new TestEnvironment();
        env.MachinePolicy.IsAvailable = true;
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
        new BackgroundBloatTweak().Apply(Ctx(env), false);
        var notices = env.Log.Entries.Count(e => e.Message.Contains("Đang cập nhật Local Group Policy (gpupdate)", StringComparison.Ordinal));
        Assert.Equal(env.MachinePolicy.Refreshes, notices, "one notice per gpupdate");
        Assert.True(notices > 0, "notice written");
    }

    // ------------------------------------------------------------------ UCPD-protected TaskbarDa

    [Test]
    public void TaskbarDa_UcpdDenied_OtherKeysApplied_NoError_StateExplainsSettingsPath()
    {
        using var env = new TestEnvironment();
        env.Registry.Seed(RegHive.CurrentUser, BackgroundBloatTweak.ExplorerAdvancedKey, BackgroundBloatTweak.TaskbarDaValue, RegValue.DWord(1));
        env.Registry.DenyWrite(RegHive.CurrentUser, BackgroundBloatTweak.ExplorerAdvancedKey);
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);

        var tweak = new BackgroundBloatTweak();
        var res = tweak.Apply(Ctx(env), false);
        Assert.Equal(TweakOutcome.Applied, res.Outcome, "required keys applied: " + res.Message);
        Assert.Equal(1L, env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.BackgroundAccessApplications, RegistryPaths.GlobalUserDisabled)?.AsNumber);
        Assert.True(tweak.Verify(Ctx(env)), "verify ignores best-effort TaskbarDa");
        var state = tweak.GetCurrentState(Ctx(env));
        Assert.True(state.IsOptimal, state.Summary);
        Assert.True(state.Summary.Contains("Settings", StringComparison.Ordinal), "tells user where to hide Widgets: " + state.Summary);
    }

    // ------------------------------------------------------------------ visual effects (WinUtil / Atlas)

    [Test]
    public void VisualEffects_SetsValuesWinUtilAndAtlasAgreeOn_AndRestoresExactly()
    {
        using var env = new TestEnvironment();
        var before = env.Registry.Dump();
        var tweak = new VisualEffectsTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;

        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, false).Outcome);
        Assert.Equal(0L, env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.ExplorerAdvanced, RegistryPaths.TaskbarAnimations)?.AsNumber, "TaskbarAnimations=0");
        Assert.Equal(0L, env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.DwmUser, RegistryPaths.EnableAeroPeek)?.AsNumber, "EnableAeroPeek=0");
        Assert.Equal(3L, env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.ExplorerVisualEffects, RegistryPaths.VisualFxSetting)?.AsNumber, "VisualFXSetting=3 (Custom)");
        Assert.True(tweak.Verify(ctx));

        tweak.Revert(ctx, snap);
        Assert.Equal(before, env.Registry.Dump(), "exact restore");
    }

    [Test]
    public void VisualEffects_BestPerformancePreset2_CountsAsOptimal_NoChurn()
    {
        using var env = new TestEnvironment();
        var tweak = new VisualEffectsTweak();
        tweak.Apply(Ctx(env), false);
        env.Registry.Seed(RegHive.CurrentUser, RegistryPaths.ExplorerVisualEffects, RegistryPaths.VisualFxSetting, RegValue.DWord(2));
        Assert.True(tweak.GetCurrentState(Ctx(env)).IsOptimal, "2 = Adjust for best performance is fine");
        Assert.Equal(TweakOutcome.AlreadyOptimal, tweak.Apply(Ctx(env), false).Outcome, "no rewrite");
    }

    // ------------------------------------------------------------------ backup top-up

    [Test]
    public void SnapshotFromOlderVersion_MissingNewTargets_IsToppedUp_RestoreStillExact()
    {
        using var env = new TestEnvironment();
        env.Registry.SeedKey(RegHive.CurrentUser, RegistryPaths.ExplorerAdvanced); // always present on real Windows
        var before = env.Registry.Dump();
        env.Run(UserPreset.Balanced, dryRun: false);

        // Simulate a backup written by the previous app version: sys.visualfx only knew 2 values, and the 3 new
        // values were never written on this PC.
        var doc = env.Backup.Load()!;
        var fx = doc.Snapshots[VisualEffectsTweak.TweakId];
        var newNames = new[] { RegistryPaths.TaskbarAnimations, RegistryPaths.EnableAeroPeek, RegistryPaths.VisualFxSetting };
        fx.Registry.RemoveAll(e => newNames.Contains(e.ValueName, StringComparer.OrdinalIgnoreCase));
        env.Backup.Save(doc);
        env.Registry.SystemDelete(RegHive.CurrentUser, RegistryPaths.ExplorerAdvanced, RegistryPaths.TaskbarAnimations);
        env.Registry.SystemDelete(RegHive.CurrentUser, RegistryPaths.DwmUser, RegistryPaths.EnableAeroPeek);
        env.Registry.SystemDelete(RegHive.CurrentUser, RegistryPaths.ExplorerVisualEffects, RegistryPaths.VisualFxSetting);

        // New version runs again → writes the 3 new values → backup must learn their pristine state first.
        env.Run(UserPreset.Balanced, dryRun: false);
        Assert.Equal(5, env.Backup.Load()!.Snapshots[VisualEffectsTweak.TweakId].Registry.Count, "topped up to 5 values");

        var restore = env.Orchestrator.Restore(env.Profile);
        Assert.Equal(0, restore.Count(TweakOutcome.Failed), "restore clean");
        Assert.Equal(before, env.Registry.Dump(), "no orphan values left after restore");
    }

    // ------------------------------------------------------------------ texts match the evidence

    [Test]
    public void UserTexts_NoUnverifiedNumbers_AndVbsMatchesBenchmarks()
    {
        var all = TweakCatalog.CreateDefault()
            .Select(t => TweakTexts.Get(t.Id))
            .Select(t => t.Description + " " + t.TechnicalDetail)
            .ToList();
        string[] banned = { "20–60 ms", "0.5–1.5 GB", "0.5–1 GB", "+1–3%", "An toàn 100% với Anti-Cheat", "loại bỏ giật" };
        foreach (var phrase in banned)
        {
            Assert.False(all.Any(t => t.Contains(phrase, StringComparison.Ordinal)), "unverified claim still present: " + phrase);
        }

        var (status, advisory) = DiagnosticService.BuildVbsSummary(vbsRunning: true, hvciRunning: true);
        Assert.True(status.Contains("VBS và Memory Integrity đang chạy", StringComparison.Ordinal), status);
        Assert.False(status.Contains('%') || advisory.Contains('%'), "security diagnostics must not estimate FPS from status flags");
        Assert.True(advisory.Contains("Giữ cùng cấu hình bảo mật", StringComparison.Ordinal), advisory);

        var hags = DiagnosticService.BuildHagsVerdict(Profiles.Desktop(gpu: Profiles.Rtx3060Ti_8Gb), hagsEnabled: false);
        Assert.Equal("Cấu hình TẮT · 8 GB VRAM", hags);
    }
}
