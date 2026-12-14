using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Tests;

/// <summary>
/// Static audit of the shipped source against the AI.md §2.4 permanent hard blacklist: no disabled Defender,
/// no firewall tampering, no dangerous bcdedit clock hacks, no pagefile changes, no placebo keys, no process
/// injection, no WinRing0 driver. Opt-in sensitive tweaks are structurally enforced to PresetLevel.CustomOnly.
/// </summary>
public sealed class BlacklistAuditTests
{
    private static readonly string[] Forbidden =
    {
        "useplatformclock",
        "tscsyncpolicy",
        "DisableAntiSpyware",
        "DisableRealtimeMonitoring",
        "Set-MpPreference",
        "advfirewall",
        "Set-NetFirewallProfile",
        "PagingFiles",
        "ClearPageFileAtShutdown",
        "SecondLevelDataCache",
        "IOPageLockLimit",
        "AlwaysUnloadDLL",
        "sc.exe",
        "\"sc\"",
        "CreateRemoteThread",
        "WriteProcessMemory",
        "VirtualAllocEx",
        "SetWindowsHookEx",
        "Remove-AppxPackage",
        "wuauserv",
        "XblAuthManager",
        "WinRing0",
    };

    private static readonly string[] OptInSensitiveIds =
    {
        "sys.vbs.off",
        "cpu.mitigations",
        "cpu.dynamictick",
        "gpu.irqaffinity",
        "sys.defender.exclusions",
        "sys.services",
        "sys.cfg.game",
        "mem.compression",
        "mem.largepages",
        "sys.tasks",
        "gpu.amdlargepage",
        "sys.nvme",
    };

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GameOptimizer.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("GameOptimizer.sln not found");
    }

    [Test]
    public void ShippedSource_ContainsNoBlacklistedOperation()
    {
        var src = Path.Combine(RepoRoot(), "src");
        var files = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();

        Assert.True(files.Count > 20, "source files not found");
        var hits = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (var token in Forbidden)
            {
                if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    hits.Add($"{Path.GetFileName(file)}: {token}");
                }
            }
        }

        Assert.True(hits.Count == 0, "Blacklisted tokens found:\n    " + string.Join("\n    ", hits));
    }

    [Test]
    public void OptInSensitiveTweaks_AreStrictlyCustomOnly()
    {
        var catalog = TweakCatalog.CreateDefault();
        var byId = catalog.ToDictionary(t => t.Id, StringComparer.Ordinal);

        foreach (var id in OptInSensitiveIds)
        {
            Assert.True(byId.TryGetValue(id, out var tweak), $"Missing opt-in sensitive tweak: {id}");
            Assert.Equal(PresetLevel.CustomOnly, tweak!.MinPreset, $"{id} must be PresetLevel.CustomOnly");
        }

        var profiles = new[]
        {
            Profiles.Desktop(),
            Profiles.Desktop(gpu: Profiles.Rx7800Xt),
            Profiles.Laptop(onBattery: false),
            Profiles.Laptop(onBattery: true),
            Profiles.RyzenLaptop(onBattery: false),
        };
        var presets = new[] { UserPreset.Cool, UserPreset.Balanced, UserPreset.Competitive };

        foreach (var profile in profiles)
        {
            using var env = new TestEnvironment(profile);
            foreach (var preset in presets)
            {
                var plan = env.Orchestrator.BuildPlan(profile, preset);
                foreach (var id in OptInSensitiveIds)
                {
                    var item = plan.Single(p => p.Tweak.Id == id);
                    Assert.False(item.Selected, $"{id} must never be auto-selected in {preset} on {profile.FormFactor}");
                }
            }
        }
    }
}
