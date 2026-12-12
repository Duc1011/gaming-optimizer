using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Tweaks.Cpu;
using GameOptimizer.Tweaks.Network;

namespace GameOptimizer.Tests;

public sealed class EngineRegressionTests
{
    [Test]
    public void PresetSwitchAndRestore_OnlyRemovePlansReservedInBackup()
    {
        using var env = new TestEnvironment();
        var userPlan = Guid.NewGuid();
        env.Power.Schemes[userPlan] = PowerPlanTweak.OwnedName(PowerGuids.UltimatePerformance);
        env.Power.Active = userPlan;

        env.Run(UserPreset.Competitive, dryRun: false);
        Assert.Equal(PowerGuids.AppUltimatePerformance, env.Power.Active);
        Assert.True(env.Backup.Load()!.Snapshots[PowerPlanTweak.TweakId].OwnedPowerSchemeIds!.Contains(env.Power.Active));

        env.Run(UserPreset.Balanced, dryRun: false);
        Assert.True(env.Power.Schemes.ContainsKey(userPlan));
        Assert.False(env.Power.Schemes.ContainsKey(PowerGuids.AppUltimatePerformance));

        var restored = env.Orchestrator.Restore(env.Profile, options: env.Options);
        Assert.Equal(0, restored.Count(TweakOutcome.Failed));
        Assert.Equal(userPlan, env.Power.Active);
        Assert.False(env.Backup.HasBackup);
    }

    [Test]
    public async Task FlushWhileAnotherPresetIsSelected_LeavesAppliedPresetIntact()
    {
        using var env = new TestEnvironment();
        env.Run(UserPreset.Competitive, dryRun: false);
        Assert.True(env.Backup.Load()!.Snapshots.ContainsKey(GlobalTimerResolutionTweak.TweakId));
        var initialBackup = File.ReadAllText(env.Backup.BaselinePath);
        var initialRegistry = env.Registry.Dump();
        var initialPower = env.Power.Dump();

        var preview = await env.Orchestrator.ApplySingleAsync(NetFlushTweak.TweakId, env.Profile, UserPreset.Balanced, env.Options, dryRun: true);
        Assert.Equal(NetFlushTweak.TweakId, preview.Results.Single().TweakId);
        Assert.Equal(TweakOutcome.WouldApply, preview.Results.Single().Outcome);
        Assert.Equal(0, env.Network.DnsFlushes);

        var report = await env.Orchestrator.ApplySingleAsync(NetFlushTweak.TweakId, env.Profile, UserPreset.Balanced, env.Options);
        Assert.Equal(NetFlushTweak.TweakId, report.Results.Single().TweakId);
        Assert.Equal(TweakOutcome.Executed, report.Results.Single().Outcome);
        Assert.Equal(1, env.Network.DnsFlushes);
        Assert.Equal(initialBackup, File.ReadAllText(env.Backup.BaselinePath));
        Assert.Equal(initialRegistry, env.Registry.Dump());
        Assert.Equal(initialPower, env.Power.Dump());
    }

    [Test]
    public void CancelledPresetSwitch_LeavesExistingTweaksUntouched()
    {
        using var env = new TestEnvironment();
        env.Run(UserPreset.Competitive, dryRun: false);
        var initialBackup = File.ReadAllText(env.Backup.BaselinePath);
        var plan = env.Orchestrator.BuildPlan(env.Profile, UserPreset.Balanced);
        var report = env.Orchestrator.Apply(env.Profile, UserPreset.Balanced, plan,
            new ApplyOptions { CreateRestorePoint = true, TweakOptions = env.Options }, cancellationToken: new CancellationToken(true));

        Assert.True(report.Cancelled);
        Assert.Equal(0, report.Results.Count);
        Assert.Equal(0, env.RestorePoint.Calls);
        Assert.Equal(initialBackup, File.ReadAllText(env.Backup.BaselinePath));
    }

    [Test]
    public void CoolPreset_RestoresBothPlansAndPreservesLegacyOriginal()
    {
        using var env = new TestEnvironment(Profiles.RyzenLaptop(onBattery: false));
        var id = LaptopCoolTweak.TweakId;
        var old = env.Backup.LoadOrCreate();
        old.AppliedOrder.Add(id);
        old.Snapshots[id] = new TweakSnapshot
        {
            TweakId = id,
            Data = { ["Scheme"] = PowerGuids.Balanced.ToString(), ["AcValue"] = "2" },
        };
        env.Backup.Save(old);
        SetBoost(env, PowerGuids.Balanced, 0);
        SetBoost(env, PowerGuids.HighPerformance, 4);

        env.Run(UserPreset.Cool, dryRun: false);
        env.Power.Active = PowerGuids.HighPerformance;
        env.Run(UserPreset.Cool, dryRun: false);
        env.Run(UserPreset.Cool, dryRun: false);
        Assert.Equal(0u, ReadBoost(env, PowerGuids.HighPerformance));

        var restore = env.Orchestrator.Restore(env.Profile, options: env.Options);
        Assert.Equal(0, restore.Count(TweakOutcome.Failed));
        Assert.Equal(2u, ReadBoost(env, PowerGuids.Balanced));
        Assert.Equal(4u, ReadBoost(env, PowerGuids.HighPerformance));
        Assert.Equal(PowerGuids.HighPerformance, env.Power.Active);
        Assert.False(env.Backup.HasBackup);
    }

    [Test]
    public void DesktopCoreParking_PersistsOriginalForEachPlanAndSetting()
    {
        using var env = new TestEnvironment();
        var coreKey = PowerGuids.ProcessorCoreParkingMinCores;
        env.Power.AcValues[(PowerGuids.Balanced, PowerGuids.SubProcessor, coreKey)] = 12;
        env.Power.AcValues[(PowerGuids.HighPerformance, PowerGuids.SubProcessor, coreKey)] = 75;
        SetBoost(env, PowerGuids.Balanced, 3);
        SetBoost(env, PowerGuids.HighPerformance, 4);
        var selection = new[] { CoreParkingTweak.TweakId };

        env.Run(UserPreset.Custom, dryRun: false, selection);
        env.Power.Active = PowerGuids.HighPerformance;
        env.Run(UserPreset.Custom, dryRun: false, selection);
        Assert.Equal(4, env.Backup.Load()!.Snapshots[CoreParkingTweak.TweakId].PowerAcValues!.Count);

        env.Orchestrator.Restore(env.Profile, options: env.Options);
        Assert.Equal(12u, env.Power.ReadAcValueIndex(PowerGuids.Balanced, PowerGuids.SubProcessor, coreKey));
        Assert.Equal(75u, env.Power.ReadAcValueIndex(PowerGuids.HighPerformance, PowerGuids.SubProcessor, coreKey));
        Assert.Equal(3u, ReadBoost(env, PowerGuids.Balanced));
        Assert.Equal(4u, ReadBoost(env, PowerGuids.HighPerformance));
    }

    [Test]
    public async Task PowerPlanChangesDuringSnapshotWrite_ApplySkipsUntilItCanCaptureNewPlan()
    {
        using var env = new TestEnvironment(Profiles.RyzenLaptop(onBattery: false));
        SetBoost(env, PowerGuids.Balanced, 2);
        SetBoost(env, PowerGuids.HighPerformance, 4);
        var store = new ObservedBackupStore(env.Backup) { BeforeSave = _ => env.Power.Active = PowerGuids.HighPerformance };
        var orchestrator = new TweakOrchestrator(env.Catalog, env.Services, store, env.Log);

        var report = await orchestrator.ApplySingleAsync(LaptopCoolTweak.TweakId, env.Profile, UserPreset.Cool, env.Options);

        Assert.Equal(TweakOutcome.Skipped, report.Results.Single().Outcome);
        Assert.Equal(2u, ReadBoost(env, PowerGuids.Balanced));
        Assert.Equal(4u, ReadBoost(env, PowerGuids.HighPerformance));
        Assert.False(env.Backup.HasBackup);
    }

    [Test]
    public void PartialPowerRestore_RetryLeavesAlreadyCompletedPlansAlone()
    {
        using var env = new TestEnvironment(Profiles.RyzenLaptop(onBattery: false));
        var id = LaptopCoolTweak.TweakId;
        SetBoost(env, PowerGuids.Balanced, 2);
        SetBoost(env, PowerGuids.HighPerformance, 4);
        var selection = new[] { id };
        env.Run(UserPreset.Custom, dryRun: false, selection);
        env.Power.Active = PowerGuids.HighPerformance;
        env.Run(UserPreset.Custom, dryRun: false, selection);
        env.Power.DeniedAcWriteSchemes.Add(PowerGuids.HighPerformance);

        var partial = env.Orchestrator.Restore(env.Profile);
        Assert.Equal(TweakOutcome.Failed, partial.Results.Single().Outcome);
        Assert.Equal(2u, ReadBoost(env, PowerGuids.Balanced));
        Assert.Equal(0u, ReadBoost(env, PowerGuids.HighPerformance));
        Assert.Equal(PowerGuids.HighPerformance, env.Backup.Load()!.Snapshots[id].PowerAcValues!.Single().Scheme);

        SetBoost(env, PowerGuids.Balanced, 3);
        env.Power.DeniedAcWriteSchemes.Clear();
        var restore = env.Orchestrator.Restore(env.Profile);
        Assert.Equal(TweakOutcome.Reverted, restore.Results.Single().Outcome);
        Assert.Equal(3u, ReadBoost(env, PowerGuids.Balanced));
        Assert.Equal(4u, ReadBoost(env, PowerGuids.HighPerformance));
        Assert.False(env.Backup.HasBackup);
    }

    [Test]
    public async Task FailedSnapshotTopUp_LeavesNewPlanUntouchedAndRetryRestoresOriginals()
    {
        using var env = new TestEnvironment(Profiles.RyzenLaptop(onBattery: false));
        SetBoost(env, PowerGuids.Balanced, 2);
        SetBoost(env, PowerGuids.HighPerformance, 4);
        var store = new ObservedBackupStore(env.Backup);
        var orchestrator = new TweakOrchestrator(env.Catalog, env.Services, store, env.Log);
        var id = LaptopCoolTweak.TweakId;
        await orchestrator.ApplySingleAsync(id, env.Profile, UserPreset.Cool, env.Options);
        var initialBackup = File.ReadAllText(env.Backup.BaselinePath);
        env.Power.Active = PowerGuids.HighPerformance;
        store.BeforeSave = _ => throw new IOException("Simulated failed atomic save");

        var failed = await orchestrator.ApplySingleAsync(id, env.Profile, UserPreset.Cool, env.Options);
        Assert.Equal(TweakOutcome.Failed, failed.Results.Single().Outcome);
        Assert.Equal(0u, ReadBoost(env, PowerGuids.Balanced));
        Assert.Equal(4u, ReadBoost(env, PowerGuids.HighPerformance));
        Assert.Equal(initialBackup, File.ReadAllText(env.Backup.BaselinePath));

        store.BeforeSave = null;
        await orchestrator.ApplySingleAsync(id, env.Profile, UserPreset.Cool, env.Options);
        Assert.Equal(0u, ReadBoost(env, PowerGuids.HighPerformance));
        orchestrator.Restore(env.Profile);
        Assert.Equal(2u, ReadBoost(env, PowerGuids.Balanced));
        Assert.Equal(4u, ReadBoost(env, PowerGuids.HighPerformance));
    }

    [Test]
    public async Task DnsRestore_ResolvesEachSavedAdapterAndDoesNotUseRecycledIndex()
    {
        using var env = new TestEnvironment();
        const string first = Profiles.NicId;
        const string second = "{AAAAAAAA-2222-3333-4444-555555555555}";
        const string other = "{BBBBBBBB-2222-3333-4444-555555555555}";
        var secondProfile = Profiles.Desktop(nic: Profiles.Wifi with { Id = second, IfIndex = 45 });
        env.Network.MapAdapter(45, second);
        env.Network.SetDnsStatic(12, ["9.9.9.9"]);
        env.Network.SetDnsStatic(45, ["208.67.222.222"]);
        var id = DnsTweak.TweakId;
        await env.Orchestrator.ApplySingleAsync(id, env.Profile, UserPreset.Custom, env.Options);
        await env.Orchestrator.ApplySingleAsync(id, secondProfile, UserPreset.Custom, env.Options);

        env.Network.MapAdapter(12, other);
        env.Network.SetDnsStatic(12, ["4.2.2.2"]);
        var partial = env.Orchestrator.Restore(secondProfile);
        Assert.Equal(TweakOutcome.Failed, partial.Results.Single().Outcome);
        Assert.True(env.Backup.HasBackup);
        Assert.Equal("4.2.2.2", ReadDns(env, other));
        Assert.Equal("208.67.222.222", ReadDns(env, second));
        Assert.Equal(first, env.Backup.Load()!.Snapshots[id].Ipv4DnsByAdapter!.Keys.Single());

        env.Network.SetDnsStatic(45, ["1.1.1.1"]);
        env.Network.MapAdapter(27, first);
        var restore = env.Orchestrator.Restore(secondProfile);
        Assert.Equal(TweakOutcome.Reverted, restore.Results.Single().Outcome);
        Assert.Equal("9.9.9.9", ReadDns(env, first));
        Assert.Equal("4.2.2.2", ReadDns(env, other));
        Assert.Equal("1.1.1.1", ReadDns(env, second));
        Assert.False(env.Backup.HasBackup);
    }

    [Test]
    public void RegistryTargetChangesDuringSave_CannotWriteOutsideSnapshot()
    {
        using var env = new TestEnvironment();
        var tweak = new SwitchingRegistryTweak();
        var store = new ObservedBackupStore(env.Backup) { BeforeSave = _ => tweak.ValueName = "Second" };
        var orchestrator = new TweakOrchestrator([tweak], env.Services, store, env.Log);
        var plan = orchestrator.BuildPlan(env.Profile, UserPreset.Balanced);

        var report = orchestrator.Apply(env.Profile, UserPreset.Balanced, plan, new ApplyOptions());

        Assert.Equal(TweakOutcome.Failed, report.Results.Single().Outcome);
        Assert.Equal(0, env.Registry.WriteCount);
    }

    private sealed class SwitchingRegistryTweak() : RegistryTweakBase("test.dynamic", TweakCategory.System, RiskLevel.Safe,
        PresetLevel.Balanced, requiresReboot: false)
    {
        public string ValueName { get; set; } = "First";

        public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

        protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) =>
            [new RegistryTarget(RegHive.CurrentUser, @"Software\Test\Dynamic", ValueName, RegValue.DWord(1))];
    }

    private static string? ReadDns(TestEnvironment env, string adapterId) => env.Registry.GetValue(RegHive.LocalMachine,
        $@"{RegistryPaths.TcpipInterfaces}\{adapterId}", RegistryPaths.NameServer)?.AsText;

    private static uint? ReadBoost(TestEnvironment env, Guid scheme) =>
        env.Power.ReadAcValueIndex(scheme, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode);

    private static void SetBoost(TestEnvironment env, Guid scheme, uint value) =>
        env.Power.AcValues[(scheme, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode)] = value;

    private sealed class ObservedBackupStore(IBackupStore inner) : IBackupStore
    {
        public Action<BackupDocument>? BeforeSave { get; set; }

        public bool HasBackup => inner.HasBackup;

        public string Directory => inner.Directory;

        public BackupDocument? Load() => inner.Load();

        public BackupDocument LoadOrCreate() => inner.LoadOrCreate();

        public void Save(BackupDocument document)
        {
            BeforeSave?.Invoke(document);
            inner.Save(document);
        }

        public string? Archive() => inner.Archive();
    }
}
