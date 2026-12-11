using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Tweaks.Memory;

public sealed class MmcssTweak : RegistryTweakBase
{
    public const string TweakId = "mem.mmcss";

    public MmcssTweak()
        : base(TweakId, TweakCategory.Memory, RiskLevel.Safe, PresetLevel.Balanced, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        // 10 is the lowest value Windows honors; 0 is treated as 20 on Windows 10/11 (AI.md §4).
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.MultimediaSystemProfile, RegistryPaths.SystemResponsiveness, RegValue.DWord(10)),
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.MmcssGamesTask, RegistryPaths.GpuPriority, RegValue.DWord(8)),
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.MmcssGamesTask, RegistryPaths.Priority, RegValue.DWord(6)),
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.MmcssGamesTask, RegistryPaths.SchedulingCategory, RegValue.Text("High")),
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.MmcssGamesTask, RegistryPaths.SfioPriority, RegValue.Text("High")),
    };
}

public sealed class StandbyPurgeTweak : StatelessTweakBase
{
    public const string TweakId = "mem.standby";

    public StandbyPurgeTweak()
        : base(TweakId, TweakCategory.Memory, RiskLevel.Safe, PresetLevel.CustomOnly)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var native = context.Services.Native;
        var before = native.GetMemoryStatus();
        var standby = before.StandbyMb is null ? "?" : $"{before.StandbyMb} MB";

        if (dryRun)
        {
            return Result(
                TweakOutcome.WouldApply,
                "Sẽ dọn Standby Memory.",
                new PlannedChange("Standby Memory", standby, "0 MB (giải phóng)"));
        }

        if (!native.PurgeStandbyList(out var error))
        {
            return Result(TweakOutcome.Failed, $"Không dọn được Standby: {error}");
        }

        var after = native.GetMemoryStatus();
        var freed = before.FreeMb is not null && after.FreeMb is not null ? $" (+{Math.Max(0, after.FreeMb.Value - before.FreeMb.Value)} MB RAM trống)" : string.Empty;
        return Result(
            TweakOutcome.Executed,
            "Đã dọn Standby Memory" + freed + ".",
            new PlannedChange("Standby Memory", standby, after.StandbyMb is null ? "đã dọn" : $"{after.StandbyMb} MB"));
    }
}
