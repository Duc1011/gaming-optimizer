using System.Runtime.Versioning;
using System.Xml.Linq;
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

        // /XML output is locale-independent across all Windows display languages (unlike /FO LIST /V).
        var result = _runner.Run(SchTasks, new[] { "/Query", "/TN", taskPath, "/XML" }, Timeout);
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

    /// <summary>
    /// Parses scheduled task enabled state from either locale-independent "schtasks /Query /XML"
    /// (<c>&lt;Settings&gt;&lt;Enabled&gt;false&lt;/Enabled&gt;&lt;/Settings&gt;</c>, defaulting to true when omitted)
    /// or legacy "schtasks /Query /FO LIST /V" text output (pure, unit-testable).
    /// </summary>
    public static bool? ParseScheduledTaskEnabled(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var trimmed = output.TrimStart();
        if (trimmed.StartsWith('<'))
        {
            return ParseTaskXmlEnabled(trimmed);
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

    private static bool? ParseTaskXmlEnabled(string xml)
    {
        try
        {
            var doc = XDocument.Parse(xml);
            var root = doc.Root;
            if (root is null || !root.Name.LocalName.Equals("Task", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var settings = root.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("Settings", StringComparison.OrdinalIgnoreCase));
            var enabledEl = settings?.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("Enabled", StringComparison.OrdinalIgnoreCase));
            if (enabledEl is null)
            {
                // Per Windows Task Scheduler schema, omitted <Settings><Enabled> defaults to true.
                return true;
            }

            var text = enabledEl.Value.Trim();
            if (text.Equals("false", StringComparison.OrdinalIgnoreCase) || text == "0")
            {
                return false;
            }

            if (text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "1")
            {
                return true;
            }

            return true;
        }
        catch
        {
            return null;
        }
    }
}
