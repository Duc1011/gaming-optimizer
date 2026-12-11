namespace GameOptimizer.Tests;

/// <summary>
/// Static audit of the shipped source against the AI.md §2.4 hard blacklist: no security / anti-cheat
/// tampering, no dangerous bcdedit, no pagefile changes, no placebo keys, no process injection.
/// </summary>
public sealed class BlacklistAuditTests
{
    private static readonly string[] Forbidden =
    {
        "bcdedit",
        "useplatformclock",
        "disabledynamictick",
        "tscsyncpolicy",
        "DisableAntiSpyware",
        "DisableRealtimeMonitoring",
        "Set-MpPreference",
        "Add-MpPreference",
        "advfirewall",
        "Set-NetFirewallProfile",
        "EnableVirtualizationBasedSecurity",
        "HypervisorEnforcedCodeIntegrity",
        "PagingFiles",
        "ClearPageFileAtShutdown",
        "SecondLevelDataCache",
        "IOPageLockLimit",
        "AlwaysUnloadDLL",
        "ServiceController",
        "sc.exe",
        "\"sc\"",
        "CreateRemoteThread",
        "WriteProcessMemory",
        "VirtualAllocEx",
        "SetWindowsHookEx",
        "Remove-AppxPackage",
        "wuauserv",
        "XblAuthManager",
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
}
