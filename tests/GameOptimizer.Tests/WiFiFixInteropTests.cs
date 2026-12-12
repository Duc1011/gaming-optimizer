using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Tweaks.Cpu;
using GameOptimizer.Tweaks.Gpu;
using GameOptimizer.Tweaks.Network;

namespace GameOptimizer.Tests;

/// <summary>Coexistence with the user's WiFiFix app, which holds the same Wi-Fi power / PCIe ASPM plan settings per game session.</summary>
public sealed class WiFiFixInteropTests
{
    private static string TempLocalAppData()
    {
        var dir = Path.Combine(Path.GetTempPath(), "go-wfx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void WriteState(string localAppData, string json)
    {
        var path = WiFiFixInterop.StatePath(localAppData);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    [Test]
    public void SessionActive_OnlyWhenStateFileSaysActiveTrue()
    {
        var root = TempLocalAppData();
        try
        {
            Assert.False(WiFiFixInterop.IsSessionActive(root), "WiFiFix not installed");

            WriteState(root, "null");
            Assert.False(WiFiFixInterop.IsSessionActive(root), "session ended (StateStore saves null)");

            WriteState(root, "{ \"AdapterName\": \"Wi-Fi\", \"Active\": false }");
            Assert.False(WiFiFixInterop.IsSessionActive(root), "backup written but not active yet");

            WriteState(root, "{ \"AdapterName\": \"Wi-Fi\", \"Active\": true, \"Guards\": [] }");
            Assert.True(WiFiFixInterop.IsSessionActive(root), "active session");

            WriteState(root, "{ broken");
            Assert.False(WiFiFixInterop.IsSessionActive(root), "corrupt file never throws");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void SharedIds_AreExactlyTheTwoPlanSettingsWiFiFixHolds()
    {
        Assert.True(WiFiFixInterop.SharedTweakIds.Contains(PcieAspmTweak.TweakId), "PCIe ASPM");
        Assert.True(WiFiFixInterop.SharedTweakIds.Contains(WifiPowerTweak.TweakId), "Wi-Fi power saving");
        Assert.Equal(2, WiFiFixInterop.SharedTweakIds.Count, "nothing else overlaps");
    }

    [Test]
    public void Notice_OnlyWhenSessionActiveAndASharedSettingIsTouched()
    {
        Assert.True(WiFiFixInterop.BuildNotice(false, new[] { PcieAspmTweak.TweakId }, restoring: false) is null, "no session");
        Assert.True(WiFiFixInterop.BuildNotice(true, new[] { PowerPlanTweak.TweakId }, restoring: false) is null, "unrelated tweaks");

        var apply = WiFiFixInterop.BuildNotice(true, new[] { PowerPlanTweak.TweakId, PcieAspmTweak.TweakId }, restoring: false);
        Assert.True(apply is not null, "Esports during a session");
        Assert.True(apply!.Contains("bấm tối ưu lại"), "apply explains the possible 'chưa áp dụng'");

        var restore = WiFiFixInterop.BuildNotice(true, new[] { WifiPowerTweak.TweakId }, restoring: true);
        Assert.True(restore is not null, "restore during a session");
        Assert.False(restore!.Contains("bấm tối ưu lại"), "restore needs no re-apply hint");
    }

    [Test]
    public void EsportsAndCoolBothTouchPcieAspm_SoTheNoticeCoversPresetSwitches()
    {
        using var env = new TestEnvironment(Profiles.RyzenLaptop(onBattery: false));
        Assert.True(PresetRules.ConflictsToUndo(env.Catalog, env.Profile, UserPreset.Cool).Contains(PcieAspmTweak.TweakId),
            "Siêu mát undoes PCIe ASPM — WiFiFix must be told about it via the notice");
        Assert.True(PresetRules.ConflictsToUndo(env.Catalog, env.Profile, UserPreset.Balanced).Contains(PcieAspmTweak.TweakId),
            "Cân bằng undoes it too");
    }
}
