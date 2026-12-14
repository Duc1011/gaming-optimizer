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
        Assert.True(tweak.Verify(ctx), "all 8 DRS settings verified");
        Assert.Equal(RiskLevel.Moderate, tweak.RiskLevel, "M6: RiskLevel raised to Moderate");
        Assert.Equal(NvApiConstants.QualityEnhancementsHighPerformance, env.NvApi.BaseSettings[NvApiConstants.QualityEnhancementsId]);
        Assert.Equal(1u, env.NvApi.BaseSettings[NvApiConstants.TexFilterBilinearInAnisoId], "M6: 0x0084CD70 = 1 (Aniso filter opt On)");
        Assert.Equal(0u, env.NvApi.BaseSettings[NvApiConstants.TexFilterDisableTrilinSlopeId], "M6: 0x002ECAF2 = 0 (inverted: Trilinear opt On)");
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
    public void CpuMitigations_LegacyCpuGuard_CustomOnly_DryRun_ApplyVerifyRevert()
    {
        var tweak = new CpuMitigationsTweak();
        Assert.Equal(PresetLevel.CustomOnly, tweak.MinPreset);
        Assert.Equal(RiskLevel.Advanced, tweak.RiskLevel);
        Assert.True(tweak.RequiresReboot);

        // M1: Modern CPUs (including Ryzen 7 6800H) must return Unsupported; legacy CPUs Supported.
        var legacyCases = new[]
        {
            ("Intel(R) Core(TM) i7-8700K CPU @ 3.70GHz", CpuVendor.Intel, false),
            ("11th Gen Intel(R) Core(TM) i5-11400F @ 2.60GHz", CpuVendor.Intel, false),
            ("AMD Ryzen 5 2600 Six-Core Processor", CpuVendor.Amd, false),
            ("AMD Ryzen 5 3600 6-Core Processor", CpuVendor.Amd, false),
            ("AMD Ryzen 7 4800H with Radeon Graphics", CpuVendor.Amd, false),
            ("AMD Ryzen 3 5300U with Radeon Graphics", CpuVendor.Amd, false),
            ("AMD Ryzen 5 5500U with Radeon Graphics", CpuVendor.Amd, false),
            ("AMD Ryzen 7 5700U with Radeon Graphics", CpuVendor.Amd, false),
        };
        foreach (var (name, vendor, hybrid) in legacyCases)
        {
            var cpu = new CpuInfo(name, vendor, 6, 12, hybrid, false, false);
            Assert.True(GameOptimizer.Hardware.HardwareRules.IsLegacyMitigationCpu(cpu), $"expected legacy true for {name}");
        }

        var modernCases = new[]
        {
            ("12th Gen Intel(R) Core(TM) i5-12400F", CpuVendor.Intel, false),
            ("Intel(R) Core(TM) i9-14900K", CpuVendor.Intel, true),
            ("Intel(R) Core(TM) Ultra 7 265K", CpuVendor.Intel, true),
            ("AMD Ryzen 7 6800H with Radeon Graphics", CpuVendor.Amd, false),
            ("AMD Ryzen 5 5600X 6-Core Processor", CpuVendor.Amd, false),
            ("AMD Ryzen 7 5800H with Radeon Graphics", CpuVendor.Amd, false),
            ("AMD Ryzen 7 7800X3D 8-Core Processor", CpuVendor.Amd, false),
            ("AMD Ryzen 7 9800X3D 8-Core Processor", CpuVendor.Amd, false),
        };
        foreach (var (name, vendor, hybrid) in modernCases)
        {
            var cpu = new CpuInfo(name, vendor, 8, 16, hybrid, false, false);
            Assert.False(GameOptimizer.Hardware.HardwareRules.IsLegacyMitigationCpu(cpu), $"expected legacy false for {name}");
        }

        Assert.False(tweak.IsSupported(Profiles.RyzenLaptop(onBattery: false)).Supported, "Ryzen 7 6800H must be unsupported");

        var legacyDesktop = DesktopWithRamAndCores(32768, 8, 16, cpuName: "Intel(R) Core(TM) i7-10700K CPU @ 3.80GHz");
        Assert.True(tweak.IsSupported(legacyDesktop).Supported, "10700K supported");

        using var env = new TestEnvironment(legacyDesktop);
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
        var tweak = new DefenderGameExclusionTweak();
        Assert.Equal(RiskLevel.Advanced, tweak.RiskLevel, "H1: RiskLevel raised to Advanced");

        using var env = new TestEnvironment();
        var rootDrive = Path.GetPathRoot(env.WorkDir)!;
        Assert.False(DefenderGameExclusionTweak.IsSafeExclusionFolder(rootDrive), "never exclude drive root");

        var winDir = Environment.GetEnvironmentVariable("SystemRoot");
        if (!string.IsNullOrEmpty(winDir))
        {
            Assert.False(DefenderGameExclusionTweak.IsSafeExclusionFolder(winDir), "never exclude SystemRoot");
            Assert.False(DefenderGameExclusionTweak.IsSafeExclusionFolder(Path.Combine(winDir, "System32")), "never exclude System32");
            Assert.False(DefenderGameExclusionTweak.IsSafeExclusionFolder(Path.Combine(winDir, "System32", "drivers")), "never exclude subfolders inside SystemRoot");
        }

        // H1: Block exact roots of ProgramFiles, ProgramFilesX86, ProgramData, UserProfile, Desktop, Downloads, Documents, Temp, LocalAppData, AppData.
        var blockedSpecials = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.GetTempPath(),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        };
        foreach (var blocked in blockedSpecials.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            Assert.False(DefenderGameExclusionTweak.IsSafeExclusionFolder(blocked), $"must block root: {blocked}");
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            Assert.False(DefenderGameExclusionTweak.IsSafeExclusionFolder(Path.Combine(userProfile, "Downloads")), "must block Downloads");
        }

        var gameDir = Path.Combine(env.WorkDir, "Games", "Valorant");
        var gameExe = Path.Combine(gameDir, "VALORANT-Win64-Shipping.exe");
        var userDevDir = Path.Combine(env.WorkDir, "MyUserDevFolder");
        Assert.True(DefenderGameExclusionTweak.IsSafeExclusionFolder(gameDir), "dedicated game folder is safe");

        env.Options.GameExecutablePaths.Clear();
        env.Options.GameExecutablePaths.Add(gameExe);
        env.SystemCommands.DefenderExclusions.Add(userDevDir);
        var cmdBefore = env.SystemCommands.Dump();
        var ctx = Ctx(env);

        // H1: GetDefenderExclusions() == null must fail safely without writing or deleting user exclusions.
        env.SystemCommands.SimulateDefenderReadFailure = true;
        Assert.True(tweak.CaptureSnapshot(ctx) is null, "CaptureSnapshot returns null on read failure");
        Assert.Equal(TweakOutcome.Failed, tweak.Apply(ctx, dryRun: false).Outcome, "Apply returns Failed on read failure");
        Assert.Equal(0, env.SystemCommands.Mutations, "no writes on read failure");
        Assert.True(env.SystemCommands.DefenderExclusions.Contains(userDevDir), "existing user exclusion untouched");
        env.SystemCommands.SimulateDefenderReadFailure = false;

        Assert.Equal(TweakOutcome.WouldApply, tweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.SystemCommands.Mutations);

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        Assert.True(env.SystemCommands.DefenderExclusions.Contains(gameDir));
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
        Assert.False(ssd16GbTargets.Contains("DusmSvc"), "M5: DusmSvc must NOT be in BloatServicesTweak");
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
        Assert.Equal(WindowsServiceStartType.Automatic, env.ServiceController.GetStartType("DusmSvc"), "M5: DusmSvc untouched");
        Assert.True(env.ServiceController.IsRunning("DusmSvc"), "M5: DusmSvc stays running");

        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, snap).Outcome);
        Assert.Equal(svcBefore, env.ServiceController.Dump(), "all services StartType and Running state restored exactly");
    }

    // ------------------------------------------------------------------ 13. sys.cfg.game

    [Test]
    public void PerGameCfg_FiltersGenericLaunchers_NotesExeWideScope_DryRun_ApplyVerifyRevert()
    {
        var tweak = new PerGameCfgTweak();
        using var env = new TestEnvironment();
        var realGame = Path.Combine(env.WorkDir, "Games", "Valorant", "VALORANT-Win64-Shipping.exe");
        env.Options.GameExecutablePaths.Clear();
        env.Options.GameExecutablePaths.Add(realGame);
        env.Options.GameExecutablePaths.Add(Path.Combine(env.WorkDir, "Tools", "launcher.exe"));
        env.Options.GameExecutablePaths.Add(Path.Combine(env.WorkDir, "Tools", "setup_game.exe"));
        env.Options.GameExecutablePaths.Add(Path.Combine(env.WorkDir, "Tools", "updater.exe"));
        env.Options.GameExecutablePaths.Add(Path.Combine(env.WorkDir, "Tools", "unins000.exe"));
        env.Options.GameExecutablePaths.Add(Path.Combine(env.WorkDir, "Browser", "chrome.exe"));

        var cmdBefore = env.SystemCommands.Dump();
        var ctx = Ctx(env);

        var dry = tweak.Apply(ctx, dryRun: true);
        Assert.Equal(TweakOutcome.WouldApply, dry.Outcome);
        Assert.Equal(0, env.SystemCommands.Mutations);
        Assert.Equal(1, dry.Changes.Count, "only real game exe included; launchers/installers/chrome filtered");
        Assert.Contains(dry.Changes, c => c.Target.Contains("áp dụng cho mọi tiến trình tên", StringComparison.Ordinal), "H3: PlannedChange explains exe-name-wide scope");

        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.True(tweak.Verify(ctx));
        Assert.Equal<bool?>(true, env.SystemCommands.GetProcessCfgDisabled("VALORANT-Win64-Shipping.exe"));
        Assert.Equal<bool?>(false, env.SystemCommands.GetProcessCfgDisabled("launcher.exe"));
        Assert.Equal<bool?>(false, env.SystemCommands.GetProcessCfgDisabled("setup_game.exe"));
        Assert.Equal<bool?>(false, env.SystemCommands.GetProcessCfgDisabled("updater.exe"));
        Assert.Equal<bool?>(false, env.SystemCommands.GetProcessCfgDisabled("unins000.exe"));
        Assert.Equal<bool?>(false, env.SystemCommands.GetProcessCfgDisabled("chrome.exe"));
        Assert.Contains(env.Log.Entries, e => e.Message.Contains("launcher.exe", StringComparison.OrdinalIgnoreCase), "H3: skipped generic exe logged");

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
        Assert.False(advisories.Any(a => a.Contains("+10", StringComparison.Ordinal) || a.Contains("+5", StringComparison.Ordinal) || a.Contains("–35%", StringComparison.Ordinal) || a.Contains("–15%", StringComparison.Ordinal)), "L1: advisories must not contain unverified FPS percentage claims");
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
        var gameADir = Path.Combine(env.WorkDir, "Games", "GameA");
        var gameBDir = Path.Combine(env.WorkDir, "Games", "GameB");
        var gameA = Path.Combine(gameADir, "GameA.exe");
        var gameB = Path.Combine(gameBDir, "GameB.exe");
        var keepUserDir = Path.Combine(env.WorkDir, "KeepMyDevDir");
        env.Options.GameExecutablePaths.Clear();
        env.Options.GameExecutablePaths.Add(gameA);

        // Pre-existing user Defender exclusion that must survive Restore.
        env.SystemCommands.DefenderExclusions.Add(keepUserDir);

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
        Assert.True(env.SystemCommands.DefenderExclusions.Contains(gameADir));
        Assert.Equal(1u, env.NvApi.ReadGameProfileDword(gameA, NvApiConstants.ReBarEnableId)?.Value);
        Assert.Equal(0u, env.Power.ReadAcValueIndex(PowerGuids.Balanced, PowerGuids.SubDisk, PowerGuids.NvmeIdleTimeout));

        // Run 2: User adds GameB and switches active power plan to HighPerformance.
        env.Options.GameExecutablePaths.Add(gameB);
        env.Power.Active = PowerGuids.HighPerformance;
        var run2 = env.Run(UserPreset.Custom, dryRun: false, custom: ids);
        Assert.Equal(0, run2.Count(TweakOutcome.Failed), "run 2 clean");
        Assert.True(env.SystemCommands.DefenderExclusions.Contains(gameBDir));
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

    [Test]
    public void BitLockerGuard_SuspendsBeforeBcdWrites_AndAbortsOnFailure_AndNormalizesLocalizedSnapshot()
    {
        // H2: DynamicTickTweak + BitLocker active -> suspends BitLocker on Apply and Revert; aborts on suspend failure.
        var dynTweak = new DynamicTickTweak();
        using var env = new TestEnvironment();
        env.SystemCommands.BitLockerProtected = true;
        env.SystemCommands.BcdValues[DynamicTickTweak.BcdKey] = "Không"; // localized Vietnamese "no"
        var ctx = Ctx(env);

        // DryRun must NEVER suspend BitLocker.
        Assert.Equal(TweakOutcome.WouldApply, dynTweak.Apply(ctx, dryRun: true).Outcome);
        Assert.Equal(0, env.SystemCommands.BitLockerSuspendCalls, "DryRun must not suspend BitLocker");

        // Suspend failure must abort BEFORE writing BCD.
        env.SystemCommands.SuspendBitLockerSucceeds = false;
        Assert.Equal(TweakOutcome.Failed, dynTweak.Apply(ctx, dryRun: false).Outcome);
        Assert.Equal(1, env.SystemCommands.BitLockerSuspendCalls);
        Assert.Equal("Không", env.SystemCommands.ReadBcdValue(DynamicTickTweak.BcdKey), "BCD untouched when suspend fails");

        // Suspend succeeds -> snapshot normalizes "Không" to "no", Apply writes "yes", Revert suspends again and writes "no".
        env.SystemCommands.SuspendBitLockerSucceeds = true;
        var snap = dynTweak.CaptureSnapshot(ctx)!;
        Assert.Equal("no", snap.Data["PrevValue"], "localized 'Không' normalized to 'no' in snapshot");
        Assert.Equal(TweakOutcome.Applied, dynTweak.Apply(ctx, dryRun: false).Outcome);
        Assert.Equal(2, env.SystemCommands.BitLockerSuspendCalls);
        Assert.Equal("yes", env.SystemCommands.ReadBcdValue(DynamicTickTweak.BcdKey));

        Assert.Equal(TweakOutcome.Reverted, dynTweak.Revert(ctx, snap).Outcome);
        Assert.Equal(3, env.SystemCommands.BitLockerSuspendCalls, "BitLocker suspended again before Revert BCD write");
        Assert.Equal("no", env.SystemCommands.ReadBcdValue(DynamicTickTweak.BcdKey), "reverted using normalized 'no'");

        // H2: VbsToggleTweak + BitLocker suspend failure -> 0 BCD writes AND 0 Registry writes!
        var vbsTweak = new VbsToggleTweak();
        using var vbsEnv = new TestEnvironment();
        vbsEnv.Registry.Seed(RegHive.LocalMachine, RegistryPaths.DeviceGuard, RegistryPaths.DeviceGuardVbsValue, RegValue.DWord(1));
        vbsEnv.Registry.Seed(RegHive.LocalMachine, RegistryPaths.HvciScenario, RegistryPaths.HvciEnabledValue, RegValue.DWord(1));
        vbsEnv.SystemCommands.BitLockerProtected = true;
        vbsEnv.SystemCommands.SuspendBitLockerSucceeds = false;
        var regBefore = vbsEnv.Registry.Dump();

        Assert.Equal(TweakOutcome.Failed, vbsTweak.Apply(Ctx(vbsEnv), dryRun: false).Outcome);
        Assert.Equal(0, vbsEnv.Registry.WriteCount, "VBS must not write Registry when BitLocker suspend fails");
        Assert.Equal(regBefore, vbsEnv.Registry.Dump());
        Assert.True(vbsEnv.SystemCommands.ReadBcdValue(VbsToggleTweak.BcdKey) is null, "VBS must not write BCD when BitLocker suspend fails");

        // When suspend succeeds on VbsToggleTweak, Apply & Revert both suspend BitLocker cleanly.
        vbsEnv.SystemCommands.SuspendBitLockerSucceeds = true;
        var vbsSnap = vbsTweak.CaptureSnapshot(Ctx(vbsEnv))!;
        Assert.Equal(TweakOutcome.Applied, vbsTweak.Apply(Ctx(vbsEnv), dryRun: false).Outcome);
        Assert.Equal(2, vbsEnv.SystemCommands.BitLockerSuspendCalls);
        Assert.Equal(TweakOutcome.Reverted, vbsTweak.Revert(Ctx(vbsEnv), vbsSnap).Outcome);
        Assert.Equal(3, vbsEnv.SystemCommands.BitLockerSuspendCalls);
    }

    [Test]
    public void NvidiaPerGameReBar_SkipsAndLogsGenericLaunchersAndNonGames()
    {
        var tweak = new NvidiaPerGameReBarTweak();
        using var env = new TestEnvironment(Profiles.Desktop(gpu: Profiles.Rtx4070));
        var launcher = Path.Combine(env.WorkDir, "Tools", "launcher.exe");
        var setup = Path.Combine(env.WorkDir, "Tools", "setup.exe");
        var updater = Path.Combine(env.WorkDir, "Tools", "updater.exe");
        var unins = Path.Combine(env.WorkDir, "Tools", "unins000.exe");
        var chrome = Path.Combine(env.WorkDir, "Browser", "chrome.exe");

        env.Options.GameExecutablePaths.Clear();
        foreach (var p in new[] { launcher, setup, updater, unins, chrome })
        {
            env.Options.GameExecutablePaths.Add(p);
            env.NvApi.SeedGameSetting(p, NvApiConstants.ReBarEnableId, "Bad", Path.GetFileName(p), 0u, null);
        }

        var res = tweak.Apply(Ctx(env), dryRun: false);
        Assert.Equal(TweakOutcome.Skipped, res.Outcome, "all generic launchers/non-games skipped");
        Assert.Equal(0, env.NvApi.GameMutations, "zero NVAPI writes for filtered exes");
        Assert.Contains(env.Log.Entries, e => e.Message.Contains("launcher.exe", StringComparison.OrdinalIgnoreCase), "H3: skipped launcher logged");
        Assert.Contains(env.Log.Entries, e => e.Message.Contains("chrome.exe", StringComparison.OrdinalIgnoreCase), "H3: skipped chrome logged");
    }

    [Test]
    public void VbsToggle_AntiCheatGuard_PolicyGuard_AndRuntimeVbsStateCheck()
    {
        var tweak = new VbsToggleTweak();

        // M2: Riot Vanguard / FACEIT AC skips unless ForceVbsWithAntiCheat == true.
        using var envAc = new TestEnvironment();
        envAc.ServiceController.Seed("vgc", WindowsServiceStartType.Manual, running: false);
        envAc.ServiceController.Seed("FACEIT", WindowsServiceStartType.Manual, running: false);
        var skipped = tweak.Apply(Ctx(envAc), dryRun: false);
        Assert.Equal(TweakOutcome.Skipped, skipped.Outcome, "skips when vgc/FACEIT detected without ForceVbsWithAntiCheat");
        Assert.True(skipped.Message.Contains("Vanguard", StringComparison.Ordinal) && skipped.Message.Contains("FACEIT", StringComparison.Ordinal), skipped.Message);
        Assert.Equal(0, envAc.Registry.WriteCount);

        envAc.Options.ForceVbsWithAntiCheat = true;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(Ctx(envAc), dryRun: false).Outcome, "ForceVbsWithAntiCheat allows Apply");

        // M2: DeviceGuard Group Policy lock skips without writing.
        using var envPol = new TestEnvironment();
        envPol.Registry.Seed(RegHive.LocalMachine, RegistryPaths.DeviceGuardPolicy, "EnableVirtualizationBasedSecurity", RegValue.DWord(1));
        var polState = tweak.GetCurrentState(Ctx(envPol));
        Assert.False(polState.IsOptimal);
        Assert.True(polState.Summary.Contains("do chính sách quản lý", StringComparison.Ordinal), polState.Summary);
        Assert.Equal(TweakOutcome.Skipped, tweak.Apply(Ctx(envPol), dryRun: false).Outcome);
        Assert.Equal(0, envPol.Registry.WriteCount);

        // M2: GetCurrentState checks real Profile.VbsRunning / HvciRunning (not just registry/BCD).
        var vbsActiveProfile = Profiles.Desktop() with { VbsRunning = true, HvciRunning = true };
        using var envRunning = new TestEnvironment(vbsActiveProfile);
        envRunning.SystemCommands.BcdValues[VbsToggleTweak.BcdKey] = "off";
        envRunning.Registry.Seed(RegHive.LocalMachine, RegistryPaths.DeviceGuard, RegistryPaths.DeviceGuardVbsValue, RegValue.DWord(0));
        envRunning.Registry.Seed(RegHive.LocalMachine, RegistryPaths.HvciScenario, RegistryPaths.HvciEnabledValue, RegValue.DWord(0));
        var runningState = tweak.GetCurrentState(Ctx(envRunning));
        Assert.False(runningState.IsOptimal, "cannot be optimal while VbsRunning/HvciRunning is still true");
        Assert.True(runningState.Summary.Contains("chờ khởi động lại", StringComparison.Ordinal), runningState.Summary);
    }

    [Test]
    public void BitLockerStatusNull_TriesSuspend_FailsClosedWhenSuspendFails_AndSucceedsWhenSuspendWorks()
    {
        // Fix 1: Unknown BitLocker status (null) must fail-closed if Suspend-BitLocker fails on BOTH Apply & Revert.
        var dynTweak = new DynamicTickTweak();
        using var env = new TestEnvironment();
        env.SystemCommands.BitLockerProtected = null;
        env.SystemCommands.SuspendBitLockerSucceeds = false;
        env.SystemCommands.BcdValues[DynamicTickTweak.BcdKey] = "no";
        var ctx = Ctx(env);

        var dynFail = dynTweak.Apply(ctx, dryRun: false);
        Assert.Equal(TweakOutcome.Failed, dynFail.Outcome);
        Assert.True(dynFail.Message.Contains("Không xác định được trạng thái BitLocker — hủy ghi BCD", StringComparison.Ordinal), dynFail.Message);
        Assert.Equal(1, env.SystemCommands.BitLockerSuspendCalls);
        Assert.Equal("no", env.SystemCommands.ReadBcdValue(DynamicTickTweak.BcdKey), "BCD untouched when null BitLocker cannot suspend");

        env.SystemCommands.SuspendBitLockerSucceeds = true;
        var dynSnap = dynTweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, dynTweak.Apply(ctx, dryRun: false).Outcome);
        Assert.Equal(2, env.SystemCommands.BitLockerSuspendCalls);
        Assert.Equal("yes", env.SystemCommands.ReadBcdValue(DynamicTickTweak.BcdKey));

        // Revert must also fail-closed when status is null and suspend fails.
        env.SystemCommands.SuspendBitLockerSucceeds = false;
        var dynRevFail = dynTweak.Revert(ctx, dynSnap);
        Assert.Equal(TweakOutcome.Failed, dynRevFail.Outcome);
        Assert.True(dynRevFail.Message.Contains("Không xác định được trạng thái BitLocker — hủy ghi BCD", StringComparison.Ordinal), dynRevFail.Message);
        Assert.Equal("yes", env.SystemCommands.ReadBcdValue(DynamicTickTweak.BcdKey));

        env.SystemCommands.SuspendBitLockerSucceeds = true;
        Assert.Equal(TweakOutcome.Reverted, dynTweak.Revert(ctx, dynSnap).Outcome);
        Assert.Equal("no", env.SystemCommands.ReadBcdValue(DynamicTickTweak.BcdKey));

        // Same fail-closed check for VbsToggleTweak (Apply & Revert).
        var vbsTweak = new VbsToggleTweak();
        using var vbsEnv = new TestEnvironment();
        vbsEnv.Registry.Seed(RegHive.LocalMachine, RegistryPaths.DeviceGuard, RegistryPaths.DeviceGuardVbsValue, RegValue.DWord(1));
        vbsEnv.Registry.Seed(RegHive.LocalMachine, RegistryPaths.HvciScenario, RegistryPaths.HvciEnabledValue, RegValue.DWord(1));
        vbsEnv.SystemCommands.BitLockerProtected = null;
        vbsEnv.SystemCommands.SuspendBitLockerSucceeds = false;
        var vbsCtx = Ctx(vbsEnv);

        var vbsFail = vbsTweak.Apply(vbsCtx, dryRun: false);
        Assert.Equal(TweakOutcome.Failed, vbsFail.Outcome);
        Assert.True(vbsFail.Message.Contains("Không xác định được trạng thái BitLocker — hủy ghi BCD", StringComparison.Ordinal), vbsFail.Message);
        Assert.Equal(0, vbsEnv.Registry.WriteCount, "VBS must not write Registry when null BitLocker suspend fails");

        vbsEnv.SystemCommands.SuspendBitLockerSucceeds = true;
        var vbsSnap = vbsTweak.CaptureSnapshot(vbsCtx)!;
        Assert.Equal(TweakOutcome.Applied, vbsTweak.Apply(vbsCtx, dryRun: false).Outcome);

        vbsEnv.SystemCommands.SuspendBitLockerSucceeds = false;
        var vbsRevFail = vbsTweak.Revert(vbsCtx, vbsSnap);
        Assert.Equal(TweakOutcome.Failed, vbsRevFail.Outcome);
        Assert.True(vbsRevFail.Message.Contains("Không xác định được trạng thái BitLocker — hủy ghi BCD", StringComparison.Ordinal), vbsRevFail.Message);
        Assert.Equal("off", vbsEnv.SystemCommands.ReadBcdValue(VbsToggleTweak.BcdKey));

        vbsEnv.SystemCommands.SuspendBitLockerSucceeds = true;
        Assert.Equal(TweakOutcome.Reverted, vbsTweak.Revert(vbsCtx, vbsSnap).Outcome);
    }

    [Test]
    public void DefenderExclusions_BlocksRelocatedDownloadsFolderFromKnownFolderPath()
    {
        // Fix 2: Relocated Downloads folder (e.g., on D:\ or another root) must be blocked by SHGetKnownFolderPath.
        using var env = new TestEnvironment();
        var relocatedDownloads = Path.Combine(env.WorkDir, "MovedDownloads");
        var gameSubfolder = Path.Combine(relocatedDownloads, "MyGame");
        Directory.CreateDirectory(gameSubfolder);

        var prevResolver = DefenderGameExclusionTweak.DownloadsFolderResolver;
        try
        {
            DefenderGameExclusionTweak.DownloadsFolderResolver = () => relocatedDownloads;
            Assert.False(DefenderGameExclusionTweak.IsSafeExclusionFolder(relocatedDownloads), "relocated Downloads root must be blocked");
            Assert.False(DefenderGameExclusionTweak.IsSafeExclusionFolder(relocatedDownloads + Path.DirectorySeparatorChar), "trailing slash must still be blocked");
            Assert.True(DefenderGameExclusionTweak.IsSafeExclusionFolder(gameSubfolder), "specific game subfolder inside Downloads remains allowed");
        }
        finally
        {
            DefenderGameExclusionTweak.DownloadsFolderResolver = prevResolver;
        }
    }

    [Test]
    public void NvidiaDrsPerf_Revert_SkipsMissingLegacySnapshotKeys_PreservingUserValue()
    {
        // Fix 3: Legacy snapshots missing a newly added target (e.g. DisableTrilinSlope) must skip that target
        // rather than calling RestoreBaseProfileDefault and wiping user-configured NVIDIA settings.
        var tweak = new NvidiaDrsPerfTweak();
        using var env = new TestEnvironment(Profiles.Desktop(gpu: Profiles.Rtx4070));
        var ctx = Ctx(env);

        // User had manually set Trilinear Opt (DisableTrilinSlope = 1) and QualityEnhancements = 0,
        // while OglThreadControl was originally at driver default (captured as empty-string sentinel).
        env.NvApi.BaseSettings[NvApiConstants.TexFilterDisableTrilinSlopeId] = 1u;
        env.NvApi.BaseSettings[NvApiConstants.QualityEnhancementsId] = 0x14u;
        env.NvApi.BaseSettings[NvApiConstants.OglThreadControlId] = 1u;

        // Legacy snapshot captured before DisableTrilinSlope existed:
        var legacySnap = new TweakSnapshot { TweakId = NvidiaDrsPerfTweak.TweakId };
        legacySnap.Data["Captured"] = "1";
        legacySnap.Data["QualityEnhancements"] = "0"; // numeric -> restore to 0
        legacySnap.Data["OglThreadControl"] = "";    // captured default sentinel -> RestoreBaseProfileDefault
        // "DisableTrilinSlope" intentionally omitted!

        var res = tweak.Revert(ctx, legacySnap);
        Assert.Equal(TweakOutcome.Reverted, res.Outcome, res.Message);
        Assert.Equal(1u, env.NvApi.BaseSettings[NvApiConstants.TexFilterDisableTrilinSlopeId], "missing key in legacy snapshot must NOT be reset");
        Assert.Equal(0u, env.NvApi.BaseSettings[NvApiConstants.QualityEnhancementsId], "captured numeric key restored to 0");
        Assert.False(env.NvApi.BaseSettings.ContainsKey(NvApiConstants.OglThreadControlId), "captured default sentinel restored to driver default");

        // Fresh CaptureSnapshot records all targets (including empty string for unset ones) so normal Revert resets all applied keys.
        env.NvApi.BaseSettings.Clear();
        var freshSnap = tweak.CaptureSnapshot(ctx)!;
        Assert.True(freshSnap.Data.ContainsKey("DisableTrilinSlope"));
        Assert.Equal(string.Empty, freshSnap.Data["DisableTrilinSlope"]);
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, dryRun: false).Outcome);
        Assert.Equal(TweakOutcome.Reverted, tweak.Revert(ctx, freshSnap).Outcome);
        Assert.False(env.NvApi.BaseSettings.ContainsKey(NvApiConstants.TexFilterDisableTrilinSlopeId), "fresh snapshot reverts newly applied key to default");
    }
}
