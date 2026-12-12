using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Tweaks.Gpu;

/// <summary>Replays app-owned snapshots written before driver profiles became user-managed.</summary>
internal sealed class LegacyNvidiaProfileRestore : TweakBase
{
    private readonly uint _settingId;

    private LegacyNvidiaProfileRestore(string id, uint settingId)
        : base(id, TweakCategory.Gpu, RiskLevel.Moderate, PresetLevel.CustomOnly, requiresReboot: false) => _settingId = settingId;

    internal static ITweak? Find(string id) => id switch
    {
        "gpu.nvgamefps" => new LegacyNvidiaProfileRestore(id, NvApiConstants.FrameRateLimiterId),
        "gpu.nvgamepower" => new LegacyNvidiaProfileRestore(id, NvApiConstants.PreferredPStateId),
        _ => null,
    };

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => No("Chỉ dùng để khôi phục bản sao lưu cũ.");

    public override TweakState GetCurrentState(TweakContext context) => new(false, "Chỉ dùng để khôi phục bản sao lưu cũ.");

    public override TweakSnapshot? CaptureSnapshot(TweakContext context) => null;

    public override TweakResult Apply(TweakContext context, bool dryRun) => Result(TweakOutcome.Skipped, "Hồ sơ theo game do người dùng quản lý.");

    public override bool Verify(TweakContext context) => false;

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        if (snapshot.NvidiaGameSetting is not { } saved)
        {
            return Reverted("Không có thiết lập NVIDIA cần hoàn tác.");
        }

        var nvApi = context.Services.NvApi;
        var original = saved.Original;
        var current = nvApi.ReadGameProfileDword(saved.ExecutablePath, _settingId);
        if (current is null || current.ProfileName != original.ProfileName || current.Applications != original.Applications)
        {
            return Result(TweakOutcome.Failed, "Chưa tìm lại được đúng hồ sơ NVIDIA trong bản sao lưu.");
        }

        if (current.LocalOverride == original.LocalOverride)
        {
            return Reverted("Hồ sơ NVIDIA đã có thiết lập gốc.");
        }

        if (!nvApi.WriteGameProfileDword(saved.ExecutablePath, _settingId, current, original.LocalOverride)
            || nvApi.ReadGameProfileDword(saved.ExecutablePath, _settingId) is not { } restored
            || restored.ProfileName != original.ProfileName || restored.Applications != original.Applications
            || restored.LocalOverride != original.LocalOverride)
        {
            return Result(TweakOutcome.Failed, "Chưa xác nhận được việc khôi phục hồ sơ NVIDIA. Bản sao lưu vẫn được giữ.");
        }

        return Reverted("Đã khôi phục hồ sơ NVIDIA từ bản sao lưu cũ.");
    }
}
