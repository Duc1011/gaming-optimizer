using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Tweaks.Gpu;

namespace GameOptimizer.Tests;

public sealed class NvidiaDriverOwnershipTests
{
    private const string Game = @"D:\Where Winds Meet\wwm.exe";
    private const string LegacyCapId = "gpu.nvgamefps";
    private const string LegacyPowerId = "gpu.nvgamepower";

    [Test]
    public void OneClickPresets_LeaveNvidiaAndWindowsGpuPreferencesToTheUser()
    {
        using var env = new TestEnvironment(Profiles.RyzenLaptop(onBattery: false));
        var managedByUser = new[] { LegacyCapId, LegacyPowerId, GpuShaderCacheTweak.TweakId, NvidiaPowerModeTweak.TweakId, GameGpuPreferenceTweak.TweakId };
        foreach (var preset in PresetRules.Ladder)
        {
            var plan = env.Orchestrator.BuildPlan(env.Profile, preset);
            Assert.False(plan.Any(p => managedByUser.Contains(p.Tweak.Id) && p.Selected), preset.ToString());
            env.Run(preset, dryRun: false);
        }

        Assert.Equal(0, env.NvApi.GameMutations);
        Assert.Equal(0, env.NvApi.Mutations);
    }

    [Test]
    public void LegacyNvidiaSnapshot_IsOnlyReplayedDuringExplicitRestore()
    {
        using var env = new TestEnvironment();
        env.NvApi.SeedGameSetting(Game, NvApiConstants.FrameRateLimiterId, "Where Winds Meet", "wwm.exe\nyysls.exe", inheritedValue: 0, localOverride: 60);
        SeedBackup(env, LegacyCapId, null);

        env.Run(UserPreset.Balanced, dryRun: false);
        Assert.Equal(0, env.NvApi.GameMutations);
        Assert.True(env.Backup.Load()!.Snapshots.ContainsKey(LegacyCapId));

        var report = env.Orchestrator.Restore(env.Profile);
        Assert.Equal(TweakOutcome.Reverted, report.Results.Single(r => r.TweakId == LegacyCapId).Outcome);
        Assert.False(env.Backup.HasBackup);
        Assert.Equal<uint?>(null, env.NvApi.ReadGameProfileDword(Game, NvApiConstants.FrameRateLimiterId)?.LocalOverride);
    }

    [Test]
    public void LegacyRollback_DoesNotWriteToAReassignedProfile()
    {
        using var env = new TestEnvironment();
        env.NvApi.SeedGameSetting(Game, NvApiConstants.PreferredPStateId, "New profile", "wwm.exe", inheritedValue: 0, localOverride: 1);
        SeedBackup(env, LegacyPowerId, 5);

        var result = env.Orchestrator.Restore(env.Profile).Results.Single();
        Assert.Equal(TweakOutcome.Failed, result.Outcome);
        Assert.Equal(0, env.NvApi.GameMutations);
        Assert.True(env.Backup.HasBackup);
    }

    private static void SeedBackup(TestEnvironment env, string id, uint? original)
    {
        var document = env.Backup.LoadOrCreate();
        var profile = new NvidiaGameProfileDword("Where Winds Meet", "wwm.exe\nyysls.exe", original ?? 0, original);
        document.Snapshots[id] = new TweakSnapshot { TweakId = id, NvidiaGameSetting = new(Game, profile) };
        document.AppliedOrder.Add(id);
        env.Backup.Save(document);
    }
}
