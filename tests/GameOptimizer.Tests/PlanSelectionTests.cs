using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Hardware;

namespace GameOptimizer.Tests;

/// <summary>HardwareProfile → correct tweak set (AI.md §7: Laptop vs Desktop, NVIDIA vs AMD, SSD vs HDD).</summary>
public sealed class PlanSelectionTests
{
    private static readonly IReadOnlyList<GameOptimizer.Core.Contracts.ITweak> Catalog = TweakCatalog.CreateDefault();

    private static TweakPlanItem Item(HardwareProfile p, UserPreset preset, string id, IReadOnlyCollection<string>? custom = null) =>
        TweakOrchestrator.BuildPlan(Catalog, p, preset, custom).Single(i => i.Tweak.Id == id);

    [Test]
    public void LaptopOnBattery_NeverTouchesPowerPlanOrThrottling()
    {
        var p = Profiles.Laptop(onBattery: true);
        foreach (var preset in new[] { UserPreset.Balanced, UserPreset.Competitive })
        {
            Assert.False(Item(p, preset, "cpu.powerplan").Selected, $"power plan selected on battery ({preset})");
            Assert.False(Item(p, preset, "cpu.powerthrottling").Selected, $"throttling selected on battery ({preset})");
        }

        Assert.False(Item(p, UserPreset.Custom, "cpu.powerplan", new[] { "cpu.powerplan" }).Selected, "custom must still respect battery");
    }

    [Test]
    public void LaptopOnAc_PowerPlanOnlyInEsports()
    {
        var p = Profiles.Laptop(onBattery: false);
        Assert.False(Item(p, UserPreset.Balanced, "cpu.powerplan").Selected, "laptop balanced should keep plan");
        Assert.True(Item(p, UserPreset.Competitive, "cpu.powerplan").Selected, "laptop on AC esports should switch plan");
    }

    [Test]
    public void Desktop_BalancedSwitchesPlan_HybridAndDualCcdX3DStayBalanced()
    {
        var amd = Profiles.Desktop();
        var intelHybrid = Profiles.Desktop(cpu: "Intel(R) Core(TM) i7-14700K", hybrid: true);
        Assert.True(Item(amd, UserPreset.Balanced, "cpu.powerplan").Selected, "desktop balanced");
        Assert.Equal(GameOptimizer.Core.Constants.PowerGuids.HighPerformance, GameOptimizer.Tweaks.Cpu.PowerPlanTweak.DesiredTemplate(amd, UserPreset.Balanced));
        Assert.Equal(GameOptimizer.Core.Constants.PowerGuids.UltimatePerformance, GameOptimizer.Tweaks.Cpu.PowerPlanTweak.DesiredTemplate(amd, UserPreset.Competitive));
        Assert.Equal(GameOptimizer.Core.Constants.PowerGuids.Balanced, GameOptimizer.Tweaks.Cpu.PowerPlanTweak.DesiredTemplate(intelHybrid, UserPreset.Balanced));
        Assert.Equal(GameOptimizer.Core.Constants.PowerGuids.Balanced, GameOptimizer.Tweaks.Cpu.PowerPlanTweak.DesiredTemplate(intelHybrid, UserPreset.Competitive));
    }

    [Test]
    public void DualCcdX3D_KeepsBalancedPlan_IncludingMobileX3D_SingleCcdDoesNot()
    {
        var dual7950 = Profiles.Desktop(cpu: "AMD Ryzen 9 7950X3D 16-Core Processor");
        var dual7945 = Profiles.Desktop(cpu: "AMD Ryzen 9 7945HX3D with Radeon Graphics");
        var dual9955 = Profiles.Desktop(cpu: "AMD Ryzen 9 9955HX3D 16-Core Processor");
        var single = Profiles.Desktop(cpu: "AMD Ryzen 7 9800X3D 8-Core Processor");
        Assert.False(Item(dual7950, UserPreset.Competitive, "cpu.powerplan").Supported, "7950X3D must keep Balanced");
        Assert.False(Item(dual7945, UserPreset.Competitive, "cpu.powerplan").Supported, "7945HX3D must keep Balanced");
        Assert.False(Item(dual9955, UserPreset.Competitive, "cpu.powerplan").Supported, "9955HX3D must keep Balanced");
        Assert.True(Item(single, UserPreset.Competitive, "cpu.powerplan").Supported, "9800X3D is single-CCD");
    }

    [Test]
    public void CoreParkingAndPowerThrottling_BlockedOnHybridDualCcdAndLaptop()
    {
        var stdDesktop = Profiles.Desktop();
        var hybrid = Profiles.Desktop(cpu: "Intel(R) Core(TM) i7-14700K", hybrid: true);
        var dualX3D = Profiles.Desktop(cpu: "AMD Ryzen 9 9950X3D");
        var laptopAc = Profiles.Laptop(onBattery: false);

        Assert.True(Item(stdDesktop, UserPreset.Competitive, "cpu.coreparking").Selected, "standard desktop AC supports core parking");
        Assert.True(Item(stdDesktop, UserPreset.Competitive, "cpu.powerthrottling").Selected, "standard desktop AC supports power throttling");
        Assert.False(Item(stdDesktop, UserPreset.Balanced, "cpu.powerthrottling").Selected, "power throttling is Competitive only");

        Assert.False(Item(hybrid, UserPreset.Competitive, "cpu.coreparking").Supported, "core parking blocked on Intel Hybrid");
        Assert.False(Item(hybrid, UserPreset.Competitive, "cpu.powerthrottling").Supported, "power throttling blocked on Intel Hybrid");
        Assert.False(Item(dualX3D, UserPreset.Competitive, "cpu.coreparking").Supported, "core parking blocked on Dual-CCD X3D");
        Assert.False(Item(laptopAc, UserPreset.Competitive, "cpu.coreparking").Supported, "core parking blocked on laptop");
        Assert.False(Item(laptopAc, UserPreset.Competitive, "cpu.powerthrottling").Supported, "power throttling blocked on laptop");
    }

    [Test]
    public void HddOnly_SkipsTrim_SsdIncludesIt()
    {
        Assert.False(Item(Profiles.Desktop(disk: DiskMediaType.Hdd), UserPreset.Balanced, "sys.trim").Selected, "HDD should skip TRIM");
        Assert.True(Item(Profiles.Desktop(disk: DiskMediaType.Ssd), UserPreset.Balanced, "sys.trim").Selected, "SSD should include TRIM");
    }

    [Test]
    public void NetworkTweaks_AndStandby_AreExcludedFromFpsPresets_AndSupportMatchesAdapter()
    {
        var wifi = Profiles.Desktop(nic: Profiles.Wifi);
        var eth = Profiles.Desktop(nic: Profiles.Ethernet);

        foreach (var profile in new[] { wifi, eth })
        {
            foreach (var preset in new[] { UserPreset.Balanced, UserPreset.Competitive })
            {
                var plan = TweakOrchestrator.BuildPlan(Catalog, profile, preset);
                foreach (var item in plan.Where(i => i.Tweak.Id.StartsWith("net.", StringComparison.Ordinal)))
                {
                    Assert.False(item.Selected, $"{item.Tweak.Id} must not be auto-selected in {preset} FPS preset");
                }

                Assert.False(plan.Single(i => i.Tweak.Id == "mem.standby").Selected, $"mem.standby must be CustomOnly (not {preset})");
            }
        }

        Assert.True(Item(wifi, UserPreset.Custom, "net.wifipower", new[] { "net.wifipower" }).Selected, "wifi power supported on wifi");
        Assert.False(Item(wifi, UserPreset.Custom, "net.nicpower", new[] { "net.nicpower" }).Selected, "no ethernet power tweak on wifi");
        Assert.True(Item(eth, UserPreset.Custom, "net.nicpower", new[] { "net.nicpower" }).Selected, "ethernet power supported on ethernet");
        Assert.False(Item(eth, UserPreset.Custom, "net.wifipower", new[] { "net.wifipower" }).Selected, "no wifi tweak on ethernet");
    }

    [Test]
    public void Hags_IsCustomOnly_RejectsRx5000And6000_AndHagsOffOnlyAutoSelectsLowVramNonDlssFg()
    {
        var rtx4070 = Profiles.Desktop(gpu: Profiles.Rtx4070, currentHagsEnabled: true);
        var rtx4060_8 = Profiles.Desktop(gpu: Profiles.Rtx4060_8Gb, currentHagsEnabled: true);
        var rtx3060Ti_8 = Profiles.Desktop(gpu: Profiles.Rtx3060Ti_8Gb, currentHagsEnabled: true);
        var rx6700 = Profiles.Desktop(gpu: Profiles.Rx6700Xt, currentHagsEnabled: true);
        var rx7800 = Profiles.Desktop(gpu: Profiles.Rx7800Xt, currentHagsEnabled: true);

        // gpu.hags: CustomOnly everywhere, rejects RX 5000/6000 & iGPU & Win10 < 2004.
        Assert.False(Item(rtx4070, UserPreset.Balanced, "gpu.hags").Selected, "HAGS not in Balanced");
        Assert.False(Item(rtx4070, UserPreset.Competitive, "gpu.hags").Selected, "HAGS demoted to CustomOnly");
        Assert.True(Item(rtx4070, UserPreset.Custom, "gpu.hags", new[] { "gpu.hags" }).Selected, "RTX 4070 supports HAGS in Custom");
        Assert.True(Item(rx7800, UserPreset.Custom, "gpu.hags", new[] { "gpu.hags" }).Selected, "RX 7800 XT supports HAGS in Custom");
        Assert.False(Item(rx6700, UserPreset.Custom, "gpu.hags", new[] { "gpu.hags" }).Supported, "RX 6000 rejected for HAGS");
        Assert.False(Item(Profiles.Desktop(gpu: new GpuInfo("AMD Radeon RX 5700 XT", GpuVendor.Amd, @"PCI\VEN_1002&DEV_731F", "31", false, 8192)), UserPreset.Custom, "gpu.hags", new[] { "gpu.hags" }).Supported, "RX 5000 rejected for HAGS");
        Assert.False(Item(Profiles.Desktop(gpu: Profiles.RadeonIgpu), UserPreset.Custom, "gpu.hags", new[] { "gpu.hags" }).Supported, "iGPU only → no HAGS");
        Assert.False(Item(Profiles.Desktop(build: 18363), UserPreset.Custom, "gpu.hags", new[] { "gpu.hags" }).Supported, "Win10 1909 → no HAGS");

        // gpu.hags.off: auto-selected in Competitive ONLY when !SupportsDlssFrameGen && HagsRiskLowVram.
        Assert.True(Item(rtx3060Ti_8, UserPreset.Competitive, "gpu.hags.off").Selected, "RTX 3060 Ti 8GB auto-disables HAGS in Competitive");
        Assert.False(Item(rtx3060Ti_8, UserPreset.Balanced, "gpu.hags.off").Selected, "HAGS off not in Balanced");
        Assert.False(Item(rtx4060_8, UserPreset.Competitive, "gpu.hags.off").Selected, "RTX 4060 8GB supports DLSS FG → never auto-disabled");
        Assert.True(Item(rtx4060_8, UserPreset.Custom, "gpu.hags.off", new[] { "gpu.hags.off" }).Selected, "RTX 4060 8GB can opt-in HAGS off in Custom");
        Assert.False(Item(rtx4070, UserPreset.Competitive, "gpu.hags.off").Selected, "RTX 4070 12GB never auto-disabled");
        Assert.False(Item(rtx4070, UserPreset.Custom, "gpu.hags.off", new[] { "gpu.hags.off" }).Supported, "RTX 4070 12GB >8GB DLSS FG not suggested to turn off");
        Assert.False(Item(rx6700, UserPreset.Competitive, "gpu.hags.off").Selected, "RX 6700 XT 12GB not low VRAM → CustomOnly");
        Assert.True(Item(rx6700, UserPreset.Custom, "gpu.hags.off", new[] { "gpu.hags.off" }).Selected, "RX 6700 XT can opt-in HAGS off in Custom");
    }

    [Test]
    public void GlobalTimer_IsCompetitiveOnWin11_22H2_AcOnly()
    {
        Assert.True(Item(Profiles.Desktop(build: 22621), UserPreset.Competitive, "cpu.globaltimer").Selected, "Win11 22H2 AC Competitive");
        Assert.False(Item(Profiles.Desktop(build: 22621), UserPreset.Balanced, "cpu.globaltimer").Selected, "not in Balanced");
        Assert.False(Item(Profiles.Desktop(build: 19045), UserPreset.Competitive, "cpu.globaltimer").Supported, "Win10 unsupported");
        Assert.False(Item(Profiles.Laptop(onBattery: true), UserPreset.Competitive, "cpu.globaltimer").Supported, "battery unsupported");
    }

    [Test]
    public void Presets_AreNested_AndCustomOnlyNeverAutoSelected()
    {
        var p = Profiles.Desktop();
        var balanced = TweakOrchestrator.BuildPlan(Catalog, p, UserPreset.Balanced).Where(i => i.Selected).Select(i => i.Tweak.Id).ToHashSet();
        var competitive = TweakOrchestrator.BuildPlan(Catalog, p, UserPreset.Competitive).Where(i => i.Selected).Select(i => i.Tweak.Id).ToHashSet();
        Assert.True(balanced.IsSubsetOf(competitive), "Balanced must be a subset of Esports");
        Assert.True(competitive.Count > balanced.Count, "Esports adds tweaks");

        foreach (var item in TweakOrchestrator.BuildPlan(Catalog, p, UserPreset.Competitive))
        {
            if (item.Tweak.MinPreset == PresetLevel.CustomOnly)
            {
                Assert.False(item.Selected, $"{item.Tweak.Id} is CustomOnly but was auto-selected");
            }

            if (item.Tweak.RiskLevel == RiskLevel.Advanced)
            {
                Assert.False(item.Selected, $"{item.Tweak.Id} is Advanced but in a 1-click preset");
            }
        }
    }

    [Test]
    public void Custom_RespectsUserSelectionExactly()
    {
        var p = Profiles.Desktop();
        var pick = new[] { "gpu.msi", "net.dns" };
        var selected = TweakOrchestrator.BuildPlan(Catalog, p, UserPreset.Custom, pick).Where(i => i.Selected).Select(i => i.Tweak.Id).OrderBy(x => x).ToList();
        Assert.Equal("gpu.msi,net.dns", string.Join(",", selected));
    }

    [Test]
    public void HardwareRules_ClassifyCommonParts()
    {
        Assert.True(HardwareRules.IsDualCcdX3D("AMD Ryzen 9 9950X3D"), "9950X3D dual");
        Assert.True(HardwareRules.IsDualCcdX3D("AMD Ryzen 9 7945HX3D"), "7945HX3D mobile dual");
        Assert.True(HardwareRules.IsDualCcdX3D("AMD Ryzen 9 9955HX3D"), "9955HX3D mobile dual");
        Assert.False(HardwareRules.IsDualCcdX3D("AMD Ryzen 7 7800X3D"), "7800X3D single");
        Assert.True(HardwareRules.SupportsDlssFrameGen(Profiles.Rtx4070), "RTX 4070 supports DLSS FG");
        Assert.True(HardwareRules.SupportsDlssFrameGen(Profiles.Rtx4060_8Gb), "RTX 4060 supports DLSS FG");
        Assert.False(HardwareRules.SupportsDlssFrameGen(Profiles.Rtx3060Ti_8Gb), "RTX 3060 Ti no DLSS FG");
        Assert.True(HardwareRules.HagsRiskLowVram(Profiles.Rtx3060Ti_8Gb), "8GB is low VRAM for HAGS");
        Assert.False(HardwareRules.HagsRiskLowVram(Profiles.Rtx4070), "12GB not low VRAM");
        Assert.Equal(GpuVendor.Nvidia, HardwareRules.GpuVendorFrom(@"PCI\VEN_10DE&DEV_2684", "x"));
        Assert.True(HardwareRules.IsIntegratedGpu(GpuVendor.Intel, "Intel(R) Arc(TM) Graphics"), "Core Ultra iGPU is integrated");
        Assert.False(HardwareRules.IsIntegratedGpu(GpuVendor.Intel, "Intel(R) Arc(TM) B580 Graphics"), "Arc B580 is discrete");
        Assert.False(HardwareRules.IsIntegratedGpu(GpuVendor.Amd, "AMD Radeon RX 9070 XT"), "RX 9070 XT discrete");
        Assert.True(HardwareRules.IsIntegratedGpu(GpuVendor.Amd, "AMD Radeon 780M Graphics"), "780M integrated");
        Assert.Equal(DiskMediaType.Nvme, HardwareRules.DiskTypeFrom(4, 17));
        Assert.Equal(DiskMediaType.Hdd, HardwareRules.DiskTypeFrom(3, 11));
        Assert.True(HardwareRules.IsDesktopChassis(new[] { 3 }), "chassis 3 desktop");
        Assert.True(HardwareRules.IsLaptopChassis(new[] { 10 }), "chassis 10 notebook");
    }
}
