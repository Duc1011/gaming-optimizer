using GameOptimizer.Core.Contracts;
using GameOptimizer.Tweaks.Cpu;
using GameOptimizer.Tweaks.Gpu;
using GameOptimizer.Tweaks.Memory;
using GameOptimizer.Tweaks.Network;
using GameOptimizer.Tweaks.SystemOps;

namespace GameOptimizer.Core.Engine;

public static class TweakCatalog
{
    /// <summary>
    /// All tweaks in execution order. Order matters: the power plan is switched before the AC power
    /// settings that write into the active plan (core parking, PCIe ASPM, Wi-Fi power); cleanup +
    /// standby purge run last. Restore runs in reverse.
    /// </summary>
    public static IReadOnlyList<ITweak> CreateDefault() => new ITweak[]
    {
        // CPU & Scheduler (FPS)
        new PowerPlanTweak(),
        new CoreParkingTweak(),
        new LaptopCoolTweak(),
        new PowerThrottlingTweak(),
        new PrioritySeparationTweak(),
        new GameModeTweak(),
        new GlobalTimerResolutionTweak(),

        // GPU & Graphics (FPS)
        new GameDvrTweak(),
        new WindowedOptimizationsTweak(),
        new GpuShaderCacheTweak(),
        new NvidiaPowerModeTweak(),
        new AmdUlpsTweak(),
        new GameGpuPreferenceTweak(),
        new HagsOffTweak(),
        new HagsTweak(),
        new PcieAspmTweak(),
        new MpoTweak(),
        new MsiModeTweak(),

        // RAM & OS latency (1% Low)
        new MmcssTweak(),

        // System, Visual Effects & Storage (FPS)
        new VisualEffectsTweak(),
        new BackgroundBloatTweak(),
        new TrimTweak(),
        new TempCleanTweak(),
        new ShaderCacheTweak(),

        // Network / Ping only (0% FPS — all CustomOnly)
        new NetworkThrottlingTweak(),
        new TcpGlobalTweak(),
        new NagleTweak(),
        new NicPowerTweak(),
        new WifiPowerTweak(),
        new DnsTweak(),
        new NetFlushTweak(),

        // Last: manual/stateless standby purge (CustomOnly; runtime auto-purge lives in GamingBoostService).
        new StandbyPurgeTweak(),
    };
}
