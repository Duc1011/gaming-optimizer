using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;
using GameOptimizer.Diagnostics;
using GameOptimizer.Tweaks.Cpu;
using GameOptimizer.Tweaks.Gpu;
using GameOptimizer.Tweaks.Memory;
using GameOptimizer.Tweaks.Network;
using GameOptimizer.Tweaks.SystemOps;

namespace GameOptimizer.Tests;

public sealed class TweakBehaviorTests
{
    private static TweakContext Ctx(TestEnvironment env, UserPreset preset = UserPreset.Competitive) =>
        new(env.Profile, env.Services, preset, env.Options, env.Log);

    [Test]
    public void PowerPlan_CreatesOwnedUltimate_AndRevertDeletesIt()
    {
        using var env = new TestEnvironment();
        var tweak = new PowerPlanTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;

        var result = tweak.Apply(ctx, dryRun: false);
        Assert.Equal(TweakOutcome.Applied, result.Outcome);
        Assert.True(env.Power.Schemes[env.Power.Active].EndsWith(PowerPlanTweak.OwnedSchemeSuffix), "active scheme is the owned Ultimate copy");
        Assert.True(tweak.Verify(ctx), "verify after apply");

        Assert.Equal(TweakOutcome.AlreadyOptimal, tweak.Apply(ctx, false).Outcome, "second apply reuses the owned scheme");
        Assert.Equal(3, env.Power.Schemes.Count, "no duplicate schemes created");

        tweak.Revert(ctx, snap);
        Assert.Equal(PowerGuids.Balanced, env.Power.Active);
        Assert.Equal(2, env.Power.Schemes.Count, "owned scheme deleted");
    }

    [Test]
    public void PowerPlan_FallsBackToHighPerformance_WhenUltimateUnavailable_AndVerifySucceeds()
    {
        using var env = new TestEnvironment();
        env.Power.HiddenTemplates.Clear();
        var tweak = new PowerPlanTweak();
        var ctx = Ctx(env);
        var result = tweak.Apply(ctx, false);
        Assert.Equal(TweakOutcome.Applied, result.Outcome);
        Assert.Equal(PowerGuids.HighPerformance, env.Power.Active);
        Assert.True(tweak.Verify(ctx), "Verify() must succeed after Ultimate->HighPerformance fallback");
    }

    [Test]
    public void PowerPlan_ModernStandbyOverlay_ApplyVerifyRevert()
    {
        using var env = new TestEnvironment(Profiles.Desktop(cpu: "Intel(R) Core(TM) i7-14700K", hybrid: true));
        env.Power.ModernStandby = true;
        env.Power.ActiveOverlay = PowerGuids.OverlayBalanced;
        var tweak = new PowerPlanTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;

        var res = tweak.Apply(ctx, false);
        Assert.Equal(TweakOutcome.Applied, res.Outcome);
        Assert.Equal(PowerGuids.Balanced, env.Power.Active, "Hybrid stays on Balanced scheme");
        Assert.Equal(PowerGuids.OverlayBestPerformance, env.Power.ActiveOverlay, "Best Performance overlay set");
        Assert.True(tweak.Verify(ctx), "verify overlay");

        tweak.Revert(ctx, snap);
        Assert.Equal(PowerGuids.OverlayBalanced, env.Power.ActiveOverlay, "overlay restored");
    }

    [Test]
    public void CoreParking_ApplyVerifyRevert_OnStandardDesktop()
    {
        using var env = new TestEnvironment();
        env.Power.DefaultAcValue = 50;
        var tweak = new CoreParkingTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;

        var r = tweak.Apply(ctx, false);
        Assert.Equal(TweakOutcome.Applied, r.Outcome);
        Assert.Equal(100u, env.Power.ReadAcValueIndex(env.Power.Active, PowerGuids.SubProcessor, PowerGuids.ProcessorCoreParkingMinCores));
        Assert.Equal(2u, env.Power.ReadAcValueIndex(env.Power.Active, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode));
        Assert.True(tweak.Verify(ctx), "core parking verified");

        tweak.Revert(ctx, snap);
        Assert.Equal(50u, env.Power.ReadAcValueIndex(env.Power.Active, PowerGuids.SubProcessor, PowerGuids.ProcessorCoreParkingMinCores));
        Assert.Equal(50u, env.Power.ReadAcValueIndex(env.Power.Active, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode));
    }

    [Test]
    public void GameDvr_SetsPolicyKeyAndRevertsCleanly()
    {
        using var env = new TestEnvironment();
        var tweak = new GameDvrTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;

        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, false).Outcome);
        Assert.Equal(0L, env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.GameDvrPolicy, RegistryPaths.AllowGameDvr)?.AsNumber);
        Assert.True(tweak.Verify(ctx), "GameDVR verified");

        tweak.Revert(ctx, snap);
        Assert.True(env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.GameDvrPolicy, RegistryPaths.AllowGameDvr) is null, "AllowGameDVR policy removed on revert");
    }

    [Test]
    public void Mmcss_OnlyChangesSupportedValues_AndRestoresLegacySnapshotEntries()
    {
        using var env = new TestEnvironment();
        var tweak = new MmcssTweak();
        var ctx = Ctx(env);
        const RegHive hive = RegHive.LocalMachine;
        const string gamesTask = RegistryPaths.MmcssGamesTask;
        env.Registry.Seed(hive, gamesTask, RegistryPaths.GpuPriority, RegValue.DWord(3));
        env.Registry.Seed(hive, gamesTask, RegistryPaths.Priority, RegValue.DWord(4));

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx), "verify supported MMCSS values");
        Assert.Equal(2, snap.Registry.Count);
        Assert.Equal(3L, env.Registry.GetValue(hive, gamesTask, RegistryPaths.GpuPriority)?.AsNumber);
        Assert.Equal(4L, env.Registry.GetValue(hive, gamesTask, RegistryPaths.Priority)?.AsNumber);
        Assert.Equal("Normal", env.Registry.GetValue(hive, gamesTask, RegistryPaths.SfioPriority)?.AsText);

        // Old builds could have saved and edited an MMCSS field that new builds no longer touch.
        snap.Registry.Add(RegistryValueSnapshot.From(hive, gamesTask, RegistryPaths.GpuPriority, keyExisted: true, value: RegValue.DWord(1)));
        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal(1L, env.Registry.GetValue(hive, gamesTask, RegistryPaths.GpuPriority)?.AsNumber);
        Assert.Equal("Medium", env.Registry.GetValue(hive, gamesTask, RegistryPaths.SchedulingCategory)?.AsText);
    }

    [Test]
    public void HagsOff_ApplyVerifyRevert()
    {
        using var env = new TestEnvironment(Profiles.Desktop(gpu: Profiles.Rtx3060Ti_8Gb, currentHagsEnabled: true));
        env.Registry.Seed(RegHive.LocalMachine, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode, RegValue.DWord(2));
        var tweak = new HagsOffTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;

        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, false).Outcome);
        Assert.Equal(1L, env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode)?.AsNumber);
        Assert.True(tweak.Verify(ctx), "HAGS off verified");

        tweak.Revert(ctx, snap);
        Assert.Equal(2L, env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode)?.AsNumber);
    }

    [Test]
    public void HagsOppositeSelections_LeaveRegistryUntouched_AndAllowUnrelatedTweaks()
    {
        using var env = new TestEnvironment();
        const RegHive hive = RegHive.LocalMachine;
        var toggles = new[] { HagsOffTweak.TweakId, HagsTweak.TweakId, GameModeTweak.TweakId };
        env.Registry.Seed(hive, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode, RegValue.DWord(2));
        env.Registry.Seed(RegHive.CurrentUser, RegistryPaths.GameBar, RegistryPaths.AutoGameModeEnabled, RegValue.DWord(0));

        var report = env.Run(UserPreset.Custom, dryRun: false, toggles);
        foreach (var id in new[] { HagsOffTweak.TweakId, HagsTweak.TweakId })
        {
            Assert.Equal(TweakOutcome.Failed, report.Results.Single(r => r.TweakId == id).Outcome);
            Assert.False(env.Backup.Load()!.Snapshots.ContainsKey(id), "conflicting setting never gets a snapshot");
        }

        Assert.Equal(TweakOutcome.Applied, report.Results.Single(r => r.TweakId == GameModeTweak.TweakId).Outcome);
        Assert.Equal(2L, env.Registry.GetValue(hive, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode)?.AsNumber);
    }

    [Test]
    public void LegacyHagsOffSnapshot_SurvivesPresetSwitchAndRestoresBeforeOtherChanges()
    {
        using var env = new TestEnvironment();
        const RegHive hive = RegHive.LocalMachine;
        env.Registry.Seed(hive, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode, RegValue.DWord(2));

        // This is the original ordering used when Esports used to apply HAGS off automatically.
        env.Run(UserPreset.Custom, dryRun: false, new[] { HagsOffTweak.TweakId });
        env.Run(UserPreset.Balanced, dryRun: false);
        Assert.True(env.Backup.Load()!.Snapshots.ContainsKey(HagsOffTweak.TweakId), "keep rollback from an older build");
        Assert.Equal(1L, env.Registry.GetValue(hive, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode)?.AsNumber);

        env.Orchestrator.Restore(env.Profile);
        Assert.Equal(2L, env.Registry.GetValue(hive, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode)?.AsNumber);
    }

    [Test]
    public void WindowedOptimizations_MergesFlagPreservingExistingAndReverts()
    {
        using var env = new TestEnvironment();
        const string initial = "VRROptimizeEnable=1;AutoHDREnable=1;";
        env.Registry.Seed(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, RegistryPaths.DirectXUserGlobalSettings, RegValue.Text(initial));
        var tweak = new WindowedOptimizationsTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;

        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, false).Outcome);
        var after = env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, RegistryPaths.DirectXUserGlobalSettings)?.AsText;
        Assert.True(after is not null && after.Contains("VRROptimizeEnable=1") && after.Contains("AutoHDREnable=1") && after.Contains("SwapEffectUpgradeEnable=1"), "preserves existing flags");
        Assert.True(tweak.Verify(ctx), "windowed opt verified");

        tweak.Revert(ctx, snap);
        Assert.Equal(initial, env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, RegistryPaths.DirectXUserGlobalSettings)?.AsText);
    }

    [Test]
    public void GpuShaderCache_NvidiaAndAmd_ApplyVerifyRevert_AndDiskGuard()
    {
        var origProbe = GpuShaderCacheTweak.FreeDiskGbProbe;
        try
        {
            // NVIDIA with >= 30 GB free → Unlimited, then Revert restores default.
            GpuShaderCacheTweak.FreeDiskGbProbe = () => 60.0;
            using (var env = new TestEnvironment())
            {
                var tweak = new GpuShaderCacheTweak();
                var ctx = Ctx(env);
                var snap = tweak.CaptureSnapshot(ctx)!;

                Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, false).Outcome);
                Assert.Equal(1u, env.NvApi.GetBaseProfileDword(NvApiConstants.ShaderDiskCacheId));
                Assert.Equal(NvApiConstants.ShaderCacheUnlimited, env.NvApi.GetBaseProfileDword(NvApiConstants.ShaderDiskCacheMaxSizeId));
                Assert.True(tweak.Verify(ctx), "NVIDIA shader cache verified");

                tweak.Revert(ctx, snap);
                Assert.True(env.NvApi.GetBaseProfileDword(NvApiConstants.ShaderDiskCacheMaxSizeId) is null, "NVIDIA default restored");
            }

            // Disk < 15 GB → Skipped cleanly.
            GpuShaderCacheTweak.FreeDiskGbProbe = () => 10.0;
            using (var env = new TestEnvironment())
            {
                Assert.Equal(TweakOutcome.Skipped, new GpuShaderCacheTweak().Apply(Ctx(env), false).Outcome);
            }

            // AMD → REG_BINARY 32 00 + Revert.
            GpuShaderCacheTweak.FreeDiskGbProbe = () => 40.0;
            using (var env = new TestEnvironment(Profiles.Desktop(gpu: Profiles.Rx7800Xt)))
            {
                var adapterKey = $@"{RegistryPaths.DisplayAdapterClass}\0001";
                var umdKey = $@"{adapterKey}\{RegistryPaths.AmdUmdSubKey}";
                env.Registry.Seed(RegHive.LocalMachine, adapterKey, RegistryPaths.MatchingDeviceId, RegValue.Text(@"PCI\VEN_1002&DEV_747E"));
                env.Registry.Seed(RegHive.LocalMachine, adapterKey, RegistryPaths.DriverDesc, RegValue.Text("AMD Radeon RX 7800 XT"));
                env.Registry.Seed(RegHive.LocalMachine, umdKey, RegistryPaths.AmdShaderCache, RegValue.Binary(new byte[] { 0x31, 0x00 }));

                var tweak = new GpuShaderCacheTweak();
                var ctx = Ctx(env);
                var snap = tweak.CaptureSnapshot(ctx)!;

                var res = tweak.Apply(ctx, false);
                Assert.Equal(TweakOutcome.Applied, res.Outcome);
                Assert.True(res.RebootRequired, "AMD shader cache requires reboot");
                var applied = env.Registry.GetValue(RegHive.LocalMachine, umdKey, RegistryPaths.AmdShaderCache)?.AsBytes;
                Assert.True(applied is { Length: 2 } && applied[0] == 0x32 && applied[1] == 0x00, "AMD REG_BINARY 32 00");
                Assert.True(tweak.Verify(ctx), "AMD shader cache verified");

                tweak.Revert(ctx, snap);
                var reverted = env.Registry.GetValue(RegHive.LocalMachine, umdKey, RegistryPaths.AmdShaderCache)?.AsBytes;
                Assert.True(reverted is { Length: 2 } && reverted[0] == 0x31 && reverted[1] == 0x00, "AMD shader cache reverted");
            }
        }
        finally
        {
            GpuShaderCacheTweak.FreeDiskGbProbe = origProbe;
        }
    }

    [Test]
    public void NvidiaPowerMode_ApplyVerifyRevert_AndGuards()
    {
        using var env = new TestEnvironment();
        env.NvApi.BaseSettings[NvApiConstants.PreferredPStateId] = NvApiConstants.PreferredPStateNormal;
        var tweak = new NvidiaPowerModeTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;

        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, false).Outcome);
        Assert.Equal(NvApiConstants.PreferredPStateMaxPerf, env.NvApi.GetBaseProfileDword(NvApiConstants.PreferredPStateId));
        Assert.True(tweak.Verify(ctx), "NV power verified");

        tweak.Revert(ctx, snap);
        Assert.Equal(NvApiConstants.PreferredPStateNormal, env.NvApi.GetBaseProfileDword(NvApiConstants.PreferredPStateId));

        Assert.False(tweak.IsSupported(Profiles.Laptop(onBattery: false)).Supported, "blocked on laptop");
        Assert.False(tweak.IsSupported(Profiles.Desktop(gpu: Profiles.Rx7800Xt)).Supported, "blocked on AMD");
    }

    [Test]
    public void AmdUlps_ApplyVerifyRevert_SkipsAmdIgpu()
    {
        using var env = new TestEnvironment(Profiles.Desktop(gpu: Profiles.Rx7800Xt));
        var igpuKey = $@"{RegistryPaths.DisplayAdapterClass}\0000";
        var dgpuKey = $@"{RegistryPaths.DisplayAdapterClass}\0001";
        env.Registry.Seed(RegHive.LocalMachine, igpuKey, RegistryPaths.MatchingDeviceId, RegValue.Text(@"PCI\VEN_1002&DEV_1681"));
        env.Registry.Seed(RegHive.LocalMachine, igpuKey, RegistryPaths.DriverDesc, RegValue.Text("AMD Radeon(TM) Graphics"));
        env.Registry.Seed(RegHive.LocalMachine, igpuKey, RegistryPaths.AmdEnableUlps, RegValue.DWord(1));
        env.Registry.Seed(RegHive.LocalMachine, dgpuKey, RegistryPaths.MatchingDeviceId, RegValue.Text(@"PCI\VEN_1002&DEV_747E"));
        env.Registry.Seed(RegHive.LocalMachine, dgpuKey, RegistryPaths.DriverDesc, RegValue.Text("AMD Radeon RX 7800 XT"));
        env.Registry.Seed(RegHive.LocalMachine, dgpuKey, RegistryPaths.AmdEnableUlps, RegValue.DWord(1));
        env.Registry.Seed(RegHive.LocalMachine, dgpuKey, RegistryPaths.AmdEnableUlpsNa, RegValue.DWord(1));

        var tweak = new AmdUlpsTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;

        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, false).Outcome);
        Assert.Equal(0L, env.Registry.GetValue(RegHive.LocalMachine, dgpuKey, RegistryPaths.AmdEnableUlps)?.AsNumber);
        Assert.Equal(0L, env.Registry.GetValue(RegHive.LocalMachine, dgpuKey, RegistryPaths.AmdEnableUlpsNa)?.AsNumber);
        Assert.Equal(1L, env.Registry.GetValue(RegHive.LocalMachine, igpuKey, RegistryPaths.AmdEnableUlps)?.AsNumber, "iGPU untouched");
        Assert.True(tweak.Verify(ctx), "AMD ULPS verified");

        tweak.Revert(ctx, snap);
        Assert.Equal(1L, env.Registry.GetValue(RegHive.LocalMachine, dgpuKey, RegistryPaths.AmdEnableUlps)?.AsNumber);
        Assert.Equal(1L, env.Registry.GetValue(RegHive.LocalMachine, dgpuKey, RegistryPaths.AmdEnableUlpsNa)?.AsNumber);
    }

    [Test]
    public void GameGpuPreference_SavesOriginalsBeforeApplyingDiscoveredTargets()
    {
        using var env = new TestEnvironment(Profiles.RyzenLaptop(onBattery: false));
        var tweak = new GameGpuPreferenceTweak();
        const string game = @"D:\Games\WWM\wwm.exe";
        const string newGame = @"D:\Games\New\game.exe";
        env.Options.GameExecutablePaths = new List<string> { game };
        var snapshot = tweak.CaptureSnapshot(Ctx(env))!;
        env.Options.GameExecutablePaths.Add(newGame);
        var ctx = new TweakContext(env.Profile, env.Services, UserPreset.Balanced, env.Options, env.Log)
        {
            CapturedSnapshot = snapshot,
        };

        var report = tweak.Apply(ctx, dryRun: false);
        Assert.Equal(TweakOutcome.Applied, report.Outcome);
        Assert.Equal(1, report.Changes.Count);
        Assert.True(env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, newGame) is null,
            "an executable discovered after capture must wait for the next apply");
        tweak.Revert(ctx, snapshot);
        Assert.True(env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, game) is null,
            "the original missing value is restored");
    }

    [Test]
    public void GameGpuPreference_ApplyVerifyRevert_OnlyWhenExplicitlySelected()
    {
        using var env = new TestEnvironment();
        const string exe = @"C:\Games\Valorant\VALORANT-Win64-Shipping.exe";
        env.Registry.Seed(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, exe, RegValue.Text("AutoHDREnable=1;"));
        var tweak = new GameGpuPreferenceTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;

        Assert.Equal(PresetLevel.CustomOnly, tweak.GetMinPreset(Profiles.Desktop()), "single GPU is CustomOnly");
        Assert.Equal(PresetLevel.CustomOnly, tweak.GetMinPreset(Profiles.Laptop(onBattery: false)), "dual GPU preference is opt-in");

        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, false).Outcome);
        var val = env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, exe)?.AsText;
        Assert.True(val is not null && val.Contains("AutoHDREnable=1") && val.Contains("GpuPreference=2"), "merged GpuPreference=2");
        Assert.True(tweak.Verify(ctx), "gpu.gamepref verified");

        tweak.Revert(ctx, snap);
        Assert.Equal("AutoHDREnable=1;", env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, exe)?.AsText);
    }

    [Test]
    public void VisualEffectsAndBackgroundBloat_ApplyVerifyRevert_AndDryRunClean()
    {
        using var env = new TestEnvironment();
        var vfx = new VisualEffectsTweak();
        var bloat = new BackgroundBloatTweak();
        var ctx = Ctx(env);
        var roCtx = new TweakContext(env.Profile, env.Services.AsReadOnly(), UserPreset.Balanced, env.Options, env.Log);

        // Dry-Run must not invoke native visual effects or broadcast.
        Assert.Equal(TweakOutcome.WouldApply, vfx.Apply(roCtx, dryRun: true).Outcome);
        Assert.Equal(0, env.Native.VisualEffectsCalls, "no ApplyVisualEffects on dry-run");
        Assert.Equal(0, env.Native.BroadcastCalls, "no broadcast on dry-run");

        var vfxSnap = vfx.CaptureSnapshot(ctx)!;
        var bloatSnap = bloat.CaptureSnapshot(ctx)!;

        Assert.Equal(TweakOutcome.Applied, vfx.Apply(ctx, false).Outcome);
        Assert.Equal(0L, env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.ThemesPersonalize, RegistryPaths.EnableTransparency)?.AsNumber);
        Assert.Equal("0", env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.ControlPanelDesktopWindowMetrics, RegistryPaths.MinAnimate)?.AsText);
        Assert.Equal(true, env.Native.LastAnimationsDisabled);
        Assert.True(vfx.Verify(ctx), "visualfx verified");

        Assert.Equal(TweakOutcome.Applied, bloat.Apply(ctx, false).Outcome);
        Assert.Equal(1L, env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.BackgroundAccessApplications, RegistryPaths.GlobalUserDisabled)?.AsNumber);
        Assert.Equal(0L, env.Registry.GetValue(RegHive.CurrentUser, BackgroundBloatTweak.ExplorerAdvancedKey, BackgroundBloatTweak.TaskbarDaValue)?.AsNumber);
        Assert.Equal(0L, env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.DshPolicy, RegistryPaths.AllowNewsAndInterests)?.AsNumber);
        Assert.True(bloat.Verify(ctx), "bgbloat verified");

        vfx.Revert(ctx, vfxSnap);
        bloat.Revert(ctx, bloatSnap);
        Assert.Equal(1L, env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.ThemesPersonalize, RegistryPaths.EnableTransparency)?.AsNumber);
        Assert.Equal("1", env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.ControlPanelDesktopWindowMetrics, RegistryPaths.MinAnimate)?.AsText);
        Assert.Equal(false, env.Native.LastAnimationsDisabled, "animations re-enabled on revert");
        Assert.True(env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.DshPolicy, RegistryPaths.AllowNewsAndInterests) is null);
        Assert.True(env.Registry.GetValue(RegHive.CurrentUser, BackgroundBloatTweak.ExplorerAdvancedKey, BackgroundBloatTweak.TaskbarDaValue) is null);
    }

    [Test]
    public void BackgroundBloat_PartialAclWriteDenied_AppliesTaskbarDaAndRemainingKeys_VerifyAndRevertClean()
    {
        using var env = new TestEnvironment();
        env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
        var regBefore = env.Registry.Dump();

        var tweak = new BackgroundBloatTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;

        var res = tweak.Apply(ctx, dryRun: false);
        Assert.Equal(TweakOutcome.Applied, res.Outcome, "must apply remaining writable targets when Dsh is locked");
        Assert.Equal(5, res.Changes.Count, "5 writable keys applied while 1 locked key skipped");
        Assert.True(res.Message.Contains(RegistryPaths.DshPolicy, StringComparison.OrdinalIgnoreCase), "message names locked Dsh key");
        Assert.Equal(0L, env.Registry.GetValue(RegHive.CurrentUser, BackgroundBloatTweak.ExplorerAdvancedKey, BackgroundBloatTweak.TaskbarDaValue)?.AsNumber, "TaskbarDa fallback applied");
        Assert.Equal(1L, env.Registry.GetValue(RegHive.CurrentUser, RegistryPaths.BackgroundAccessApplications, RegistryPaths.GlobalUserDisabled)?.AsNumber);
        Assert.True(tweak.Verify(ctx), "Verify() succeeds despite write-denied Dsh");
        Assert.True(tweak.GetCurrentState(ctx).IsOptimal, "GetCurrentState() reports optimal for writable targets");

        var rev = tweak.Revert(ctx, snap);
        Assert.Equal(TweakOutcome.Reverted, rev.Outcome, "Revert succeeds without touching locked Dsh");
        Assert.Equal(regBefore, env.Registry.Dump(), "all writable keys restored to exact initial state");
    }

    [Test]
    public void BackgroundBloat_ReadDeniedAndAllDenied_HandlesGracefullyWithoutPollutingBackup()
    {
        // Case 1: One key is read-denied during CaptureSnapshot / Apply / Verify / Revert.
        using (var env = new TestEnvironment())
        {
            env.Registry.DenyRead(RegHive.CurrentUser, RegistryPaths.SearchSettings);
            var tweak = new BackgroundBloatTweak();
            var ctx = Ctx(env);
            var snap = tweak.CaptureSnapshot(ctx)!;

            var res = tweak.Apply(ctx, dryRun: false);
            Assert.Equal(TweakOutcome.Applied, res.Outcome, "remaining 5 keys applied");
            Assert.Equal(5, res.Changes.Count);
            Assert.True(tweak.Verify(ctx), "Verify() ignores read-denied key");
            Assert.True(tweak.GetCurrentState(ctx).IsOptimal, "GetCurrentState() optimal for readable keys");
            Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        }

        // Case 2: All keys write-denied → Skipped cleanly & orchestrator does not leave baseline.json.
        using (var env = new TestEnvironment())
        {
            env.Registry.DenyWrite(RegHive.CurrentUser, RegistryPaths.BackgroundAccessApplications);
            env.Registry.DenyWrite(RegHive.CurrentUser, BackgroundBloatTweak.ExplorerAdvancedKey);
            env.Registry.DenyWrite(RegHive.LocalMachine, RegistryPaths.DshPolicy);
            env.Registry.DenyWrite(RegHive.CurrentUser, RegistryPaths.SearchSettings);
            env.Registry.DenyWrite(RegHive.CurrentUser, RegistryPaths.ContentDeliveryManager);

            var orchestrator = new TweakOrchestrator(new ITweak[] { new BackgroundBloatTweak() }, env.Services, env.Backup, env.Log);
            var plan = orchestrator.BuildPlan(env.Profile, UserPreset.Balanced);
            var report = orchestrator.Apply(env.Profile, UserPreset.Balanced, plan, new ApplyOptions());

            Assert.Equal(TweakOutcome.Skipped, report.Results.Single().Outcome, "all-denied returns Skipped, not Failed");
            Assert.False(env.Backup.HasBackup, "no backup created when tweak skipped");
        }
    }

    [Test]
    public void PrioritySeparation_ClientDefaultIsAlreadyOptimal()
    {
        using var env = new TestEnvironment();
        env.Registry.Seed(RegHive.LocalMachine, RegistryPaths.PriorityControl, RegistryPaths.Win32PrioritySeparation, RegValue.DWord(2));
        var writes = env.Registry.WriteCount;
        var r = new PrioritySeparationTweak().Apply(Ctx(env), false);
        Assert.Equal(TweakOutcome.AlreadyOptimal, r.Outcome);
        Assert.Equal(writes, env.Registry.WriteCount, "no write when default is equivalent");
    }

    [Test]
    public void MsiMode_OnlyEditsExistingKeys_NeverCreatesThem()
    {
        using var env = new TestEnvironment();
        var r = new MsiModeTweak().Apply(Ctx(env), false);
        Assert.Equal(TweakOutcome.Applied, r.Outcome);
        Assert.Equal(1, r.Changes.Count, "only the GPU (which declares MSI) is changed");
        var nicMsiKey = $@"{RegistryPaths.EnumRoot}\{Profiles.NicPnp}\{RegistryPaths.MsiPropertiesSubKey}";
        Assert.False(env.Registry.KeyExists(RegHive.LocalMachine, nicMsiKey), "NIC MSI key must not be invented");
    }

    [Test]
    public void NicPower_TouchesOnlyExposedKeywords_OnTheRightAdapter()
    {
        using var env = new TestEnvironment();
        var r = new NicPowerTweak().Apply(Ctx(env), false);
        Assert.Equal(TweakOutcome.Applied, r.Outcome);
        var key = $@"{RegistryPaths.NetAdapterClass}\0001";
        Assert.Equal("0", env.Registry.GetValue(RegHive.LocalMachine, key, "*EEE")?.AsText);
        Assert.Equal("0", env.Registry.GetValue(RegHive.LocalMachine, key, "EnableGreenEthernet")?.AsText);
        Assert.Equal(0x18L, env.Registry.GetValue(RegHive.LocalMachine, key, "PnPCapabilities")?.AsNumber);
        Assert.True(env.Registry.GetValue(RegHive.LocalMachine, key, "GigaLite") is null, "absent keyword not created");
        Assert.True(env.Registry.GetValue(RegHive.LocalMachine, $@"{RegistryPaths.NetAdapterClass}\0000", "PnPCapabilities") is null, "other adapter untouched");
    }

    [Test]
    public void Nagle_TargetsActiveAdapterGuidOnly_AndOmitsMythTcpNoDelay()
    {
        using var env = new TestEnvironment();
        var r = new NagleTweak().Apply(Ctx(env), false);
        Assert.Equal(TweakOutcome.Applied, r.Outcome);
        Assert.Equal(1, r.Changes.Count, "only real TcpAckFrequency written");
        Assert.True(r.Changes.All(c => c.Target.Contains(Profiles.NicId)), "writes under the active NIC GUID");
        var key = $@"{RegistryPaths.TcpipInterfaces}\{Profiles.NicId}";
        Assert.Equal(1L, env.Registry.GetValue(RegHive.LocalMachine, key, RegistryPaths.TcpAckFrequency)?.AsNumber);
        Assert.True(env.Registry.GetValue(RegHive.LocalMachine, key, RegistryPaths.TcpNoDelay) is null, "myth TCPNoDelay must not be written");
    }

    [Test]
    public void Dns_SwitchAndRevertToDhcp()
    {
        using var env = new TestEnvironment();
        var tweak = new DnsTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, false).Outcome);
        var key = $@"{RegistryPaths.TcpipInterfaces}\{Profiles.NicId}";
        Assert.Equal("1.1.1.1,1.0.0.1", env.Registry.GetValue(RegHive.LocalMachine, key, "NameServer")?.AsText);
        Assert.True(env.Network.DnsFlushes > 0, "DNS cache flushed after switch");

        tweak.Revert(ctx, snap);
        Assert.Equal(string.Empty, env.Registry.GetValue(RegHive.LocalMachine, key, "NameServer")?.AsText);
    }

    [Test]
    public void TcpGlobal_NeverDisablesAutoTuning()
    {
        using var env = new TestEnvironment();
        env.Network.AutoTuning = "normal";
        env.Network.Rss = true;
        Assert.Equal(TweakOutcome.AlreadyOptimal, new TcpGlobalTweak().Apply(Ctx(env), false).Outcome);
        Assert.Equal("normal", env.Network.AutoTuning);
    }

    [Test]
    public void TempClean_DeletesOnlyOldUnlockedFiles_AndRespectsDryRun()
    {
        using var env = new TestEnvironment();
        var old = env.CreateOldFile(env.TempRoot, @"sub\old.log");
        var fresh = env.CreateOldFile(env.TempRoot, "fresh.log", ageHours: 0);
        var tweak = new TempCleanTweak();

        var preview = tweak.Apply(Ctx(env), dryRun: true);
        Assert.Equal(TweakOutcome.WouldApply, preview.Outcome);
        Assert.True(File.Exists(old), "dry-run kept file");

        var run = tweak.Apply(Ctx(env), dryRun: false);
        Assert.Equal(TweakOutcome.Executed, run.Outcome);
        Assert.False(File.Exists(old), "old file deleted");
        Assert.True(File.Exists(fresh), "recent file kept");
        Assert.True(Directory.Exists(env.TempRoot), "root folder kept");
    }

    [Test]
    public void SafeFileCleaner_RefusesDangerousRoots()
    {
        Assert.False(SafeFileCleaner.IsSafeRoot(Path.GetPathRoot(Path.GetTempPath())!), "drive root");
        Assert.False(SafeFileCleaner.IsSafeRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } home ? home : "/home"), "user profile");
        Assert.True(SafeFileCleaner.IsSafeRoot(Path.Combine(Path.GetTempPath(), "GoTestTemp_x")), "temp sub folder");
    }

    [Test]
    public void StandbyPurge_IsStatelessAndPurges()
    {
        using var env = new TestEnvironment();
        var tweak = new GameOptimizer.Tweaks.Memory.StandbyPurgeTweak();
        Assert.True(tweak.IsStateless && tweak.CaptureSnapshot(Ctx(env)) is null, "stateless");
        Assert.Equal(TweakOutcome.Executed, tweak.Apply(Ctx(env), false).Outcome);
        Assert.Equal(1, env.Native.Purges);
    }

    [Test]
    public void GamingBoost_PreservesStandbyCacheAndTimerEvenWhenFreeRamIsLow()
    {
        var native = new FakeNative { Memory = new MemoryStatus(16384, 8000, 6000, 500) };
        using var boost = new GamingBoostService(native, NullLogSink.Instance);
        boost.Start();
        boost.CheckOnce(DateTime.UtcNow);
        boost.Stop();
        Assert.Equal(0, native.TimerCalls);
        Assert.Equal(0, native.Purges);
    }

    [Test]
    public void GamingBoost_BatteryGuard_AndForegroundBoostWithAntiCheatProtection()
    {
        var native = new FakeNative { CurrentPowerSource = PowerSource.Battery };
        var proc = new FakeProcessBoost
        {
            Foreground = new ForegroundProcessInfo(100, "cs2", @"C:\Steam\steamapps\common\Counter-Strike Global Offensive\cs2.exe", true, 2048),
        };
        proc.Running.AddRange(new[]
        {
            new BackgroundCpuSample(100, "cs2"),
            new BackgroundCpuSample(200, "chrome", Identity: 200, CpuTicks: 0),
            new BackgroundCpuSample(201, "Spotify", Identity: 201, CpuTicks: 0),
            new BackgroundCpuSample(300, "vgc"),
            new BackgroundCpuSample(301, "EasyAntiCheat"),
            new BackgroundCpuSample(302, "dwm"),
        });

        using var boost = new GamingBoostService(native, NullLogSink.Instance, proc) { EnableProcessBoost = true };
        boost.Start();
        var now = DateTime.UtcNow;
        boost.CheckOnce(now);
        Assert.False(proc.Priorities.ContainsKey(100), "game priority unchanged on battery");

        native.CurrentPowerSource = PowerSource.Ac;
        proc.Running[1] = proc.Running[1] with { CpuTicks = TimeSpan.FromSeconds(1).Ticks };
        boost.CheckOnce(now.AddSeconds(3));
        Assert.Equal("cs2", boost.BoostedGameName);
        Assert.Equal(ProcessBoostRules.AboveNormalPriorityClass, proc.Priorities[100], "game boosted on AC");
        Assert.False(proc.EcoQos.ContainsKey(100), "OS-managed game QoS stays untouched");
        Assert.Equal(ProcessBoostRules.BelowNormalPriorityClass, proc.Priorities[200], "chrome throttled");
        Assert.Equal(true, proc.EcoQos[200], "chrome EcoQoS ON");
        Assert.Equal(1, boost.ThrottledHogCount);
        Assert.False(proc.Priorities.ContainsKey(201), "an idle background process stays untouched");
        Assert.False(proc.Priorities.ContainsKey(300), "vgc untouched");
        Assert.False(proc.Priorities.ContainsKey(301), "EasyAntiCheat untouched");
        Assert.False(proc.Priorities.ContainsKey(302), "dwm untouched");

        boost.Stop();
        Assert.Equal(ProcessBoostRules.NormalPriorityClass, proc.Priorities[100], "game restored on stop");
        Assert.Equal(ProcessBoostRules.NormalPriorityClass, proc.Priorities[200], "hog restored on stop");
        Assert.Equal(0, boost.ThrottledHogCount);
    }

    [Test]
    public void ProcessBoostRules_ProtectsSystemAndAntiCheat_IdentifiesHogsAndGames()
    {
        foreach (var ac in new[] { "vgc", "vgk.exe", "BEService", "BEDaisy", "EasyAntiCheat", "EasyAntiCheat_EOS", "FACEIT", "faceitservice", "PnkBstrA", "SGuard64" })
        {
            Assert.True(ProcessBoostRules.IsProtectedProcess(ac), $"{ac} must be protected");
            Assert.False(ProcessBoostRules.IsBackgroundHog(ac), $"{ac} never a hog");
            Assert.False(ProcessBoostRules.IsLikelyGame(new ForegroundProcessInfo(1, ac, null, true, 500)), $"{ac} never boosted as game");
        }

        foreach (var sys in new[] { "System", "csrss", "dwm", "audiodg", "lsass", "wininit", "explorer", "svchost" })
        {
            Assert.True(ProcessBoostRules.IsProtectedProcess(sys), $"{sys} must be protected");
            Assert.False(ProcessBoostRules.IsBackgroundHog(sys), $"{sys} never a hog");
        }

        foreach (var hog in new[] { "chrome", "msedge", "firefox", "Wallpaper64", "OneDrive", "Teams", "Spotify", "steamwebhelper", "Widgets" })
        {
            Assert.True(ProcessBoostRules.IsBackgroundHog(hog), $"{hog} is a background hog");
            Assert.False(ProcessBoostRules.IsLikelyGame(new ForegroundProcessInfo(2, hog, null, true, 900)), $"{hog} never boosted as game");
        }

        Assert.True(ProcessBoostRules.IsLikelyGame(new ForegroundProcessInfo(3, "VALORANT-Win64-Shipping", null, false, 1500)), "known game detected");
    }

    [Test]
    public void DiagnosticComparer_DirectionalVerdicts_NeverMarksDegradedAsImproved()
    {
        var before = new DiagnosticSnapshot
        {
            TotalRamMb = 16384,
            AvailableRamMb = 8000,
            FreeRamMb = 2000,
            StandbyRamMb = 5000,
            BackgroundHogRamMb = 1500,
            TimerResolutionMs = 15.625,
            PingMeasured = true,
            PingAvgMs = 15.0,
            PingJitterMs = 2.0,
            OptimizedCount = 2,
            ApplicableCount = 10,
        };

        // Worse Free RAM, higher Ping, higher Standby → all MUST be Degraded, NOT Improved!
        var worse = new DiagnosticSnapshot
        {
            TotalRamMb = 16384,
            AvailableRamMb = 7000,
            FreeRamMb = 1000,
            StandbyRamMb = 6000,
            BackgroundHogRamMb = 2200,
            TimerResolutionMs = 15.625,
            PingMeasured = true,
            PingAvgMs = 45.0,
            PingJitterMs = 8.0,
            OptimizedCount = 1,
            ApplicableCount = 10,
        };

        var worseRows = DiagnosticComparer.Compare(before, worse).ToDictionary(r => r.Key);
        Assert.Equal(MetricVerdict.Degraded, worseRows["free"].Verdict, "lower free RAM is Degraded");
        Assert.False(worseRows["free"].Improved, "degraded free RAM must not be Improved");
        Assert.Equal(MetricVerdict.Degraded, worseRows["standby"].Verdict, "higher standby is Degraded");
        Assert.Equal(MetricVerdict.Degraded, worseRows["ping"].Verdict, "higher ping is Degraded");
        Assert.Equal(MetricVerdict.Degraded, worseRows["bghogs"].Verdict, "higher hog RAM is Degraded");
        Assert.Equal(MetricVerdict.Unchanged, worseRows["timer"].Verdict, "same timer is Unchanged");

        // Better Free RAM, lower Standby, lower Timer, lower Ping → Improved!
        var better = new DiagnosticSnapshot
        {
            TotalRamMb = 16384,
            AvailableRamMb = 10000,
            FreeRamMb = 6000,
            StandbyRamMb = 1000,
            BackgroundHogRamMb = 400,
            TimerResolutionMs = 0.5,
            PingMeasured = true,
            PingAvgMs = 10.0,
            PingJitterMs = 0.5,
            OptimizedCount = 10,
            ApplicableCount = 10,
        };

        var betterRows = DiagnosticComparer.Compare(before, better).ToDictionary(r => r.Key);
        Assert.Equal(MetricVerdict.Improved, betterRows["free"].Verdict, "higher free RAM is Improved");
        Assert.Equal(MetricVerdict.Improved, betterRows["standby"].Verdict, "lower standby is Improved");
        Assert.Equal(MetricVerdict.Improved, betterRows["timer"].Verdict, "lower timer is Improved");
        Assert.Equal(MetricVerdict.Improved, betterRows["ping"].Verdict, "lower ping is Improved");
        Assert.Equal(MetricVerdict.Improved, betterRows["count"].Verdict, "more optimized tweaks is Improved");
    }

    [Test]
    public void EveryTweak_HasTextsAndSymmetricContract()
    {
        var ids = new HashSet<string>();
        foreach (var t in TweakCatalog.CreateDefault())
        {
            Assert.True(ids.Add(t.Id), $"duplicate id {t.Id}");
            Assert.True(t.Name != t.Id && t.Description.Length > 20 && t.TechnicalDetail.Length > 20, $"{t.Id} missing user-facing texts");
            if (!t.IsStateless)
            {
                // Non-stateless tweaks must override all three; the base class makes them abstract,
                // so here we only check they are discoverable on the concrete type.
                var type = t.GetType();
                Assert.True(type.GetMethod("Revert") is not null && type.GetMethod("Verify") is not null, $"{t.Id} lacks Revert/Verify");
            }
        }
    }

    [Test]
    public void PingSummary_ComputesJitterAndLoss()
    {
        var r = PingProbe.Summarize(new double[] { 10, 14, 12, 12 }, 5);
        Assert.Equal(12.0, r.AverageMs);
        Assert.Equal(2.0, r.JitterMs);
        Assert.Equal(20.0, r.LossPercent);
    }

    [Test]
    public async Task Diagnostics_CountsOptimizedItems()
    {
        using var env = new TestEnvironment();
        var diag = new DiagnosticService(env.Services, env.Log);
        var plan = env.Orchestrator.BuildPlan(env.Profile, UserPreset.Balanced);
        var before = await diag.CaptureAsync(env.Profile, plan, UserPreset.Balanced, env.Options);
        env.Run(UserPreset.Balanced, dryRun: false);
        var writesAfterRun = env.Registry.WriteCount;
        var after = await diag.CaptureAsync(env.Profile, plan, UserPreset.Balanced, env.Options);
        Assert.True(after.OptimizedCount > before.OptimizedCount, $"optimized count should grow ({before.OptimizedCount} → {after.OptimizedCount})");
        Assert.Equal(after.ApplicableCount, after.OptimizedCount, "all applicable items optimized after run");
        Assert.Equal(writesAfterRun, env.Registry.WriteCount, "diagnostics must not write");
    }
}
