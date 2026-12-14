using System.Runtime.Versioning;
using GameOptimizer.Core.Contracts;

namespace GameOptimizer.Core.Platform;

/// <summary>Safe schtasks.exe wrapper for querying and toggling Windows telemetry/maintenance scheduled tasks.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsScheduledTaskService : IScheduledTaskService
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly ICommandRunner _runner;

    public WindowsScheduledTaskService(ICommandRunner runner) => _runner = runner;

    private static string SchTasks => ProcessRunner.System32("schtasks.exe");

    public bool? IsEnabled(string taskPath)
    {
        if (string.IsNullOrWhiteSpace(taskPath))
        {
            return null;
        }

        var result = _runner.Run(SchTasks, new[] { "/Query", "/TN", taskPath, "/FO", "LIST", "/V" }, Timeout);
        if (!result.Success || string.IsNullOrWhiteSpace(result.StdOut))
        {
            return null;
        }

        return ParseScheduledTaskEnabled(result.StdOut);
    }

    public bool SetEnabled(string taskPath, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(taskPath))
        {
            return false;
        }

        var flag = enabled ? "/ENABLE" : "/DISABLE";
        return _runner.Run(SchTasks, new[] { "/Change", "/TN", taskPath, flag }, Timeout).Success;
    }

    /// <summary>Parses "schtasks /Query /FO LIST /V" output for Enabled/Disabled state (pure, unit-testable).</summary>
    public static bool? ParseScheduledTaskEnabled(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        foreach (var line in output.Split('\n'))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var key = line[..colon].Trim();
            var val = line[(colon + 1)..].Trim();

            if (key.Equals("Scheduled Task State", StringComparison.OrdinalIgnoreCase)
                || key.Equals("Status", StringComparison.OrdinalIgnoreCase))
            {
                if (val.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (val.Equals("Enabled", StringComparison.OrdinalIgnoreCase)
                    || val.Equals("Ready", StringComparison.OrdinalIgnoreCase)
                    || val.Equals("Running", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return null;
    }
}
