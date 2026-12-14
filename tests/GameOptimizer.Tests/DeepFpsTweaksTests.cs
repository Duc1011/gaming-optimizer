using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Diagnostics;
using GameOptimizer.Tweaks.Cpu;
using GameOptimizer.Tweaks.Gpu;
using GameOptimizer.Tweaks.Memory;
using GameOptimizer.Tweaks.SystemOps;

namespace GameOptimizer.Tests;

/// <summary>
/// Full unit coverage for all 14 deep FPS tweaks (hardware guards, Dry-Run zero mutation,
/// Apply -> Verify -> Revert symmetry) and DiagnosticService.BuildHardwareAdvisories.
/// </summary>
public sealed class DeepFpsTweaksTests
{
    private static TweakContext Ctx(TestEnvironment env, TweakOptions? options = null) =>
        new(env.Profile, env.Services, UserPreset.Custom, options ?? env.Options, env.Log);

    private static HardwareProfile DesktopWithRamAndCores(long ramMb, int cores, int threads, DiskMediaType disk = DiskMediaType.Nvme, GpuInfo? gpu = null, bool hybrid = false, string? cpuName = null)
    {
        var name = cpuName ?? "AMD Ryzen 7 7700X 8-Core Processor";
        return new HardwareProfile
        {
            Cpu = new CpuInfo(
                name,
                name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? CpuVendor.Intel : CpuVendor.Amd,
                cores,
                threads,
                hybrid,
                GameOptimizer.Hardware.HardwareRules.IsX3D(name),
                GameOptimizer.Hardware.HardwareRules.IsDualCcdX3D(name)),
            Gpus = new[] { gpu ?? Profiles.Rtx4070 },
            RamTotalMb = ramMb,
            Disks = new[] { new DiskInfo("TestDisk", disk, true) },
            FormFactor = FormFactor.Desktop,
            PowerSource = PowerSource.Ac,
            Os = new OsInfo("Windows 11 Pro", "24H2", 26100),
            ActiveNetwork = Profiles.Ethernet,
        };
    }

    // ------------------------------------------------------------------ 1. gpu.nvdrs.perf

    [Test]
    public void NvidiaDrsPerf_Guards_DryRun_ApplyVerifyRevert()
    {
        var tweak = new NvidiaDrsPerfTweak();
        Assert.True(tweak.IsSupported(Profiles.Desktop(gpu: Profiles.Rtx4070)).Supported);
        Assert.False(tweak.IsSupported(Profiles.Desktop(gpu: Profiles.Rx7800Xt)).Supported, "blocked on AMD");
        Assert.False(tweak.IsSupported(Profiles.Desktop(gpu: Profiles.RadeonIgpu)).Supported, "blocked on iGPU");

        using var env = new TestEnvironment(Profiles.Desktop(gpu: Profiles.Rtx4070));
        env.NvApi.BaseSettings[NvApiConstants.QualityEnhancementsId] = 0x0; // pre-existing non-default
        var nvBefore = env.NvApi.Dump();
        var ctx = Ctx(env);

        var dry = tweak.Apply(ctx, dryRun: true);
        Assert.Equal(TweakOutcome.WouldApply, dry.Outcome);
        Assert.Equal(0, env.NvApi.Mutations, "dry-run must not write NVAPI");

        var snap = tweak.CaptureSnapshot(ctx)!;
        var applied = tweak.Apply(ctx, dryRun: false);
        Assert.Equal(TweakOutcome.Applied, applied.Outcome, applied.Message);
        Assert.True(tweak.Verify(ctx), "all 7 DRS settings verified");
        Assert.Equal(NvApiConstants.QualityEnhancementsHighPerformance, env.NvApi.BaseSettings[NvApiConstants.QualityEnhancementsId]);
        Assert.Equal(0u, env.NvApi.BaseSettings[NvApiConstants.CudaForceP2StateId]);

        var reverted = tweak.Revert(ctx, snap);
        Assert.Equal(TweakOutcome.Reverted, reverted.Outcome, reverted.Message);
        Assert.Equal(nvBefore, env.NvApi.Dump(), "exact NVAPI base profile restored");
    }

    // ------------------------------------------------------------------ 2. gpu.nvdrs.rbar

    [Test]
    public void NvidiaPerGameReBar_Guards_DryRun_ApplyVerifyRevert()
    {
        var tweak = new NvidiaPerGameReBarTweak();
        Assert.True(tweak.IsSupported(Profiles.Desktop(gpu: Profiles.Rtx4070)).Supported);
        Assert.False(tweak.IsSupported(Profiles.Desktop(gpu: Profiles.Rx6700Xt)).Supported);

        using var env = new TestEnvironment(Profiles.Desktop(gpu: Profiles.Rtx4070));
        var exe = env.Options.GameExecutablePaths[0];
        env.NvApi.SeedGameSetting(exe, NvApiConstants.ReBarEnableId, "Valorant", "valorant-win64-shipping.exe", inheritedValue: 0u, localOverride: null);
        env.NvApi.SeedGameSetting(exe, NvApiConstants.ReBarOptionsId, "Valorant", "valorant-win64-shipping.exe", inheritedValue: 0u, localOverride: null);
        env.NvApi.SeedGameSetting(exe, NvApiConstants.ReBarSizeLimitId, "Valorant", "valorant-win64-shipping.exe", inheritedValue: 0u, localOverride: 0x20000000u);

        var ctx = Ctx(env);
        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.NvApi.GameMutations, "dry-run must not mutate game profile");

        var snap = tweak.CaptureSnapshot(ctx)!;
        var applied = tweak.Apply(ctx, dryRun: false);
        Assert.Equal(TweakOutcome.Applied, applied.Outcome, applied.Message);
        Assert.True(tweak.Verify(ctx));
        Assert.Equal(1u, env.NvApi.ReadGameProfileDword(exe, NvApiConstants.ReBarEnableId)?.Value);
        Assert.Equal(NvApiConstants.ReBarSizeLimit1Gb, env.NvApi.ReadGameProfileDword(exe, NvApiConstants.ReBarSizeLimitId)?.Value);

        var reverted = tweak.Revert(ctx, snap);
        Assert.Equal(TweakOutcome.Reverted, reverted.Outcome, reverted.Message);
        Assert.Equal<uint?>(null, env.NvApi.ReadGameProfileDword(exe, NvApiConstants.ReBarEnableId)?.LocalOverride, "inherited setting returned to no local override");
        Assert.Equal<uint?>(0x20000000u, env.NvApi.ReadGameProfileDword(exe, NvApiConstants.ReBarSizeLimitId)?.LocalOverride, "prior local override restored");
    }

    // ------------------------------------------------------------------ 3. gpu.amdlargepage

    [Test]
    public void AmdLargePage_Guards_SkipsIgpu_DryRun_ApplyVerifyRevert()
    {
        var tweak = new AmdLargePageTweak();
        Assert.True(tweak.IsSupported(Profiles.Desktop(gpu: Profiles.Rx7800Xt)).Supported);
        Assert.False(tweak.IsSupported(Profiles.Desktop(gpu: Profiles.Rtx4070)).Supported, "blocked on NVIDIA");
        Assert.False(tweak.IsSupported(Profiles.Desktop(gpu: Profiles.RadeonIgpu)).Supported, "blocked on AMD iGPU only");
        Assert.False(tweak.IsSupported(Profiles.RyzenLaptop(onBattery: false)).Supported, "blocked on laptop");

        var dualAmdProfile = new HardwareProfile
        {
            Cpu = Profiles.Desktop().Cpu,
            Gpus = new[] { Profiles.RadeonIgpu, Profiles.Rx7800Xt },
            RamTotalMb = 32768,
            Disks = Profiles.Desktop().Disks,
            FormFactor = FormFactor.Desktop,
            PowerSource = PowerSource.Ac,
            Os = Profiles.Desktop().Os,
            ActiveNetwork = Profiles.Ethernet,
        };

        using var env = new TestEnvironment(dualAmdProfile);
        var igpuKey = $@"{RegistryPaths.DisplayAdapterClass}\0000";
        var dgpuKey = $@"{RegistryPaths.DisplayAdapterClass}\0001";
        env.Registry.Seed(RegHive.LocalMachine, igpuKey, RegistryPaths.MatchingDeviceId, RegValue.Text(@"PCI\VEN_1002&DEV_1681"));
        env.Registry.Seed(RegHive.LocalMachine, igpuKey, RegistryPaths.DriverDesc, RegValue.Text("AMD Radeon(TM) Graphics"));
        env.Registry.Seed(RegHive.LocalMachine, dgpuKey, RegistryPaths.MatchingDeviceId, RegValue.Text(@"PCI\VEN_1002&DEV_747E"));
        env.Registry.Seed(RegHive.LocalMachine, dgpuKey, RegistryPaths.DriverDesc, RegValue.Text("AMD Radeon RX 7800 XT"));

        var regBefore = env.Registry.Dump();
        var ctx = Ctx(env);
        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.Registry.WriteCount);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        Assert.Equal(2L, env.Registry.GetValue(RegHive.LocalMachine, dgpuKey, RegistryPaths.KmdEnableInternalLargePage)?.AsNumber);
        Assert.True(env.Registry.GetValue(RegHive.LocalMachine, igpuKey, RegistryPaths.KmdEnableInternalLargePage) is null, "iGPU untouched");

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal(regBefore, env.Registry.Dump());
    }

    // ------------------------------------------------------------------ 4. gpu.irqaffinity

    [Test]
    public void GpuIrqAffinity_RequiresDesktop6CoresAndMsiMode_ApplyVerifyRevert()
    {
        var tweak = new GpuIrqAffinityTweak();
        Assert.False(tweak.IsSupported(Profiles.Laptop(onBattery: false)).Supported, "blocked on laptop");
        Assert.False(tweak.IsSupported(DesktopWithRamAndCores(32768, cores: 4, threads: 8)).Supported, "blocked under 6 physical cores");
        Assert.True(tweak.IsSupported(DesktopWithRamAndCores(32768, cores: 6, threads: 12)).Supported, "allowed on 6-core desktop");

        // Verify core selection logic never pins to Core 0.
        Assert.True(GpuIrqAffinityTweak.SelectTargetLogicalCpu(Profiles.Desktop().Cpu) > 0, "never Core 0 on standard desktop");
        Assert.Equal(2, GpuIrqAffinityTweak.SelectTargetLogicalCpu(DesktopWithRamAndCores(32768, 14, 20, hybrid: true, cpuName: "Intel Core i5-14600K").Cpu));
        Assert.Equal(16, GpuIrqAffinityTweak.SelectTargetLogicalCpu(DesktopWithRamAndCores(32768, 16, 32, cpuName: "AMD Ryzen 9 7950X3D").Cpu));

        // Without MSISupported == 1, Apply must skip and not create Affinity Policy.
        using var envNoMsi = new TestEnvironment(Profiles.Desktop());
        Assert.Equal(TweakOutcome.Skipped, tweak.Apply(Ctx(envNoMsi), dryRun: false).Outcome, "requires MSI Mode enabled first");
        Assert.Equal(0, envNoMsi.Registry.WriteCount);

        // With MSISupported == 1, DryRun -> Apply -> Verify -> Revert must be exact.
        using var env = new TestEnvironment(Profiles.Desktop());
        env.Registry.Seed(RegHive.LocalMachine, $@"{RegistryPaths.EnumRoot}\{Profiles.GpuPnp}\{RegistryPaths.MsiPropertiesSubKey}", RegistryPaths.MsiSupported, RegValue.DWord(1));
        var regBefore = env.Registry.Dump();
        var ctx = Ctx(env);

        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.Registry.WriteCount);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        var affinityPath = $@"{RegistryPaths.EnumRoot}\{Profiles.GpuPnp}\{RegistryPaths.InterruptAffinityPolicy}";
        Assert.Equal(GpuIrqAffinityTweak.IrqPolicySpecifiedProcessors, env.Registry.GetValue(RegHive.LocalMachine, affinityPath, RegistryPaths.DevicePolicy)?.AsNumber);
        var writtenMask = env.Registry.GetValue(RegHive.LocalMachine, affinityPath, RegistryPaths.AssignmentSetOverride)?.Data as byte[];
        Assert.True(writtenMask is not null && BitConverter.ToUInt64(writtenMask, 0) > 1UL, "affinity bitmask avoids Core 0");

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal(regBefore, env.Registry.Dump());
    }

    // ------------------------------------------------------------------ 5. cpu.mitigations

    [Test]
    public void CpuMitigations_CustomOnly_DryRun_ApplyVerifyRevert()
    {
        var tweak = new CpuMitigationsTweak();
        Assert.Equal(PresetLevel.CustomOnly, tweak.MinPreset);
        Assert.Equal(RiskLevel.Advanced, tweak.RiskLevel);
        Assert.True(tweak.RequiresReboot);

        using var env = new TestEnvironment();
        var regBefore = env.Registry.Dump();
        var ctx = Ctx(env);

        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.Registry.WriteCount);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        Assert.Equal(3L, env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.MemoryManagement, RegistryPaths.FeatureSettingsOverride)?.AsNumber);
        Assert.Equal(3L, env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.MemoryManagement, RegistryPaths.FeatureSettingsOverrideMask)?.AsNumber);

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal(regBefore, env.Registry.Dump());
    }

    // ------------------------------------------------------------------ 6. cpu.dynamictick

    [Test]
    public void DynamicTick_BlockedOnLaptopAndBattery_DryRun_ApplyVerifyRevert()
    {
        var tweak = new DynamicTickTweak();
        Assert.False(tweak.IsSupported(Profiles.Laptop(onBattery: false)).Supported, "blocked on laptop AC");
        Assert.False(tweak.IsSupported(Profiles.Laptop(onBattery: true)).Supported, "blocked on laptop battery");
        Assert.False(tweak.IsSupported(Profiles.RyzenLaptop(onBattery: false)).Supported, "blocked on Ryzen laptop");
        Assert.True(tweak.IsSupported(Profiles.Desktop()).Supported, "allowed on desktop AC");

        using var env = new TestEnvironment();
        var cmdBefore = env.SystemCommands.Dump();
        var ctx = Ctx(env);

        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.SystemCommands.Mutations);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        Assert.Equal("yes", env.SystemCommands.ReadBcdValue(DynamicTickTweak.BcdKey));

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal(cmdBefore, env.SystemCommands.Dump(), "absent BCD key deleted on revert");
    }

    // ------------------------------------------------------------------ 7. mem.compression

    [Test]
    public void MemoryCompression_BlockedOn16Gb_AllowedOn32Gb_ApplyVerifyRevert()
    {
        var tweak = new MemoryCompressionTweak();
        Assert.False(tweak.IsSupported(DesktopWithRamAndCores(16384, 8, 16)).Supported, "must block 16 GB RAM");
        Assert.False(tweak.IsSupported(DesktopWithRamAndCores(24576, 8, 16)).Supported, "must block <32 GB RAM");
        Assert.True(tweak.IsSupported(DesktopWithRamAndCores(32768, 8, 16)).Supported, "must allow >=32 GB RAM");

        using var env = new TestEnvironment(DesktopWithRamAndCores(32768, 8, 16));
        env.SystemCommands.MemoryCompressionEnabled = true;
        var ctx = Ctx(env);

        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.SystemCommands.Mutations);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        Assert.Equal<bool?>(false, env.SystemCommands.MemoryCompressionEnabled);

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal<bool?>(true, env.SystemCommands.MemoryCompressionEnabled);
    }

    // ------------------------------------------------------------------ 8. mem.largepages

    [Test]
    public void LargePages_Guards_DryRun_ApplyVerifyRevert()
    {
        var tweak = new LargePagesTweak();
        Assert.False(tweak.IsSupported(DesktopWithRamAndCores(8192, 6, 12)).Supported, "blocked under 16 GB RAM");
        Assert.False(tweak.IsSupported(Profiles.Laptop(onBattery: true)).Supported, "blocked on laptop battery");
        Assert.True(tweak.IsSupported(Profiles.Laptop(onBattery: false)).Supported, "allowed on 16 GB laptop AC");
        Assert.True(tweak.IsSupported(Profiles.Desktop()).Supported, "allowed on desktop");

        using var env = new TestEnvironment();
        var ctx = Ctx(env);
        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.LsaPrivileges.Mutations);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        Assert.True(env.LsaPrivileges.HasPrivilege(LargePagesTweak.PrivilegeName));

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.False(env.LsaPrivileges.HasPrivilege(LargePagesTweak.PrivilegeName));
    }

    // ------------------------------------------------------------------ 9. sys.nvme

    [Test]
    public void NvmePower_Guards_DryRun_ApplyVerifyRevert()
    {
        var tweak = new NvmePowerTweak();
        Assert.False(tweak.IsSupported(DesktopWithRamAndCores(32768, 8, 16, DiskMediaType.Ssd)).Supported, "blocked on SATA SSD");
        Assert.False(tweak.IsSupported(DesktopWithRamAndCores(32768, 8, 16, DiskMediaType.Hdd)).Supported, "blocked on HDD");
        Assert.False(tweak.IsSupported(Profiles.Laptop(onBattery: true)).Supported, "blocked on battery");
        Assert.True(tweak.IsSupported(Profiles.Desktop(disk: DiskMediaType.Nvme)).Supported, "allowed on NVMe AC");

        using var env = new TestEnvironment();
        env.Power.AcValues[(PowerGuids.Balanced, PowerGuids.SubDisk, PowerGuids.NvmeNoppme)] = 1;
        env.Power.AcValues[(PowerGuids.Balanced, PowerGuids.SubDisk, PowerGuids.NvmeIdleTimeout)] = 200;
        var powerBefore = env.Power.Dump();
        var ctx = Ctx(env);

        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.Power.Mutations);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        Assert.Equal(0u, env.Power.ReadAcValueIndex(PowerGuids.Balanced, PowerGuids.SubDisk, PowerGuids.NvmeNoppme));
        Assert.Equal(0u, env.Power.ReadAcValueIndex(PowerGuids.Balanced, PowerGuids.SubDisk, PowerGuids.NvmeIdleTimeout));

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal(powerBefore, env.Power.Dump());
    }

    // ------------------------------------------------------------------ 10. sys.tasks

    [Test]
    public void ScheduledTasks_PreservesOriginallyDisabled_DryRun_ApplyVerifyRevert()
    {
        var tweak = new ScheduledTasksTweak();
        using var env = new TestEnvironment();
        // Mark one task already disabled before Apply so we verify Revert keeps it disabled.
        var alreadyDisabled = ScheduledTasksTweak.TargetTasks[1];
        env.ScheduledTasks.Seed(alreadyDisabled, enabled: false);
        var tasksBefore = env.ScheduledTasks.Dump();
        var ctx = Ctx(env);

        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.ScheduledTasks.Mutations);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        foreach (var task in ScheduledTasksTweak.TargetTasks)
        {
            Assert.Equal<bool?>(false, env.ScheduledTasks.IsEnabled(task));
        }

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal(tasksBefore, env.ScheduledTasks.Dump(), "only originally enabled tasks re-enabled");
    }

    // ------------------------------------------------------------------ 11. sys.defender.exclusions

    [Test]
    public void DefenderExclusions_SafeFolderChecks_PreservesExistingUserExclusions_ApplyVerifyRevert()
    {
        Assert.False(DefenderGameExclusionTweak.IsSafeExclusionFolder(@"C:\"), "never exclude drive root");
        Assert.False(DefenderGameExclusionTweak.IsSafeExclusionFolder(Environment.GetEnvironmentVariable("SystemRoot")), "never exclude Windows dir");
        Assert.True(DefenderGameExclusionTweak.IsSafeExclusionFolder(@"C:\Games\Valorant"));

        var tweak = new DefenderGameExclusionTweak();
        using var env = new TestEnvironment();
        env.SystemCommands.DefenderExclusions.Add(@"D:\MyUserDevFolder");
        var cmdBefore = env.SystemCommands.Dump();
        var ctx = Ctx(env);

        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.SystemCommands.Mutations);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        Assert.True(env.SystemCommands.DefenderExclusions.Contains(@"C:\Games\Valorant"));
        Assert.True(env.SystemCommands.DefenderExclusions.Contains(env.ShaderRoot));

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal(cmdBefore, env.SystemCommands.Dump(), "user pre-existing exclusion preserved and app exclusions removed");
    }

    // ------------------------------------------------------------------ 12. sys.services

    [Test]
    public void BloatServices_SkipsSysMainOnHddAndLowRam_DryRun_ApplyVerifyRevert()
    {
        var hddTargets = BloatServicesTweak.GetTargetServices(DesktopWithRamAndCores(32768, 8, 16, DiskMediaType.Hdd));
        Assert.False(hddTargets.Contains(BloatServicesTweak.SysMainService), "SysMain must be skipped on HDD");

        var lowRamTargets = BloatServicesTweak.GetTargetServices(DesktopWithRamAndCores(8192, 8, 16, DiskMediaType.Nvme));
        Assert.False(lowRamTargets.Contains(BloatServicesTweak.SysMainService), "SysMain must be skipped on <16 GB RAM");

        var ssd16GbTargets = BloatServicesTweak.GetTargetServices(DesktopWithRamAndCores(16384, 8, 16, DiskMediaType.Ssd));
        Assert.True(ssd16GbTargets.Contains(BloatServicesTweak.SysMainService), "SysMain included on SSD + >=16 GB RAM");
        Assert.False(ssd16GbTargets.Contains("wuauserv"), "never touches Windows Update");
        Assert.False(ssd16GbTargets.Contains("XblAuthManager"), "never touches Xbox Auth");

        var tweak = new BloatServicesTweak();
        using var env = new TestEnvironment();
        var svcBefore = env.ServiceController.Dump();
        var ctx = Ctx(env);

        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.ServiceController.Mutations);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        Assert.Equal(WindowsServiceStartType.Disabled, env.ServiceController.GetStartType("DiagTrack"));
        Assert.False(env.ServiceController.IsRunning("DiagTrack"));
        Assert.Equal(WindowsServiceStartType.Disabled, env.ServiceController.GetStartType("SysMain"));

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal(svcBefore, env.ServiceController.Dump(), "all services StartType and Running state restored exactly");
    }

    // ------------------------------------------------------------------ 13. sys.cfg.game

    [Test]
    public void PerGameCfg_DryRun_ApplyVerifyRevert()
    {
        var tweak = new PerGameCfgTweak();
        using var env = new TestEnvironment();
        var cmdBefore = env.SystemCommands.Dump();
        var ctx = Ctx(env);

        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.SystemCommands.Mutations);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        Assert.Equal<bool?>(true, env.SystemCommands.GetProcessCfgDisabled("VALORANT-Win64-Shipping.exe"));

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal(cmdBefore, env.SystemCommands.Dump());
    }

    // ------------------------------------------------------------------ 14. sys.vbs.off

    [Test]
    public void VbsToggle_CustomOnly_DryRun_ApplyVerifyRevert()
    {
        var tweak = new VbsToggleTweak();
        Assert.Equal(PresetLevel.CustomOnly, tweak.MinPreset);
        Assert.Equal(RiskLevel.Advanced, tweak.RiskLevel);
        Assert.True(tweak.RequiresReboot);

        using var env = new TestEnvironment();
        env.Registry.Seed(RegHive.LocalMachine, RegistryPaths.DeviceGuard, RegistryPaths.DeviceGuardVbsValue, RegValue.DWord(1));
        env.Registry.Seed(RegHive.LocalMachine, RegistryPaths.HvciScenario, RegistryPaths.HvciEnabledValue, RegValue.DWord(1));
        var regBefore = env.Registry.Dump();
        var cmdBefore = env.SystemCommands.Dump();
        var ctx = Ctx(env);

        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.Registry.WriteCount);
        Assert.Equal(0, env.SystemCommands.Mutations);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        Assert.Equal("off", env.SystemCommands.ReadBcdValue(VbsToggleTweak.BcdKey));
        Assert.Equal(0L, env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.DeviceGuard, RegistryPaths.DeviceGuardVbsValue)?.AsNumber);
        Assert.Equal(0L, env.Registry.GetValue(RegHive.LocalMachine, RegistryPaths.HvciScenario, RegistryPaths.HvciEnabledValue)?.AsNumber);

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal(regBefore, env.Registry.Dump());
        Assert.Equal(cmdBefore, env.SystemCommands.Dump());
    }

    // ------------------------------------------------------------------ 15. Hardware Advisories

    [Test]
    public void HardwareAdvisories_ReportsAllBottlenecks_AndEmptyWhenHealthy()
    {
        var healthyProfile = new HardwareProfile
        {
            Cpu = Profiles.Desktop().Cpu,
            Gpus = new[] { Profiles.Rtx4070 },
            RamTotalMb = 32768,
            RamDimmCount = 2,
            RamConfiguredMhz = 6000,
            RamMaxSpeedMhz = 6000,
            CurrentRefreshHz = 165,
            MaxSupportedRefreshHz = 165,
            Disks = Profiles.Desktop().Disks,
            FormFactor = FormFactor.Desktop,
            PowerSource = PowerSource.Ac,
            Os = Profiles.Desktop().Os,
            ActiveNetwork = Profiles.Ethernet,
        };
        var healthyGpu = new GpuTelemetry(62, 2650, 180, ThrottleReason: null, PcieLinkSummary: "PCIe Gen4 x16", PcieLinkMismatch: false, UtilizationPct: 98, VramUsedMb: 6000, VramTotalMb: 12288);
        Assert.Equal(0, DiagnosticService.BuildHardwareAdvisories(healthyProfile, healthyGpu).Count, "healthy system produces no advisories");

        var bottleneckProfile = new HardwareProfile
        {
            Cpu = Profiles.Desktop().Cpu,
            Gpus = new[] { Profiles.Rtx4070 },
            RamTotalMb = 16384,
            RamDimmCount = 1,
            RamConfiguredMhz = 2133,
            RamMaxSpeedMhz = 3600,
            CurrentRefreshHz = 60,
            MaxSupportedRefreshHz = 144,
            Disks = Profiles.Desktop().Disks,
            FormFactor = FormFactor.Desktop,
            PowerSource = PowerSource.Ac,
            Os = Profiles.Desktop().Os,
            ActiveNetwork = Profiles.Ethernet,
        };
        var throttledGpu = new GpuTelemetry(
            89,
            1650,
            150,
            ThrottleReason: "Quá nhiệt (Thermal) + Giới hạn nguồn (Power Cap)",
            PcieLinkSummary: "PCIe Gen3 x8 (tối đa Gen4 x16)",
            PcieLinkMismatch: true,
            UtilizationPct: 99,
            VramUsedMb: 9500,
            VramTotalMb: 12288);

        var advisories = DiagnosticService.BuildHardwareAdvisories(bottleneckProfile, throttledGpu);
        Assert.Equal(5, advisories.Count, "all 5 hardware/BIOS advisories surfaced");
        Assert.Contains(advisories, a => a.Contains("Single-Channel", StringComparison.Ordinal), "single-channel advisory");
        Assert.Contains(advisories, a => a.Contains("XMP", StringComparison.Ordinal) && a.Contains("2133", StringComparison.Ordinal), "XMP advisory");
        Assert.Contains(advisories, a => a.Contains("60 Hz", StringComparison.Ordinal) && a.Contains("144 Hz", StringComparison.Ordinal), "refresh rate advisory");
        Assert.Contains(advisories, a => a.Contains("PCIe", StringComparison.Ordinal) && a.Contains("Gen3 x8", StringComparison.Ordinal), "PCIe mismatch advisory");
        Assert.Contains(advisories, a => a.Contains("bóp xung", StringComparison.Ordinal) && a.Contains("Thermal", StringComparison.Ordinal), "GPU thermal throttle advisory");

        // End-to-end CaptureAsync + DiagnosticComparer surfaces the rows & advisories cleanly.
        using var env = new TestEnvironment(bottleneckProfile);
        env.Native.Gpu = throttledGpu;
        var diag = new DiagnosticService(env.Services, env.Log);
        var plan = env.Orchestrator.BuildPlan(bottleneckProfile, UserPreset.Balanced);
        var snap = diag.CaptureAsync(bottleneckProfile, plan, UserPreset.Balanced, env.Options).GetAwaiter().GetResult();

        Assert.Equal(5, snap.HardwareAdvisories.Count);
        Assert.True(snap.IsLikelySingleChannel);
        Assert.True(snap.IsRamBelowRatedSpeed);
        Assert.True(snap.IsRefreshRateSuboptimal);
        Assert.True(snap.PcieLinkMismatch);

        var rows = DiagnosticComparer.Compare(snap, null);
        Assert.Contains(rows, r => r.Key == "ramhw" && r.BeforeText.Contains("Single-Channel", StringComparison.Ordinal), "ramhw row present");
        Assert.Contains(rows, r => r.Key == "display" && r.BeforeText.Contains("60 Hz", StringComparison.Ordinal), "display row present");
    }

    // ------------------------------------------------------------------ 16. A-to-Z Audit Regression Tests

    [Test]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void ScheduledTaskXml_ParsesEnabledFalseAndOmittedEnabledAsTrue()
    {
        const string xmlDisabled = """
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Settings><Enabled>false</Enabled></Settings>
            </Task>
            """;
        const string xmlEnabled = """
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Settings><Enabled>true</Enabled></Settings>
            </Task>
            """;
        const string xmlOmitted = """
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy></Settings>
            </Task>
            """;

        Assert.Equal<bool?>(false, GameOptimizer.Core.Platform.WindowsScheduledTaskService.ParseScheduledTaskEnabled(xmlDisabled));
        Assert.Equal<bool?>(true, GameOptimizer.Core.Platform.WindowsScheduledTaskService.ParseScheduledTaskEnabled(xmlEnabled));
        Assert.Equal<bool?>(true, GameOptimizer.Core.Platform.WindowsScheduledTaskService.ParseScheduledTaskEnabled(xmlOmitted));
    }

    [Test]
    public void DynamicTick_RecognizesLocalizedBcdAffirmativeValues()
    {
        var tweak = new DynamicTickTweak();
        using var env = new TestEnvironment();
        var ctx = Ctx(env);

        foreach (var localized in new[] { "Yes", "Có", "Ja", "Oui", "true", "1" })
        {
            env.SystemCommands.BcdValues[DynamicTickTweak.BcdKey] = localized;
            Assert.True(tweak.GetCurrentState(ctx).IsOptimal, $"BCD affirmative '{localized}' should be recognized as optimal");
            Assert.True(tweak.Verify(ctx), $"Verify should pass for localized '{localized}'");
        }

        env.SystemCommands.BcdValues[DynamicTickTweak.BcdKey] = "No";
        Assert.False(tweak.GetCurrentState(ctx).IsOptimal, "'No' must not be considered disabled");
    }

    [Test]
    public void MultiRunMergeSnapshot_DefenderExclusions_ReBar_AndNvmePower_RestoreCleanly()
    {
        using var env = new TestEnvironment();
        var gameA = @"C:\Games\GameA\GameA.exe";
        var gameB = @"C:\Games\GameB\GameB.exe";
        env.Options.GameExecutablePaths.Clear();
        env.Options.GameExecutablePaths.Add(gameA);

        // Pre-existing user Defender exclusion that must survive Restore.
        env.SystemCommands.DefenderExclusions.Add(@"D:\KeepMyDevDir");

        // Seed NVIDIA ReBAR profiles for both games.
        foreach (var (exe, name) in new[] { (gameA, "GameA"), (gameB, "GameB") })
        {
            env.NvApi.SeedGameSetting(exe, NvApiConstants.ReBarEnableId, name, Path.GetFileName(exe), inheritedValue: 0u, localOverride: null);
            env.NvApi.SeedGameSetting(exe, NvApiConstants.ReBarOptionsId, name, Path.GetFileName(exe), inheritedValue: 0u, localOverride: null);
            env.NvApi.SeedGameSetting(exe, NvApiConstants.ReBarSizeLimitId, name, Path.GetFileName(exe), inheritedValue: 0u, localOverride: null);
        }

        // Seed distinct NVMe AC values across two power plans.
        env.Power.Active = PowerGuids.Balanced;
        env.Power.AcValues[(PowerGuids.Balanced, PowerGuids.SubDisk, PowerGuids.NvmeNoppme)] = 1;
        env.Power.AcValues[(PowerGuids.Balanced, PowerGuids.SubDisk, PowerGuids.NvmeIdleTimeout)] = 200;
        env.Power.AcValues[(PowerGuids.HighPerformance, PowerGuids.SubDisk, PowerGuids.NvmeNoppme)] = 1;
        env.Power.AcValues[(PowerGuids.HighPerformance, PowerGuids.SubDisk, PowerGuids.NvmeIdleTimeout)] = 500;

        var powerBefore = env.Power.Dump();
        var cmdBefore = env.SystemCommands.Dump();

        var ids = new[] { DefenderGameExclusionTweak.TweakId, NvidiaPerGameReBarTweak.TweakId, NvmePowerTweak.TweakId };

        // Run 1: GameA + Balanced plan.
        var run1 = env.Run(UserPreset.Custom, dryRun: false, custom: ids);
        Assert.Equal(0, run1.Count(TweakOutcome.Failed), "run 1 clean");
        Assert.True(env.SystemCommands.DefenderExclusions.Contains(@"C:\Games\GameA"));
        Assert.Equal(1u, env.NvApi.ReadGameProfileDword(gameA, NvApiConstants.ReBarEnableId)?.Value);
        Assert.Equal(0u, env.Power.ReadAcValueIndex(PowerGuids.Balanced, PowerGuids.SubDisk, PowerGuids.NvmeIdleTimeout));

        // Run 2: User adds GameB and switches active power plan to HighPerformance.
        env.Options.GameExecutablePaths.Add(gameB);
        env.Power.Active = PowerGuids.HighPerformance;
        var run2 = env.Run(UserPreset.Custom, dryRun: false, custom: ids);
        Assert.Equal(0, run2.Count(TweakOutcome.Failed), "run 2 clean");
        Assert.True(env.SystemCommands.DefenderExclusions.Contains(@"C:\Games\GameB"));
        Assert.Equal(1u, env.NvApi.ReadGameProfileDword(gameB, NvApiConstants.ReBarEnableId)?.Value);
        Assert.Equal(0u, env.Power.ReadAcValueIndex(PowerGuids.HighPerformance, PowerGuids.SubDisk, PowerGuids.NvmeIdleTimeout));

        // Full Restore must revert BOTH runs (GameA + GameB exclusions & ReBAR, Balanced + HighPerformance NVMe) with zero orphans!
        env.Power.Active = PowerGuids.Balanced;
        var restore = env.Orchestrator.Restore(env.Profile, options: env.Options);
        Assert.Equal(0, restore.Count(TweakOutcome.Failed), "restore clean");
        Assert.Equal(cmdBefore, env.SystemCommands.Dump(), "both GameA and GameB Defender exclusions removed; user exclusion kept");
        Assert.Equal<uint?>(null, env.NvApi.ReadGameProfileDword(gameA, NvApiConstants.ReBarEnableId)?.LocalOverride);
        Assert.Equal<uint?>(null, env.NvApi.ReadGameProfileDword(gameB, NvApiConstants.ReBarEnableId)?.LocalOverride);
        Assert.Equal(powerBefore, env.Power.Dump(), "both Balanced and HighPerformance NVMe values restored");
    }

    [Test]
    public void VbsToggle_BcdFailure_FailsFastWithoutMutatingRegistry()
    {
        var tweak = new VbsToggleTweak();
        using var env = new TestEnvironment();
        env.Registry.Seed(RegHive.LocalMachine, RegistryPaths.DeviceGuard, RegistryPaths.DeviceGuardVbsValue, RegValue.DWord(1));
        env.Registry.Seed(RegHive.LocalMachine, RegistryPaths.HvciScenario, RegistryPaths.HvciEnabledValue, RegValue.DWord(1));
        env.SystemCommands.FailWrites = true;

        var regBefore = env.Registry.Dump();
        var res = tweak.Apply(Ctx(env), dryRun: false);
        Assert.Equal(TweakOutcome.Failed, res.Outcome);
        Assert.Equal(0, env.Registry.WriteCount, "registry must not be mutated when BCDEdit fails");
        Assert.Equal(regBefore, env.Registry.Dump());
    }

    [Test]
    public void SingleChannelAndPcieIdle_AvoidFalsePositives()
    {
        var solderedLpddr = Profiles.RyzenLaptop(onBattery: false) with
        {
            RamDimmCount = 1,
            RamFormFactor = 0,
            IsRamSolderedLpddr = true,
        };
        Assert.False(solderedLpddr.IsLikelySingleChannel, "soldered LPDDR must not trigger Single-Channel warning");

        var chipRowNonDimm = Profiles.RyzenLaptop(onBattery: false) with
        {
            RamDimmCount = 1,
            RamFormFactor = 6,
            IsRamSolderedLpddr = false,
        };
        Assert.False(chipRowNonDimm.IsLikelySingleChannel, "non-DIMM/SODIMM form factor must not false-positive");

        var singleSodimm = Profiles.RyzenLaptop(onBattery: false) with
        {
            RamDimmCount = 1,
            RamFormFactor = 12,
            IsRamSolderedLpddr = false,
        };
        Assert.True(singleSodimm.IsLikelySingleChannel, "1-stick SODIMM should flag Single-Channel");

        var singleDimm = Profiles.Desktop() with
        {
            RamDimmCount = 1,
            RamFormFactor = 8,
            IsRamSolderedLpddr = false,
        };
        Assert.True(singleDimm.IsLikelySingleChannel, "1-stick DIMM should flag Single-Channel");

        // Deep idle lane drop (utilPct = 2 < 15) -> must NOT flag PCIe link mismatch.
        var idleDrop = TelemetryFormat.ParseNvidiaSmi("41, 210, 8.5, 0x0000000000000001, 1, 4, 8, 16, 2, 512, 8192");
        Assert.True(idleDrop is not null);
        Assert.False(idleDrop!.PcieLinkMismatch, "deep idle Optimus lane drop must not flag PCIe mismatch");

        // Under load (utilPct = 45 >= 15) with reduced lane width (x8 vs x16) -> MUST flag PCIe mismatch.
        var loadDrop = TelemetryFormat.ParseNvidiaSmi("68, 1950, 145.0, 0x0000000000000000, 4, 4, 8, 16, 45, 4096, 8192");
        Assert.True(loadDrop is not null);
        Assert.True(loadDrop!.PcieLinkMismatch, "reduced lane width under load must flag PCIe mismatch");
    }
}
