using System.Globalization;
using System.Text.Json;
using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Hardware;

namespace GameOptimizer.Tweaks.Gpu;

public sealed class GameDvrTweak : RegistryTweakBase
{
    public const string TweakId = "gpu.gamedvr";

    public GameDvrTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Safe, PresetLevel.Balanced, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        // Keep Xbox Game Bar package intact (required by AMD Dual-CCD X3D V-Cache parking);
        // disable only background GameDVR capture & policy.
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.GameConfigStore, RegistryPaths.GameDvrEnabled, RegValue.DWord(0)),
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.GameDvrUser, RegistryPaths.AppCaptureEnabled, RegValue.DWord(0)),
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.GameDvrUser, RegistryPaths.HistoricalCaptureEnabled, RegValue.DWord(0)),
        // Machine policy is a best-effort extra: Windows 11 may ACL-lock HKLM\SOFTWARE\Policies.
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.GameDvrPolicy, RegistryPaths.AllowGameDvr, RegValue.DWord(0), BestEffort: true),
    };
}

/// <summary>
/// Enables hardware-accelerated GPU scheduling for an explicit trial (HwSchMode = 2).
/// </summary>
public sealed class HagsTweak : RegistryTweakBase
{
    public const string TweakId = "gpu.hags";

    public HagsTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Moderate, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (profile.Os.Build is > 0 and < 19041)
        {
            return No("HAGS cần Windows 10 2004 (build 19041) trở lên.");
        }

        var gpu = profile.Gpus.FirstOrDefault(g => !g.IsIntegrated && HardwareRules.SupportsHags(g));
        return gpu is not null
            ? Ok()
            : No("GPU không nằm trong danh sách hỗ trợ HAGS ổn định (NVIDIA RTX / GTX 16xx; AMD RX 7000/9000; Intel Arc) — giữ nguyên.");
    }

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode, RegValue.DWord(2)),
    };
}

/// <summary>
/// Disables hardware-accelerated GPU scheduling for an explicit trial (HwSchMode = 1).
/// </summary>
public sealed class HagsOffTweak : RegistryTweakBase
{
    public const string TweakId = "gpu.hags.off";

    public HagsOffTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Moderate, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (profile.Os.Build is > 0 and < 19041)
        {
            return No("Hệ điều hành không có tính năng HAGS.");
        }

        if (profile.PrimaryGpu is not { IsIntegrated: false })
        {
            return No("Không phát hiện GPU rời sử dụng HAGS.");
        }

        return Ok();
    }

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode, RegValue.DWord(1)),
    };
}

/// <summary>
/// Windows 11 Optimizations for Windowed Games: merges SwapEffectUpgradeEnable=1; into
/// DirectXUserGlobalSettings while preserving all other semicolon-delimited flags.
/// </summary>
public sealed class WindowedOptimizationsTweak : TweakBase
{
    public const string TweakId = "gpu.windowedopt";

    public WindowedOptimizationsTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Safe, PresetLevel.Balanced, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        profile.Os.Build >= 22621
            ? Ok()
            : No("Tối ưu Game Cửa sổ (Flip Model) yêu cầu Windows 11 22H2 (build 22621) trở lên.");

    public override TweakState GetCurrentState(TweakContext context)
    {
        var raw = context.Services.Registry.GetValue(
            RegHive.CurrentUser,
            RegistryPaths.DirectXUserGpuPreferences,
            RegistryPaths.DirectXUserGlobalSettings)?.AsText;

        var enabled = DirectXSettingsHelper.HasFlag(raw, RegistryPaths.SwapEffectUpgradeKey, "1");
        return new TweakState(enabled, enabled ? "Đã bật (SwapEffectUpgradeEnable=1)" : "Chưa bật");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        snapshot.Registry.Add(RegistrySnapshotHelper.Capture(
            context.Services.Registry,
            RegHive.CurrentUser,
            RegistryPaths.DirectXUserGpuPreferences,
            RegistryPaths.DirectXUserGlobalSettings));
        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var registry = context.Services.Registry;
        var current = registry.GetValue(
            RegHive.CurrentUser,
            RegistryPaths.DirectXUserGpuPreferences,
            RegistryPaths.DirectXUserGlobalSettings)?.AsText;

        if (DirectXSettingsHelper.HasFlag(current, RegistryPaths.SwapEffectUpgradeKey, "1"))
        {
            return Result(TweakOutcome.AlreadyOptimal, "Tối ưu Game Cửa sổ đã được bật sẵn.");
        }

        var merged = DirectXSettingsHelper.MergeFlag(current, RegistryPaths.SwapEffectUpgradeKey, "1");
        var change = new PlannedChange(
            $@"HKCU\{RegistryPaths.DirectXUserGpuPreferences}\{RegistryPaths.DirectXUserGlobalSettings}",
            current is null ? "(chưa có)" : $"\"{current}\"",
            $"\"{merged}\"");

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, "Sẽ bật Tối ưu Game Cửa sổ (Flip Model).", change);
        }

        registry.SetValue(
            RegHive.CurrentUser,
            RegistryPaths.DirectXUserGpuPreferences,
            RegistryPaths.DirectXUserGlobalSettings,
            RegValue.Text(merged));
        return Result(TweakOutcome.Applied, "Đã bật Tối ưu Game Cửa sổ (Win11 Flip Model).", change);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        for (var i = snapshot.Registry.Count - 1; i >= 0; i--)
        {
            RegistrySnapshotHelper.Restore(context.Services.Registry, snapshot.Registry[i]);
        }

        return Reverted();
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

/// <summary>
/// Expands GPU Shader Cache to eliminate repeated DX12/Vulkan/UE5 shader compilation stutters:
/// - NVIDIA: NVAPI DRS Base Profile (ShaderDiskCache = 1, MaxSize = 10 GB or Unlimited when >= 30 GB free)
/// - AMD: DisplayAdapterClass\000x\UMD\ShaderCache = REG_BINARY 32 00 (Always On; requires reboot)
/// Requires >= 15 GB free disk space on the system drive.
/// </summary>
public sealed class GpuShaderCacheTweak : TweakBase
{
    public const string TweakId = "gpu.shadercache";
    public const double MinFreeDiskGb = 15.0;
    public const double UnlimitedFreeDiskGb = 30.0;

    internal static readonly byte[] AmdShaderCacheAlwaysOn = { 0x32, 0x00 };

    internal static Func<double?> FreeDiskGbProbe = ReadSystemDriveFreeGb;

    public GpuShaderCacheTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Safe, PresetLevel.Balanced, requiresReboot: false)
    {
    }

    public override PresetLevel GetMinPreset(HardwareProfile profile) => profile.PrimaryGpu switch
    {
        { IsIntegrated: false, Vendor: GpuVendor.Amd } => PresetLevel.Competitive,
        _ => PresetLevel.CustomOnly,
    };

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (profile.PrimaryGpu is { IsIntegrated: false, Vendor: GpuVendor.Nvidia or GpuVendor.Amd })
        {
            return Ok();
        }

        return No("Chỉ hỗ trợ GPU rời NVIDIA (NVAPI) hoặc AMD Radeon.");
    }

    internal static uint DesiredNvidiaCacheSize(TweakOptions options, double? freeGb)
    {
        var configured = options.NvidiaShaderCacheMb;
        if (configured == NvApiConstants.ShaderCacheUnlimited)
        {
            return freeGb is null or >= UnlimitedFreeDiskGb
                ? NvApiConstants.ShaderCacheUnlimited
                : NvApiConstants.ShaderCache10Gb;
        }

        if (configured == NvApiConstants.ShaderCache10Gb && freeGb is >= UnlimitedFreeDiskGb)
        {
            return NvApiConstants.ShaderCacheUnlimited;
        }

        return configured > 0 ? configured : NvApiConstants.ShaderCache10Gb;
    }

    /// <summary>
    /// A cache of at least 10 GB (or Unlimited) is the goal. The exact target (10 GB vs Unlimited) depends on free
    /// disk space at apply time, which fluctuates after reboots — so state/verify accept any size &gt;= 10 GB.
    /// </summary>
    /// <summary>≥10 GB is acceptable; Unlimited is the largest uint, so it is included.</summary>
    internal static bool IsAcceptableNvidiaCacheSize(uint? size) => size >= NvApiConstants.ShaderCache10Gb;

    private static string FormatNvidiaSize(uint? value) => value switch
    {
        null => "(mặc định driver)",
        NvApiConstants.ShaderCacheDriverDefault => "Mặc định driver (0)",
        NvApiConstants.ShaderCacheUnlimited => "Unlimited",
        _ => $"{value.Value} MB",
    };

    public override TweakState GetCurrentState(TweakContext context)
    {
        var gpu = context.Profile.PrimaryGpu;
        if (gpu is { IsIntegrated: false, Vendor: GpuVendor.Nvidia })
        {
            var nv = context.Services.NvApi;
            if (!nv.IsAvailable)
            {
                return new TweakState(false, "NVAPI không khả dụng (không có driver NVIDIA)");
            }

            var enabled = nv.GetBaseProfileDword(NvApiConstants.ShaderDiskCacheId);
            var size = nv.GetBaseProfileDword(NvApiConstants.ShaderDiskCacheMaxSizeId);
            var ok = enabled == 1u && IsAcceptableNvidiaCacheSize(size);
            var summary = enabled switch
            {
                0 => "NVIDIA Shader Cache tắt",
                1 => $"NVIDIA Shader Cache bật · {FormatNvidiaSize(size)}",
                _ => "Chưa xác định trạng thái NVIDIA Shader Cache",
            };
            return new TweakState(ok, summary);
        }

        if (gpu is { IsIntegrated: false, Vendor: GpuVendor.Amd })
        {
            var umdKeys = FindAmdUmdKeys(context.Services.Registry, context.Profile);
            if (umdKeys.Count == 0)
            {
                return new TweakState(false, "Không tìm thấy khóa UMD của driver AMD");
            }

            var desired = RegValue.Binary(AmdShaderCacheAlwaysOn);
            var allOk = umdKeys.All(k => RegistryValueComparer.AreEqual(
                context.Services.Registry.GetValue(RegHive.LocalMachine, k, RegistryPaths.AmdShaderCache),
                desired));
            return new TweakState(allOk, allOk ? "AMD Shader Cache: Always On (32 00)" : "AMD Shader Cache: chưa ở chế độ Always On");
        }

        return new TweakState(false, "Không hỗ trợ GPU hiện tại");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var gpu = context.Profile.PrimaryGpu;
        if (gpu is { IsIntegrated: false, Vendor: GpuVendor.Nvidia })
        {
            var nv = context.Services.NvApi;
            if (!nv.IsAvailable)
            {
                return snapshot;
            }

            snapshot.Data["Vendor"] = "Nvidia";
            var enabled = nv.GetBaseProfileDword(NvApiConstants.ShaderDiskCacheId);
            if (enabled is not null)
            {
                snapshot.Data["NvCacheEnabled"] = enabled.Value.ToString(CultureInfo.InvariantCulture);
            }

            var size = nv.GetBaseProfileDword(NvApiConstants.ShaderDiskCacheMaxSizeId);
            if (size is not null)
            {
                snapshot.Data["NvCacheMaxSize"] = size.Value.ToString(CultureInfo.InvariantCulture);
            }

            return snapshot;
        }

        if (gpu is { IsIntegrated: false, Vendor: GpuVendor.Amd })
        {
            snapshot.Data["Vendor"] = "Amd";
            foreach (var umdKey in FindAmdUmdKeys(context.Services.Registry, context.Profile))
            {
                snapshot.Registry.Add(RegistrySnapshotHelper.Capture(
                    context.Services.Registry,
                    RegHive.LocalMachine,
                    umdKey,
                    RegistryPaths.AmdShaderCache));
            }
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var freeGb = FreeDiskGbProbe();
        if (freeGb is < MinFreeDiskGb)
        {
            return Result(TweakOutcome.Skipped, $"Ổ đĩa hệ thống chỉ còn {freeGb.Value:0.#} GB trống (cần tối thiểu {MinFreeDiskGb:0} GB) — bỏ qua mở rộng Shader Cache.");
        }

        var gpu = context.Profile.PrimaryGpu;
        if (gpu is { IsIntegrated: false, Vendor: GpuVendor.Nvidia })
        {
            return ApplyNvidia(context, dryRun, freeGb);
        }

        if (gpu is { IsIntegrated: false, Vendor: GpuVendor.Amd })
        {
            return ApplyAmd(context, dryRun);
        }

        return Result(TweakOutcome.Skipped, "GPU không thuộc NVIDIA hoặc AMD.");
    }

    private TweakResult ApplyNvidia(TweakContext context, bool dryRun, double? freeGb)
    {
        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return Result(TweakOutcome.Skipped, "NVAPI không khả dụng — bỏ qua mở rộng Shader Cache NVIDIA.");
        }

        var desiredSize = DesiredNvidiaCacheSize(context.Options, freeGb);
        var curEnabled = nv.GetBaseProfileDword(NvApiConstants.ShaderDiskCacheId);
        var curSize = nv.GetBaseProfileDword(NvApiConstants.ShaderDiskCacheMaxSizeId);

        var changes = new List<PlannedChange>();
        var needEnabled = curEnabled != 1u;
        var needSize = !IsAcceptableNvidiaCacheSize(curSize);

        if (needEnabled)
        {
            changes.Add(new PlannedChange("NVAPI › Shader Disk Cache", curEnabled?.ToString(CultureInfo.InvariantCulture) ?? "(mặc định)", "1 (Bật)"));
        }

        if (needSize)
        {
            changes.Add(new PlannedChange("NVAPI › Shader Cache Max Size", FormatNvidiaSize(curSize), FormatNvidiaSize(desiredSize)));
        }

        if (changes.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, "NVIDIA Shader Cache đã ở mức tối ưu.");
        }

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, "Sẽ mở rộng NVIDIA Shader Cache qua NVAPI.", changes);
        }

        var ok = true;
        if (needEnabled)
        {
            ok &= nv.SetBaseProfileDword(NvApiConstants.ShaderDiskCacheId, 1u);
        }

        if (needSize)
        {
            ok &= nv.SetBaseProfileDword(NvApiConstants.ShaderDiskCacheMaxSizeId, desiredSize);
        }

        return ok
            ? new TweakResult(Id, TweakOutcome.Applied, "Đã mở rộng NVIDIA Shader Cache.", changes, rebootRequired: false)
            : Result(TweakOutcome.Failed, "NVAPI không ghi được thiết lập Shader Cache.", changes);
    }

    private TweakResult ApplyAmd(TweakContext context, bool dryRun)
    {
        var registry = context.Services.Registry;
        var umdKeys = FindAmdUmdKeys(registry, context.Profile);
        if (umdKeys.Count == 0)
        {
            return Result(TweakOutcome.Skipped, "Không tìm thấy khóa UMD của driver AMD.");
        }

        var desired = RegValue.Binary(AmdShaderCacheAlwaysOn);
        var pending = new List<string>();
        var changes = new List<PlannedChange>();

        foreach (var umdKey in umdKeys)
        {
            var current = registry.GetValue(RegHive.LocalMachine, umdKey, RegistryPaths.AmdShaderCache);
            if (RegistryValueComparer.AreEqual(current, desired))
            {
                continue;
            }

            pending.Add(umdKey);
            changes.Add(new PlannedChange(
                $@"HKLM\{umdKey}\{RegistryPaths.AmdShaderCache}",
                FormatBytes(current?.AsBytes),
                "32 00 (Always On)"));
        }

        if (pending.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, "AMD Shader Cache đã ở chế độ Always On.");
        }

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, "Sẽ đặt AMD Shader Cache sang Always On.", changes);
        }

        foreach (var umdKey in pending)
        {
            registry.SetValue(RegHive.LocalMachine, umdKey, RegistryPaths.AmdShaderCache, desired);
        }

        return new TweakResult(Id, TweakOutcome.Applied, "Đã đặt AMD Shader Cache sang Always On (cần khởi động lại).", changes, rebootRequired: true);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        if (snapshot.Data.TryGetValue("Vendor", out var vendor) && string.Equals(vendor, "Nvidia", StringComparison.OrdinalIgnoreCase))
        {
            var nv = context.Services.NvApi;
            if (!nv.IsAvailable)
            {
                return Result(TweakOutcome.Failed, "NVAPI không khả dụng để khôi phục Shader Cache NVIDIA.");
            }

            var ok = true;
            if (snapshot.Data.TryGetValue("NvCacheEnabled", out var enTxt) && uint.TryParse(enTxt, NumberStyles.Integer, CultureInfo.InvariantCulture, out var enVal))
            {
                ok &= nv.SetBaseProfileDword(NvApiConstants.ShaderDiskCacheId, enVal);
            }
            else
            {
                ok &= nv.RestoreBaseProfileDefault(NvApiConstants.ShaderDiskCacheId);
            }

            if (snapshot.Data.TryGetValue("NvCacheMaxSize", out var szTxt) && uint.TryParse(szTxt, NumberStyles.Integer, CultureInfo.InvariantCulture, out var szVal))
            {
                ok &= nv.SetBaseProfileDword(NvApiConstants.ShaderDiskCacheMaxSizeId, szVal);
            }
            else
            {
                ok &= nv.RestoreBaseProfileDefault(NvApiConstants.ShaderDiskCacheMaxSizeId);
            }

            return ok ? Reverted("Đã khôi phục NVIDIA Shader Cache.") : Result(TweakOutcome.Failed, "Không khôi phục được NVIDIA Shader Cache.");
        }

        for (var i = snapshot.Registry.Count - 1; i >= 0; i--)
        {
            RegistrySnapshotHelper.Restore(context.Services.Registry, snapshot.Registry[i]);
        }

        return Reverted();
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;

    private static List<string> FindAmdUmdKeys(IRegistryAccess registry, HardwareProfile profile)
    {
        var result = new List<string>();
        foreach (var adapterKey in DisplayAdapterHelper.FindAmdDiscreteSubKeys(registry, profile))
        {
            var umdPath = $@"{adapterKey}\{RegistryPaths.AmdUmdSubKey}";
            if (registry.KeyExists(RegHive.LocalMachine, umdPath))
            {
                result.Add(umdPath);
            }
        }

        return result;
    }

    private static string FormatBytes(byte[]? bytes) =>
        bytes is null || bytes.Length == 0 ? "(chưa có)" : BitConverter.ToString(bytes).Replace('-', ' ');

    private static double? ReadSystemDriveFreeGb()
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory);
            if (string.IsNullOrEmpty(root))
            {
                root = @"C:\";
            }

            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0) : null;
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>
/// Sets NVIDIA Power Management Mode to Prefer Maximum Performance via NVAPI DRS (Desktop / AC only).
/// </summary>
public sealed class NvidiaPowerModeTweak : TweakBase
{
    public const string TweakId = "gpu.nvpower";

    public NvidiaPowerModeTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Moderate, PresetLevel.CustomOnly, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (profile.PrimaryGpu is not { IsIntegrated: false, Vendor: GpuVendor.Nvidia })
        {
            return No("Chỉ áp dụng cho GPU rời NVIDIA.");
        }

        if (profile.IsLaptop)
        {
            return No("Chỉ áp dụng trên máy bàn cắm điện (Desktop AC) — tránh tăng nhiệt độ và hao pin trên Laptop.");
        }

        if (profile.OnBattery)
        {
            return No("Đang chạy pin — giữ nguyên chế độ nguồn GPU NVIDIA.");
        }

        return Ok();
    }

    private static string DescribePState(uint? value) => value switch
    {
        null => "(mặc định driver)",
        NvApiConstants.PreferredPStateAdaptive => "Adaptive (0)",
        NvApiConstants.PreferredPStateMaxPerf => "Prefer Maximum Performance (1)",
        NvApiConstants.PreferredPStateNormal => "Normal / Optimal Power (5)",
        _ => value.Value.ToString(CultureInfo.InvariantCulture),
    };

    public override TweakState GetCurrentState(TweakContext context)
    {
        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return new TweakState(false, "NVAPI không khả dụng");
        }

        var current = nv.GetBaseProfileDword(NvApiConstants.PreferredPStateId);
        return new TweakState(current == NvApiConstants.PreferredPStateMaxPerf, $"NVIDIA Power Mode: {DescribePState(current)}");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return snapshot;
        }

        var current = nv.GetBaseProfileDword(NvApiConstants.PreferredPStateId);
        if (current is not null)
        {
            snapshot.Data["PrevPState"] = current.Value.ToString(CultureInfo.InvariantCulture);
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return Result(TweakOutcome.Skipped, "NVAPI không khả dụng — bỏ qua chế độ nguồn GPU NVIDIA.");
        }

        var current = nv.GetBaseProfileDword(NvApiConstants.PreferredPStateId);
        if (current == NvApiConstants.PreferredPStateMaxPerf)
        {
            return Result(TweakOutcome.AlreadyOptimal, "NVIDIA Power Management đã ở Prefer Maximum Performance.");
        }

        var change = new PlannedChange(
            "NVAPI › Power Management Mode",
            DescribePState(current),
            DescribePState(NvApiConstants.PreferredPStateMaxPerf));

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, "Sẽ đặt nguồn GPU NVIDIA sang Prefer Maximum Performance.", change);
        }

        return nv.SetBaseProfileDword(NvApiConstants.PreferredPStateId, NvApiConstants.PreferredPStateMaxPerf)
            ? Result(TweakOutcome.Applied, "Đã đặt nguồn GPU NVIDIA sang Prefer Maximum Performance.", change)
            : Result(TweakOutcome.Failed, "NVAPI từ chối ghi chế độ nguồn GPU.", change);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return Result(TweakOutcome.Failed, "NVAPI không khả dụng để khôi phục chế độ nguồn GPU.");
        }

        var ok = snapshot.Data.TryGetValue("PrevPState", out var text)
            && uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var prev)
            ? nv.SetBaseProfileDword(NvApiConstants.PreferredPStateId, prev)
            : nv.RestoreBaseProfileDefault(NvApiConstants.PreferredPStateId);

        return ok ? Reverted("Đã khôi phục chế độ nguồn GPU NVIDIA.") : Result(TweakOutcome.Failed, "Không khôi phục được chế độ nguồn GPU NVIDIA.");
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

/// <summary>
/// Disables AMD Ultra Low Power State (EnableUlps = 0, EnableUlps_NA = 0) on discrete AMD adapters
/// (Desktop / AC only) to avoid deep downclocking hitches.
/// </summary>
public sealed class AmdUlpsTweak : RegistryTweakBase
{
    public const string TweakId = "gpu.amdulps";

    public AmdUlpsTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Safe, PresetLevel.Competitive, requiresReboot: true)
    {
    }

    protected override string NoTargetsMessage => "Không tìm thấy khóa driver GPU rời AMD trong Display Adapter Class.";

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (!profile.Gpus.Any(g => !g.IsIntegrated && g.Vendor == GpuVendor.Amd))
        {
            return No("Chỉ áp dụng cho GPU rời AMD Radeon.");
        }

        if (profile.IsLaptop)
        {
            return No("Chỉ áp dụng trên máy bàn cắm điện (Desktop AC) — giữ ULPS trên Laptop để tiết kiệm pin.");
        }

        if (profile.OnBattery)
        {
            return No("Đang chạy pin — giữ nguyên AMD ULPS.");
        }

        return Ok();
    }

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context)
    {
        var targets = new List<RegistryTarget>();
        foreach (var adapterKey in DisplayAdapterHelper.FindAmdDiscreteSubKeys(context.Services.Registry, context.Profile))
        {
            targets.Add(new RegistryTarget(RegHive.LocalMachine, adapterKey, RegistryPaths.AmdEnableUlps, RegValue.DWord(0), CreateKeyIfMissing: false));
            targets.Add(new RegistryTarget(RegHive.LocalMachine, adapterKey, RegistryPaths.AmdEnableUlpsNa, RegValue.DWord(0), CreateKeyIfMissing: false));
        }

        return targets;
    }
}

/// <summary>
/// Assigns Windows DirectX High-Performance GPU Preference ("GpuPreference=2;") per game executable.
/// Balanced on Dual-GPU systems (Optimus laptops / iGPU+dGPU desktops), CustomOnly otherwise.
/// Safely skips without failing when no game executables are configured/discovered.
/// </summary>
public sealed class GameGpuPreferenceTweak : TweakBase
{
    public const string TweakId = "gpu.gamepref";

    private static readonly string[] ExcludedExeKeywords =
    {
        "unins", "setup", "install", "redist", "vcredist", "dxsetup", "crash", "reporter",
        "launcher", "updater", "patcher", "helper", "handler", "cefprocess", "webhelper",
        "eac", "battleye", "beclient", "beservice", "vanguard", "overlay", "benchmark",
        "editor", "compiler", "shader", "tool", "config", "settings", "activation",
    };

    private static readonly string[] KnownGameExeHints =
    {
        "VALORANT-Win64-Shipping.exe",
        "League of Legends.exe",
        "cs2.exe",
        "dota2.exe",
        "FortniteClient-Win64-Shipping.exe",
        "r5apex.exe",
        "r5apex_dx12.exe",
        "TslGame.exe",
        "GenshinImpact.exe",
        "StarRail.exe",
        "ZenlessZoneZero.exe",
        "GTA5.exe",
        "Cyberpunk2077.exe",
        "eldenring.exe",
        "Overwatch.exe",
        "cod.exe",
        "RainbowSix.exe",
        "RainbowSix_Vulkan.exe",
        "RustClient.exe",
        "EscapeFromTarkov.exe",
        "Palworld-Win64-Shipping.exe",
        "b1-Win64-Shipping.exe",
        "Marvel-Win64-Shipping.exe",
        "DeltaForceClient-Win64-Shipping.exe",
        "wwm.exe",
    };

    public GameGpuPreferenceTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Safe, PresetLevel.CustomOnly, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        profile.Gpus.Any(g => !g.IsIntegrated)
            ? Ok()
            : No("Không phát hiện GPU rời để ưu tiên cho game.");

    private static IReadOnlyList<string> ResolveExecutablePaths(TweakContext context)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in context.Options.GameExecutablePaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim().Trim('"');
            if (!trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (seen.Add(trimmed))
            {
                list.Add(trimmed);
            }
        }

        if (list.Count == 0 && HardwareRules.IsDualGpu(context.Profile))
        {
            var excluded = new HashSet<string>(context.Options.ExcludedGameExecutablePaths, StringComparer.OrdinalIgnoreCase);
            foreach (var discovered in DiscoverInstalledGames())
            {
                if (!excluded.Contains(discovered) && seen.Add(discovered))
                {
                    list.Add(discovered);
                }
            }
        }

        return list;
    }

    /// <summary>
    /// Safely scans common Steam, Epic Games, and Riot Games install folders for known game binaries.
    /// Never throws on missing drives or access errors.
    /// </summary>
    public static IReadOnlyList<string> DiscoverInstalledGames(IEnumerable<string>? extraRoots = null, int maxResults = 32)
    {
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var knownNames = new HashSet<string>(KnownGameExeHints, StringComparer.OrdinalIgnoreCase);

        var candidateRoots = new List<string>();
        if (extraRoots is not null)
        {
            candidateRoots.AddRange(extraRoots);
        }
        else
        {
            foreach (var drive in new[] { "C:", "D:", "E:", "F:" })
            {
                candidateRoots.Add($@"{drive}\Program Files (x86)\Steam\steamapps\common");
                candidateRoots.Add($@"{drive}\SteamLibrary\steamapps\common");
                candidateRoots.Add($@"{drive}\Program Files\Epic Games");
                candidateRoots.Add($@"{drive}\Epic Games");
                candidateRoots.Add($@"{drive}\Riot Games");
            }
        }

        foreach (var root in candidateRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (results.Count >= maxResults)
            {
                break;
            }

            try
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }

                ScanFolder(root, depth: 0, maxDepth: 4);
            }
            catch
            {
                // Ignore inaccessible drives/folders.
            }
        }

        return results;

        void ScanFolder(string dir, int depth, int maxDepth)
        {
            if (depth > maxDepth || results.Count >= maxResults)
            {
                return;
            }

            try
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*.exe"))
                {
                    var fileName = Path.GetFileName(file);
                    if (!knownNames.Contains(fileName))
                    {
                        continue;
                    }

                    if (ExcludedExeKeywords.Any(k => fileName.Contains(k, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    if (seen.Add(file))
                    {
                        results.Add(file);
                        if (results.Count >= maxResults)
                        {
                            return;
                        }
                    }
                }

                if (depth < maxDepth)
                {
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                    {
                        var attr = File.GetAttributes(sub);
                        if (attr.HasFlag(FileAttributes.ReparsePoint))
                        {
                            continue;
                        }

                        ScanFolder(sub, depth + 1, maxDepth);
                    }
                }
            }
            catch
            {
                // Best effort; never fail discovery on restricted subfolders.
            }
        }
    }

    /// <summary>
    /// Reads every executable that Windows Graphics settings already maps to "GpuPreference=2;" (High Performance)
    /// from HKCU\Software\Microsoft\DirectX\UserGpuPreferences. Only existing .exe files are returned.
    /// </summary>
    public static IReadOnlyList<string> ReadRegisteredHighPerformanceGames(IRegistryAccess registry, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        var result = new List<string>();
        IReadOnlyList<string> names;
        try
        {
            names = registry.GetValueNames(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences);
        }
        catch (Exception ex) when (RegistryAccessErrors.IsAccessError(ex))
        {
            return result;
        }

        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var raw = registry.GetValue(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, name)?.AsText;
            if (!DirectXSettingsHelper.HasFlag(raw, "GpuPreference", "2"))
            {
                continue;
            }

            bool exists;
            try
            {
                exists = fileExists(name);
            }
            catch
            {
                exists = false;
            }

            if (exists && !result.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(name);
            }
        }

        return result;
    }

    public override TweakState GetCurrentState(TweakContext context)
    {
        var paths = ResolveExecutablePaths(context);
        if (paths.Count == 0)
        {
            return new TweakState(true, "Chưa chọn file .exe game nào (thêm trong Tùy chỉnh để gán GPU rời)");
        }

        var registry = context.Services.Registry;
        var pending = paths.Count(p => !DirectXSettingsHelper.HasFlag(
            registry.GetValue(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, p)?.AsText,
            "GpuPreference",
            "2"));

        return pending == 0
            ? new TweakState(true, $"Đã ưu tiên GPU rời cho {paths.Count} game")
            : new TweakState(false, $"{pending}/{paths.Count} game chưa đặt High Performance GPU");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        foreach (var path in ResolveExecutablePaths(context))
        {
            snapshot.Registry.Add(RegistrySnapshotHelper.Capture(
                context.Services.Registry,
                RegHive.CurrentUser,
                RegistryPaths.DirectXUserGpuPreferences,
                path));
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var paths = ResolveExecutablePaths(context);
        if (paths.Count == 0)
        {
            return Result(TweakOutcome.Skipped, "Chưa có đường dẫn game (.exe) nào được cấu hình — bỏ qua.");
        }

        var unguardedCount = 0;
        if (!dryRun && context.CapturedSnapshot is { } saved)
        {
            var savedPaths = saved.Registry
                .Where(entry => entry.Hive == RegHive.CurrentUser
                    && string.Equals(entry.KeyPath, RegistryPaths.DirectXUserGpuPreferences, StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.ValueName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var capturedPaths = paths.Where(savedPaths.Contains).ToList();
            unguardedCount = paths.Count - capturedPaths.Count;
            paths = capturedPaths;
        }

        var registry = context.Services.Registry;
        var pending = new List<(string ExePath, string MergedValue)>();
        var changes = new List<PlannedChange>();

        foreach (var path in paths)
        {
            var current = registry.GetValue(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, path)?.AsText;
            if (DirectXSettingsHelper.HasFlag(current, "GpuPreference", "2"))
            {
                continue;
            }

            var merged = DirectXSettingsHelper.MergeFlag(current, "GpuPreference", "2");
            pending.Add((path, merged));
            changes.Add(new PlannedChange(
                $@"HKCU\{RegistryPaths.DirectXUserGpuPreferences}\{path}",
                current is null ? "(chưa có)" : $"\"{current}\"",
                $"\"{merged}\""));
        }

        if (pending.Count == 0)
        {
            if (unguardedCount > 0)
            {
                return Result(TweakOutcome.Skipped, $"Có {unguardedCount} game mới xuất hiện sau khi sao lưu. Áp dụng lại để bao gồm các game này.");
            }

            return Result(TweakOutcome.AlreadyOptimal, $"Tất cả {paths.Count} game đã đặt High Performance GPU.");
        }

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, $"Sẽ gán GPU rời Hiệu năng cao cho {pending.Count} game.", changes);
        }

        foreach (var (exePath, mergedValue) in pending)
        {
            registry.SetValue(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, exePath, RegValue.Text(mergedValue));
        }

        var summary = $"Đã gán GPU rời Hiệu năng cao cho {pending.Count} game.";
        if (unguardedCount > 0)
        {
            summary += $" Có {unguardedCount} game mới xuất hiện sau khi sao lưu. Áp dụng lại để bao gồm các game này.";
        }

        return Result(TweakOutcome.Applied, summary, changes);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        for (var i = snapshot.Registry.Count - 1; i >= 0; i--)
        {
            RegistrySnapshotHelper.Restore(context.Services.Registry, snapshot.Registry[i]);
        }

        return Reverted();
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

public sealed class MpoTweak : RegistryTweakBase
{
    public const string TweakId = "gpu.mpo";

    public MpoTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Moderate, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.Dwm, RegistryPaths.OverlayTestMode, RegValue.DWord(5)),
    };
}

/// <summary>
/// MSI mode only for PCI devices whose driver already provisioned the MessageSignaledInterruptProperties
/// key (i.e. the INF declares MSI support). Never creates the key, never touches DevicePriority.
/// </summary>
public sealed class MsiModeTweak : RegistryTweakBase
{
    public const string TweakId = "gpu.msi";

    public MsiModeTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Advanced, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    protected override string NoTargetsMessage => "Driver GPU/card mạng không khai báo hỗ trợ MSI — giữ nguyên.";

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        DeviceIds(profile).Any() ? Ok() : No("Không tìm thấy GPU rời / card mạng PCI.");

    private static IEnumerable<string> DeviceIds(HardwareProfile profile)
    {
        var gpu = profile.Gpus.FirstOrDefault(g => !g.IsIntegrated);
        if (gpu is not null && IsPci(gpu.PnpDeviceId))
        {
            yield return gpu.PnpDeviceId;
        }

        var nic = profile.ActiveNetwork?.PnpDeviceId;
        if (nic is not null && IsPci(nic))
        {
            yield return nic;
        }
    }

    private static bool IsPci(string pnp) =>
        pnp.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) && !pnp.Contains("..", StringComparison.Ordinal);

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context)
    {
        var registry = context.Services.Registry;
        var list = new List<RegistryTarget>();
        foreach (var id in DeviceIds(context.Profile))
        {
            var path = $@"{RegistryPaths.EnumRoot}\{id}\{RegistryPaths.MsiPropertiesSubKey}";
            if (registry.KeyExists(RegHive.LocalMachine, path))
            {
                list.Add(new RegistryTarget(RegHive.LocalMachine, path, RegistryPaths.MsiSupported, RegValue.DWord(1), CreateKeyIfMissing: false));
            }
        }

        return list;
    }
}

public sealed class PcieAspmTweak : PowerSettingTweakBase
{
    public const string TweakId = "gpu.pcieaspm";

    public PcieAspmTweak()
        : base(
            TweakId,
            TweakCategory.Gpu,
            RiskLevel.Safe,
            PresetLevel.Competitive,
            PowerGuids.SubPciExpress,
            PowerGuids.PciExpressAspm,
            desired: 0,
            label: "PCIe Link State Power Management")
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    protected override string Describe(uint? value) => value switch
    {
        0 => "Tắt",
        1 => "Bật · tiết kiệm vừa",
        2 => "Bật · tiết kiệm tối đa",
        null => "?",
        _ => value.Value.ToString(CultureInfo.InvariantCulture),
    };
}

/// <summary>
/// Applies NVIDIA Base Profile performance settings via NVAPI DRS:
/// Texture Filtering Quality = High Performance (0x14), Anisotropic Sample Opt = On,
/// Trilinear Opt = On, Negative LOD Bias = Clamp, Threaded Opt = On, Low Latency Mode = On (1),
/// and CUDA Force P2 State = Off (0). Full per-setting snapshot &amp; revert.
/// </summary>
public sealed class NvidiaDrsPerfTweak : TweakBase
{
    public const string TweakId = "gpu.nvdrs.perf";

    internal sealed record DrsTarget(uint SettingId, uint Desired, string SnapshotKey, string Label, string DesiredLabel);

    internal static readonly IReadOnlyList<DrsTarget> Targets = new DrsTarget[]
    {
        new(NvApiConstants.QualityEnhancementsId, NvApiConstants.QualityEnhancementsHighPerformance, "QualityEnhancements", "Texture Filtering - Quality", "High Performance (0x14)"),
        new(NvApiConstants.TexFilterAnisoOpts2Id, 1u, "AnisoOpts2", "Anisotropic Sample Optimization", "On (1)"),
        new(NvApiConstants.TexFilterBilinearInAnisoId, 1u, "BilinearInAniso", "Anisotropic Filter Optimization (Bilinear in Aniso)", "On (1)"),
        new(NvApiConstants.TexFilterDisableTrilinSlopeId, 0u, "DisableTrilinSlope", "Trilinear Optimization (DisableTrilinSlope)", "On (0)"),
        new(NvApiConstants.TexFilterNoNegLodBiasId, 1u, "NoNegLodBias", "Negative LOD Bias", "Clamp (1)"),
        new(NvApiConstants.OglThreadControlId, 1u, "OglThreadControl", "Threaded Optimization", "On (1)"),
        new(NvApiConstants.PreRenderLimitId, 1u, "PreRenderLimit", "Low Latency Mode", "On (1)"),
        new(NvApiConstants.CudaForceP2StateId, 0u, "CudaForceP2", "CUDA - Force P2 State", "Off (0)"),
    };

    public NvidiaDrsPerfTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Moderate, PresetLevel.CustomOnly, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        profile.PrimaryGpu is { IsIntegrated: false, Vendor: GpuVendor.Nvidia }
            ? Ok()
            : No("Chỉ áp dụng cho GPU rời NVIDIA (qua NVAPI DRS).");

    public override TweakState GetCurrentState(TweakContext context)
    {
        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return new TweakState(false, "NVAPI không khả dụng (không có driver NVIDIA)");
        }

        var matched = Targets.Count(t => nv.GetBaseProfileDword(t.SettingId) == t.Desired);
        return matched == Targets.Count
            ? new TweakState(true, $"NVIDIA DRS hiệu năng cao ({matched}/{Targets.Count})")
            : new TweakState(false, $"{matched}/{Targets.Count} thiết lập NVIDIA DRS đã khớp");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return snapshot;
        }

        snapshot.Data["Captured"] = "1";
        foreach (var target in Targets)
        {
            var current = nv.GetBaseProfileDword(target.SettingId);
            snapshot.Data[target.SnapshotKey] = current is not null
                ? current.Value.ToString(CultureInfo.InvariantCulture)
                : string.Empty;
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return Result(TweakOutcome.Skipped, "NVAPI không khả dụng — bỏ qua tối ưu NVIDIA DRS.");
        }

        var pending = new List<DrsTarget>();
        var changes = new List<PlannedChange>();
        foreach (var target in Targets)
        {
            var current = nv.GetBaseProfileDword(target.SettingId);
            if (current == target.Desired)
            {
                continue;
            }

            pending.Add(target);
            changes.Add(new PlannedChange(
                $"NVAPI › {target.Label}",
                current is null ? "(mặc định driver)" : $"0x{current.Value:X}",
                target.DesiredLabel));
        }

        if (pending.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, $"Tất cả {Targets.Count} thiết lập NVIDIA DRS hiệu năng cao đã tối ưu.");
        }

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, $"Sẽ áp dụng {pending.Count} thiết lập NVIDIA DRS hiệu năng cao.", changes);
        }

        var ok = true;
        foreach (var target in pending)
        {
            ok &= nv.SetBaseProfileDword(target.SettingId, target.Desired);
        }

        return ok
            ? Result(TweakOutcome.Applied, $"Đã áp dụng {pending.Count} thiết lập NVIDIA DRS hiệu năng cao.", changes)
            : Result(TweakOutcome.Failed, "NVAPI không ghi được một phần thiết lập hiệu năng cao.", changes);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return Result(TweakOutcome.Failed, "NVAPI không khả dụng để khôi phục NVIDIA DRS.");
        }

        var ok = true;
        foreach (var target in Targets)
        {
            var found = snapshot.Data.TryGetValue(target.SnapshotKey, out var text);
            if (!found && target.SettingId == NvApiConstants.TexFilterBilinearInAnisoId)
            {
                found = snapshot.Data.TryGetValue("TrilinearOpt", out text);
            }

            if (!found)
            {
                // Older snapshot did not include this target; skip instead of wiping user-configured values.
                continue;
            }

            if (uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var prev))
            {
                ok &= nv.SetBaseProfileDword(target.SettingId, prev);
            }
            else
            {
                ok &= nv.RestoreBaseProfileDefault(target.SettingId);
            }
        }

        return ok
            ? Reverted("Đã khôi phục toàn bộ thiết lập NVIDIA DRS về giá trị gốc.")
            : Result(TweakOutcome.Failed, "Không khôi phục được toàn bộ thiết lập NVIDIA DRS.");
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

/// <summary>
/// Enables NVIDIA Resizable BAR per game via NVAPI DRS Game Profiles
/// (rBAR Feature = 1, Options = 1, Size Limit = 1 GB) for user-selected executables.
/// </summary>
public sealed class NvidiaPerGameReBarTweak : TweakBase
{
    public const string TweakId = "gpu.nvdrs.rbar";

    private static readonly (uint SettingId, uint Desired, string Tag, string Label)[] ReBarSettings =
    {
        (NvApiConstants.ReBarEnableId, 1u, "Enable", "rBAR - Feature"),
        (NvApiConstants.ReBarOptionsId, 1u, "Options", "rBAR - Options"),
        (NvApiConstants.ReBarSizeLimitId, NvApiConstants.ReBarSizeLimit1Gb, "Size", "rBAR - Size Limit"),
    };

    private sealed record ReBarSnapshotEntry(string Profile, string Apps, uint? Local);

    private static uint? SettingIdFromTag(string tag) => tag switch
    {
        "Enable" => NvApiConstants.ReBarEnableId,
        "Options" => NvApiConstants.ReBarOptionsId,
        "Size" => NvApiConstants.ReBarSizeLimitId,
        _ => null,
    };

    private static string NormalizeExeKey(string path) => path.Trim().Trim('"');

    public NvidiaPerGameReBarTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Moderate, PresetLevel.CustomOnly, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        profile.PrimaryGpu is { IsIntegrated: false, Vendor: GpuVendor.Nvidia }
            ? Ok()
            : No("Chỉ áp dụng cho GPU rời NVIDIA (qua NVAPI DRS).");

    private static IReadOnlyList<string> ResolveExePaths(TweakContext context, bool logSkipped = false)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in context.Options.GameExecutablePaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var normalized = NormalizeExeKey(raw);
            var fileName = GameOptimizer.Tweaks.SystemOps.GameExeFilter.ExtractFileName(normalized);
            if (!fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (GameOptimizer.Tweaks.SystemOps.GameExeFilter.IsGenericOrNonGameExe(fileName))
            {
                if (logSkipped)
                {
                    context.Log.Write(new LogEntry(
                        DateTime.Now,
                        LogLevel.Warning,
                        $"Bỏ qua tiến trình không phải game (launcher/installer/app thường): {fileName}",
                        TweakId));
                }

                continue;
            }

            if (seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    public override TweakState GetCurrentState(TweakContext context)
    {
        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return new TweakState(false, "NVAPI không khả dụng");
        }

        var exes = ResolveExePaths(context);
        if (exes.Count == 0)
        {
            return new TweakState(false, "Chưa chọn file game (.exe) nào trong danh sách Game");
        }

        var profiledGames = 0;
        var optimalGames = 0;
        foreach (var exe in exes)
        {
            var probe = nv.ReadGameProfileDword(exe, NvApiConstants.ReBarEnableId);
            if (probe is null)
            {
                continue;
            }

            profiledGames++;
            var allSet = ReBarSettings.All(s => nv.ReadGameProfileDword(exe, s.SettingId)?.Value == s.Desired);
            if (allSet)
            {
                optimalGames++;
            }
        }

        if (profiledGames == 0)
        {
            return new TweakState(false, "Các game đã chọn chưa có hồ sơ riêng trong NVIDIA Driver");
        }

        return optimalGames == profiledGames
            ? new TweakState(true, $"Đã bật ReBAR cho {optimalGames}/{profiledGames} game có hồ sơ NVIDIA")
            : new TweakState(false, $"{optimalGames}/{profiledGames} game đã bật ReBAR");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return snapshot;
        }

        foreach (var exe in ResolveExePaths(context))
        {
            foreach (var (settingId, _, tag, _) in ReBarSettings)
            {
                var current = nv.ReadGameProfileDword(exe, settingId);
                if (current is null)
                {
                    continue;
                }

                var entry = new ReBarSnapshotEntry(current.ProfileName, current.Applications, current.LocalOverride);
                snapshot.Data[$"Game:{exe}|{tag}"] = JsonSerializer.Serialize(entry);
            }
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return Result(TweakOutcome.Skipped, "NVAPI không khả dụng — bỏ qua Resizable BAR theo game.");
        }

        var exes = ResolveExePaths(context, logSkipped: true);
        if (exes.Count == 0)
        {
            return Result(TweakOutcome.Skipped, "Chưa chọn file game (.exe) hợp lệ nào trong danh sách Game — bỏ qua.");
        }

        var matchedProfiles = 0;
        var pending = new List<(string Exe, uint SettingId, uint Desired, NvidiaGameProfileDword Observed, string Label)>();
        var changes = new List<PlannedChange>();

        foreach (var exe in exes)
        {
            var gameName = GameOptimizer.Tweaks.SystemOps.GameExeFilter.ExtractFileName(exe);
            foreach (var (settingId, desired, _, label) in ReBarSettings)
            {
                var current = nv.ReadGameProfileDword(exe, settingId);
                if (current is null)
                {
                    continue;
                }

                matchedProfiles++;
                if (current.Value == desired)
                {
                    continue;
                }

                pending.Add((exe, settingId, desired, current, label));
                changes.Add(new PlannedChange(
                    $"NVAPI [{gameName}] › {label}",
                    current.Value is null ? "(mặc định)" : $"0x{current.Value.Value:X}",
                    $"0x{desired:X}"));
            }
        }

        if (matchedProfiles == 0)
        {
            return Result(TweakOutcome.Skipped, "Các game đã chọn chưa có hồ sơ riêng trong NVIDIA Driver — bỏ qua.");
        }

        if (pending.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, "Tất cả game đã chọn đã bật Resizable BAR.");
        }

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, $"Sẽ bật Resizable BAR ({pending.Count} giá trị DRS).", changes);
        }

        var ok = true;
        foreach (var (exe, settingId, desired, observed, _) in pending)
        {
            ok &= nv.WriteGameProfileDword(exe, settingId, observed, desired);
        }

        return ok
            ? Result(TweakOutcome.Applied, $"Đã bật Resizable BAR ({pending.Count} giá trị DRS).", changes)
            : Result(TweakOutcome.Failed, "NVAPI không ghi được một phần thiết lập Resizable BAR.", changes);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var entries = new List<(string Exe, uint SettingId, string Profile, string Apps, uint? Local)>();

        foreach (var (key, raw) in snapshot.Data)
        {
            if (!key.StartsWith("Game:", StringComparison.Ordinal))
            {
                continue;
            }

            var pipe = key.LastIndexOf('|');
            if (pipe <= 5)
            {
                continue;
            }

            var exe = key[5..pipe];
            var settingId = SettingIdFromTag(key[(pipe + 1)..]);
            if (settingId is null)
            {
                continue;
            }

            try
            {
                var parsed = JsonSerializer.Deserialize<ReBarSnapshotEntry>(raw);
                if (parsed is not null)
                {
                    entries.Add((exe, settingId.Value, parsed.Profile, parsed.Apps, parsed.Local));
                }
            }
            catch
            {
                // Ignore malformed entry.
            }
        }

        // Backward-compatible support for legacy Count + E0..En snapshots.
        if (entries.Count == 0
            && snapshot.Data.TryGetValue("Count", out var countText)
            && int.TryParse(countText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
            && count > 0)
        {
            for (var i = 0; i < count; i++)
            {
                if (!snapshot.Data.TryGetValue($"E{i}.Exe", out var exe)
                    || !snapshot.Data.TryGetValue($"E{i}.Id", out var idText)
                    || !uint.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var settingId)
                    || !snapshot.Data.TryGetValue($"E{i}.Profile", out var profileName)
                    || !snapshot.Data.TryGetValue($"E{i}.Apps", out var apps))
                {
                    continue;
                }

                uint? origLocal = snapshot.Data.TryGetValue($"E{i}.Local", out var localText)
                    && uint.TryParse(localText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : null;

                entries.Add((exe, settingId, profileName, apps, origLocal));
            }
        }

        if (entries.Count == 0)
        {
            return Reverted("Không có thiết lập Resizable BAR nào để khôi phục.");
        }

        var nv = context.Services.NvApi;
        if (!nv.IsAvailable)
        {
            return Result(TweakOutcome.Failed, "NVAPI không khả dụng để khôi phục Resizable BAR.");
        }

        var ok = true;
        foreach (var (exe, settingId, profileName, apps, origLocal) in entries)
        {
            var current = nv.ReadGameProfileDword(exe, settingId);
            if (current is null || current.ProfileName != profileName || current.Applications != apps)
            {
                ok = false;
                continue;
            }

            if (current.LocalOverride != origLocal)
            {
                ok &= nv.WriteGameProfileDword(exe, settingId, current, origLocal);
            }
        }

        return ok
            ? Reverted("Đã khôi phục Resizable BAR theo game về nguyên trạng.")
            : Result(TweakOutcome.Failed, "Không khôi phục được toàn bộ thiết lập Resizable BAR.");
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

/// <summary>
/// Enables AMD KMD internal large page allocation (KMD_EnableInternalLargePage = 2) on active
/// discrete AMD Radeon adapters (Desktop + AC only) to reduce GPU page-table overhead.
/// </summary>
public sealed class AmdLargePageTweak : RegistryTweakBase
{
    public const string TweakId = "gpu.amdlargepage";

    public AmdLargePageTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Safe, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    protected override string NoTargetsMessage => "Không tìm thấy khóa driver GPU rời AMD trong Display Adapter Class.";

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (!profile.Gpus.Any(g => !g.IsIntegrated && g.Vendor == GpuVendor.Amd))
        {
            return No("Chỉ áp dụng cho GPU rời AMD Radeon.");
        }

        if (profile.IsLaptop)
        {
            return No("Chỉ áp dụng trên máy bàn cắm điện (Desktop AC).");
        }

        if (profile.OnBattery)
        {
            return No("Đang chạy pin — giữ nguyên cấu hình bộ nhớ GPU AMD.");
        }

        return Ok();
    }

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context)
    {
        var targets = new List<RegistryTarget>();
        foreach (var adapterKey in DisplayAdapterHelper.FindAmdDiscreteSubKeys(context.Services.Registry, context.Profile))
        {
            targets.Add(new RegistryTarget(
                RegHive.LocalMachine,
                adapterKey,
                RegistryPaths.KmdEnableInternalLargePage,
                RegValue.DWord(2),
                CreateKeyIfMissing: false));
        }

        return targets;
    }
}

/// <summary>
/// Pins discrete GPU MSI-X interrupts away from Core 0 via Interrupt Management\Affinity Policy
/// (DevicePolicy = 4 IrqPolicySpecifiedProcessors + single-core KAFFINITY AssignmentSetOverride).
/// Strictly requires Desktop + >= 6 physical cores + GPU already using MSI Mode (MSISupported == 1).
/// </summary>
public sealed class GpuIrqAffinityTweak : RegistryTweakBase
{
    public const string TweakId = "gpu.irqaffinity";
    public const long IrqPolicySpecifiedProcessors = 4;

    public GpuIrqAffinityTweak()
        : base(TweakId, TweakCategory.Gpu, RiskLevel.Advanced, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    protected override string NoTargetsMessage => "GPU rời chưa bật MSI Mode (MSISupported = 1) — hãy bật MSI Mode trước khi ghim IRQ.";

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (profile.IsLaptop)
        {
            return No("Chỉ khuyến nghị trên máy bàn (Desktop).");
        }

        if (profile.Cpu.Cores < 6)
        {
            return No("Cần tối thiểu 6 nhân vật lý để ghim riêng ngắt MSI-X GPU khỏi Core 0.");
        }

        var gpu = profile.Gpus.FirstOrDefault(g => !g.IsIntegrated);
        if (gpu is null || !IsPci(gpu.PnpDeviceId))
        {
            return No("Không tìm thấy GPU rời kết nối PCIe.");
        }

        return Ok();
    }

    /// <summary>
    /// Picks a single non-Core-0 logical CPU bit for GPU IRQ steering:
    /// - AMD Dual-CCD X3D: first core of CCD1 (non-V-Cache CCD) so IRQs stay off the gaming V-Cache CCD.
    /// - Intel Hybrid: logical CPU 2 (second P-Core, avoiding Core 0 and avoiding E-Cores).
    /// - Standard multi-core: logical CPU 2 (physical Core 1/2, off Core 0).
    /// </summary>
    public static int SelectTargetLogicalCpu(CpuInfo cpu)
    {
        var threads = Math.Clamp(Math.Max(cpu.Threads, cpu.Cores), 2, 64);
        if (cpu.IsDualCcdX3D && threads >= 16)
        {
            return Math.Min(threads / 2, 62);
        }

        if (cpu.IsHybrid)
        {
            return 2;
        }

        return threads >= 6 ? Math.Min(4, threads - 1) : 2;
    }

    public static byte[] ComputeAffinityMask(CpuInfo cpu) =>
        BitConverter.GetBytes(1UL << SelectTargetLogicalCpu(cpu));

    private static bool IsPci(string pnp) =>
        pnp.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) && !pnp.Contains("..", StringComparison.Ordinal);

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context)
    {
        var gpu = context.Profile.Gpus.FirstOrDefault(g => !g.IsIntegrated);
        if (gpu is null || !IsPci(gpu.PnpDeviceId))
        {
            return Array.Empty<RegistryTarget>();
        }

        var registry = context.Services.Registry;
        var msiPath = $@"{RegistryPaths.EnumRoot}\{gpu.PnpDeviceId}\{RegistryPaths.MsiPropertiesSubKey}";
        var msiEnabled = registry.GetValue(RegHive.LocalMachine, msiPath, RegistryPaths.MsiSupported)?.AsNumber == 1;
        if (!msiEnabled)
        {
            return Array.Empty<RegistryTarget>();
        }

        var affinityPath = $@"{RegistryPaths.EnumRoot}\{gpu.PnpDeviceId}\{RegistryPaths.InterruptAffinityPolicy}";
        var mask = ComputeAffinityMask(context.Profile.Cpu);
        return new[]
        {
            new RegistryTarget(RegHive.LocalMachine, affinityPath, RegistryPaths.DevicePolicy, RegValue.DWord(IrqPolicySpecifiedProcessors), CreateKeyIfMissing: true),
            new RegistryTarget(RegHive.LocalMachine, affinityPath, RegistryPaths.AssignmentSetOverride, RegValue.Binary(mask), CreateKeyIfMissing: true),
        };
    }
}

internal static class DirectXSettingsHelper
{
    public static bool HasFlag(string? raw, string key, string expectedValue)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        foreach (var token in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = token.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var k = token[..eq].Trim();
            var v = token[(eq + 1)..].Trim();
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(v, expectedValue, StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    /// <summary>
    /// Merges <c>key=value;</c> into a semicolon-delimited DirectX settings string while preserving
    /// every other flag in its original order.
    /// </summary>
    public static string MergeFlag(string? existing, string key, string value)
    {
        var entries = new List<string>();
        var replaced = false;

        if (!string.IsNullOrWhiteSpace(existing))
        {
            foreach (var token in existing.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var eq = token.IndexOf('=');
                if (eq > 0 && string.Equals(token[..eq].Trim(), key, StringComparison.OrdinalIgnoreCase))
                {
                    if (!replaced)
                    {
                        entries.Add($"{key}={value}");
                        replaced = true;
                    }
                }
                else
                {
                    entries.Add(token);
                }
            }
        }

        if (!replaced)
        {
            entries.Add($"{key}={value}");
        }

        return string.Join(";", entries) + ";";
    }
}

internal static class DisplayAdapterHelper
{
    /// <summary>
    /// Finds Control\Class\{4d36e968-...}\NNNN subkeys belonging to discrete AMD GPUs.
    /// </summary>
    public static IReadOnlyList<string> FindAmdDiscreteSubKeys(IRegistryAccess registry, HardwareProfile profile)
    {
        var discreteAmdGpus = profile.Gpus.Where(g => !g.IsIntegrated && g.Vendor == GpuVendor.Amd).ToList();
        var result = new List<string>();

        foreach (var sub in registry.GetSubKeyNames(RegHive.LocalMachine, RegistryPaths.DisplayAdapterClass))
        {
            if (sub.Length != 4 || !sub.All(char.IsDigit))
            {
                continue;
            }

            var path = $@"{RegistryPaths.DisplayAdapterClass}\{sub}";
            var matchId = registry.GetValue(RegHive.LocalMachine, path, RegistryPaths.MatchingDeviceId)?.AsText ?? string.Empty;
            var desc = registry.GetValue(RegHive.LocalMachine, path, RegistryPaths.DriverDesc)?.AsText ?? string.Empty;

            var isAmdEntry = matchId.Contains("VEN_1002", StringComparison.OrdinalIgnoreCase)
                || desc.Contains("Radeon", StringComparison.OrdinalIgnoreCase)
                || desc.StartsWith("AMD", StringComparison.OrdinalIgnoreCase);
            if (!isAmdEntry)
            {
                continue;
            }

            // Prefer matching a known discrete AMD GPU from the HardwareProfile so AMD iGPUs are skipped.
            if (discreteAmdGpus.Count > 0)
            {
                var matchesDiscrete = discreteAmdGpus.Any(g =>
                    (!string.IsNullOrEmpty(matchId) && g.PnpDeviceId.StartsWith(matchId, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrEmpty(desc) && string.Equals(g.Name, desc, StringComparison.OrdinalIgnoreCase)));

                if (matchesDiscrete)
                {
                    result.Add(path);
                    continue;
                }
            }

            // Fallback when DriverDesc identifies a discrete Radeon model (e.g. RX 7800 XT) and isn't an iGPU.
            if (!string.IsNullOrEmpty(desc) && !HardwareRules.IsIntegratedGpu(GpuVendor.Amd, desc))
            {
                result.Add(path);
            }
        }

        return result;
    }
}
