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
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.MmcssGamesTask, RegistryPaths.SchedulingCategory, RegValue.Text("High")),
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

/// <summary>
/// Disables Windows Memory Compression (MMAgent) strictly on systems with >= 32 GB RAM to avoid
/// CPU compression cycles during asset streaming. Never allowed on <= 16 GB RAM where compression
/// prevents earlier pagefile thrashing.
/// </summary>
public sealed class MemoryCompressionTweak : TweakBase
{
    public const string TweakId = "mem.compression";
    public const long MinRamMb = 32768;

    public MemoryCompressionTweak()
        : base(TweakId, TweakCategory.Memory, RiskLevel.Moderate, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        profile.RamTotalMb >= MinRamMb
            ? Ok()
            : No("Chỉ hỗ trợ máy có ≥ 32 GB RAM — tắt Memory Compression trên máy ≤ 16 GB RAM dễ gây đầy RAM và giật nặng hơn.");

    public override TweakState GetCurrentState(TweakContext context)
    {
        var enabled = context.Services.SystemCommands.GetMemoryCompressionEnabled();
        return enabled switch
        {
            false => new TweakState(true, "Memory Compression: Tắt"),
            true => new TweakState(false, "Memory Compression: Đang bật"),
            null => new TweakState(false, "Không đọc được trạng thái Memory Compression (MMAgent)"),
        };
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var enabled = context.Services.SystemCommands.GetMemoryCompressionEnabled();
        if (enabled is not null)
        {
            snapshot.Data["PrevEnabled"] = enabled.Value ? "true" : "false";
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var cmd = context.Services.SystemCommands;
        var enabled = cmd.GetMemoryCompressionEnabled();
        if (enabled is null)
        {
            return Result(TweakOutcome.Skipped, "Không đọc được trạng thái MMAgent MemoryCompression — bỏ qua.");
        }

        if (enabled == false)
        {
            return Result(TweakOutcome.AlreadyOptimal, "Memory Compression đã tắt sẵn.");
        }

        var change = new PlannedChange("MMAgent › MemoryCompression", "Bật (True)", "Tắt (False)");
        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, "Sẽ tắt Memory Compression (cần khởi động lại).", change);
        }

        return cmd.SetMemoryCompressionEnabled(false)
            ? Result(TweakOutcome.Applied, "Đã tắt Memory Compression (cần khởi động lại).", change)
            : Result(TweakOutcome.Failed, "Không tắt được Memory Compression qua MMAgent.", change);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var origEnabled = !snapshot.Data.TryGetValue("PrevEnabled", out var text)
            || !string.Equals(text, "false", StringComparison.OrdinalIgnoreCase);

        return context.Services.SystemCommands.SetMemoryCompressionEnabled(origEnabled)
            ? Reverted($"Đã khôi phục Memory Compression ({(origEnabled ? "Bật" : "Tắt")}).")
            : Result(TweakOutcome.Failed, "Không khôi phục được trạng thái Memory Compression.");
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

/// <summary>
/// Grants SeLockMemoryPrivilege via LSA so games/engines that request 2 MB Large Pages
/// (MEM_LARGE_PAGES) can reduce TLB misses. Requires >= 16 GB RAM and Desktop/AC power.
/// </summary>
public sealed class LargePagesTweak : TweakBase
{
    public const string TweakId = "mem.largepages";
    public const string PrivilegeName = "SeLockMemoryPrivilege";
    public const long MinRamMb = 16384;

    public LargePagesTweak()
        : base(TweakId, TweakCategory.Memory, RiskLevel.Moderate, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (profile.RamTotalMb < MinRamMb)
        {
            return No("Cần tối thiểu 16 GB RAM cho Large Pages (SeLockMemoryPrivilege).");
        }

        if (profile.IsLaptop && profile.OnBattery)
        {
            return No("Laptop đang chạy pin — bỏ qua cấp quyền Large Pages.");
        }

        return Ok();
    }

    public override TweakState GetCurrentState(TweakContext context)
    {
        var granted = context.Services.LsaPrivileges.HasPrivilege(PrivilegeName);
        return granted
            ? new TweakState(true, "Đã cấp quyền SeLockMemoryPrivilege (Large Pages)")
            : new TweakState(false, "Chưa cấp quyền SeLockMemoryPrivilege");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        snapshot.Data["HadPrivilege"] = context.Services.LsaPrivileges.HasPrivilege(PrivilegeName) ? "true" : "false";
        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var lsa = context.Services.LsaPrivileges;
        if (lsa.HasPrivilege(PrivilegeName))
        {
            return Result(TweakOutcome.AlreadyOptimal, "Quyền SeLockMemoryPrivilege đã được cấp sẵn.");
        }

        var change = new PlannedChange($"LSA › {PrivilegeName}", "Chưa cấp", "Đã cấp (Large Pages 2 MB)");
        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, "Sẽ cấp quyền SeLockMemoryPrivilege cho tài khoản hiện tại.", change);
        }

        return lsa.GrantPrivilege(PrivilegeName)
            ? Result(TweakOutcome.Applied, "Đã cấp quyền SeLockMemoryPrivilege (cần đăng xuất hoặc khởi động lại).", change)
            : Result(TweakOutcome.Failed, "Không cấp được quyền SeLockMemoryPrivilege qua LSA.", change);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        if (snapshot.Data.TryGetValue("HadPrivilege", out var had) && string.Equals(had, "true", StringComparison.OrdinalIgnoreCase))
        {
            return Reverted("Quyền SeLockMemoryPrivilege đã có sẵn từ trước — giữ nguyên.");
        }

        return context.Services.LsaPrivileges.RevokePrivilege(PrivilegeName)
            ? Reverted("Đã thu hồi quyền SeLockMemoryPrivilege.")
            : Result(TweakOutcome.Failed, "Không thu hồi được quyền SeLockMemoryPrivilege qua LSA.");
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}
