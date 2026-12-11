using System.Text.Json;
using GameOptimizer.Tweaks.Gpu;
using GameOptimizer.Tweaks.Network;

namespace GameOptimizer.Core.Engine;

/// <summary>
/// Coexistence with WiFiFix ("Wi-Fi Game Optimizer", the user's own app). During a game session WiFiFix holds
/// Wi-Fi power = Max Perf and PCIe ASPM = Off on the active plan — the same two power-plan settings as
/// <see cref="PcieAspmTweak"/> and <see cref="WifiPowerTweak"/>. From WiFiFix v1.2 it re-holds them on whatever plan
/// is active and, at the end of the session, hands back the value this app set rather than its own old copy, so
/// the two apps never undo each other. This class only reads WiFiFix's state file to explain that in the log.
/// </summary>
public static class WiFiFixInterop
{
    /// <summary>Power-plan settings both apps write.</summary>
    public static readonly IReadOnlySet<string> SharedTweakIds = new HashSet<string>(StringComparer.Ordinal)
    {
        PcieAspmTweak.TweakId, WifiPowerTweak.TweakId,
    };

    /// <summary>%LOCALAPPDATA%\WiFiGameOptimizer\wifi-gamemode.json — written by WiFiFix's StateStore.</summary>
    public static string StatePath(string localAppData) =>
        Path.Combine(localAppData, "WiFiGameOptimizer", "wifi-gamemode.json");

    /// <summary>True only when WiFiFix's Wi-Fi Game Mode session is active ("Active": true). Never throws.</summary>
    public static bool IsSessionActive(string localAppData)
    {
        try
        {
            var path = StatePath(localAppData);
            if (!File.Exists(path))
            {
                return false;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(stream);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("Active", out var active)
                && active.ValueKind == JsonValueKind.True;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Log line for an apply / restore that touches a shared setting while a WiFiFix session is active; null otherwise.
    /// </summary>
    public static string? BuildNotice(bool sessionActive, IEnumerable<string> touchedTweakIds, bool restoring)
    {
        if (!sessionActive || !touchedTweakIds.Any(SharedTweakIds.Contains))
        {
            return null;
        }

        var notice = "WiFiFix đang trong phiên game: nó giữ Wi-Fi Max Perf + PCIe ASPM Off tới hết phiên, "
            + "rồi trả lại đúng giá trị app này vừa đặt — Wi-Fi không bị ảnh hưởng, hai app không giành nhau.";
        return restoring
            ? notice
            : notice + " Nếu PCIe ASPM đang Off sẵn do WiFiFix giữ, sau khi thoát game mục này có thể hiện \"chưa áp dụng\" — bấm tối ưu lại một lần.";
    }
}
