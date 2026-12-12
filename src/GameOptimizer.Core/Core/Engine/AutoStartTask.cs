using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using GameOptimizer.Core.Contracts;

namespace GameOptimizer.Core.Engine;

/// <summary>
/// "Khởi động cùng Windows": a Task Scheduler logon task that starts the app hidden in the tray (<see cref="TrayArgument"/>).
/// A task — not the Run key — because the app requires Administrator: a Run-key entry would raise a UAC prompt at
/// every logon, while a task with RunLevel=HighestAvailable starts elevated silently. Off by default; the user turns
/// it on. Removing the task (switch off) leaves nothing behind.
/// </summary>
public sealed class AutoStartTask
{
    public const string TaskName = "1-Click Gaming Optimizer - Autostart";

    /// <summary>Command-line flag: start hidden in the tray instead of opening the window.</summary>
    public const string TrayArgument = "--tray";

    /// <summary>Delay after logon, so the desktop, Wi-Fi and drivers settle before hardware detection runs.</summary>
    public const string LogonDelay = "PT15S";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly ICommandRunner _runner;
    private readonly string _workDirectory;
    private readonly string _schtasks;

    public AutoStartTask(ICommandRunner runner, string workDirectory, string? schtasksPath = null)
    {
        _runner = runner;
        _workDirectory = workDirectory;
        _schtasks = schtasksPath ?? Path.Combine(Environment.SystemDirectory, "schtasks.exe");
    }

    public static bool IsTrayLaunch(IEnumerable<string> args) =>
        args.Any(a => string.Equals(a, TrayArgument, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Task definition. Settings that matter on a laptop: Task Scheduler defaults to "don't start on battery" and
    /// "stop when switching to battery", and to priority 7 (= below-normal process priority) — all overridden here.
    /// </summary>
    public static string BuildXml(string exePath, string userId)
    {
        var exe = SecurityElement.Escape(exePath);
        var user = SecurityElement.Escape(userId);
        var dir = SecurityElement.Escape(Path.GetDirectoryName(exePath) ?? string.Empty);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Chạy 1-Click Gaming Optimizer ngầm dưới khay hệ thống khi đăng nhập (Gaming Boost). Tắt trong app: Công cụ → Khởi động cùng Windows.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{user}</UserId>
                  <Delay>{LogonDelay}</Delay>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{exe}</Command>
                  <Arguments>{TrayArgument}</Arguments>
                  <WorkingDirectory>{dir}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    /// <summary>The &lt;Command&gt; of a task's XML (schtasks /Query /XML output), unescaped; null when absent.</summary>
    public static string? ParseCommand(string taskXml)
    {
        var match = Regex.Match(taskXml, "<Command>(.*?)</Command>", RegexOptions.Singleline);
        if (!match.Success)
        {
            return null;
        }

        return match.Groups[1].Value.Trim().Trim('"')
            .Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&apos;", "'").Replace("&amp;", "&");
    }

    public static bool SamePath(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The registered task's program path, or null when the task does not exist.</summary>
    public string? RegisteredCommand()
    {
        var result = _runner.Run(_schtasks, new[] { "/Query", "/TN", TaskName, "/XML" }, Timeout);
        return result.Success ? ParseCommand(result.StdOut) ?? string.Empty : null;
    }

    public bool Register(string exePath, string userId, out string error)
    {
        error = string.Empty;
        string? xmlPath = null;
        try
        {
            Directory.CreateDirectory(_workDirectory);
            xmlPath = Path.Combine(_workDirectory, $"autostart-task-{Guid.NewGuid():N}.xml");
            // schtasks /XML expects UTF-16 (matches the declaration in the document).
            File.WriteAllText(xmlPath, BuildXml(exePath, userId), Encoding.Unicode);
            var result = _runner.Run(_schtasks, new[] { "/Create", "/TN", TaskName, "/XML", xmlPath, "/F" }, Timeout);
            if (!result.Success)
            {
                error = Describe(result);
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (xmlPath is not null)
            {
                try
                {
                    File.Delete(xmlPath);
                }
                catch
                {
                    // Temp file only.
                }
            }
        }
    }

    /// <summary>Deletes the task. Succeeds when it does not exist.</summary>
    public bool Unregister(out string error)
    {
        error = string.Empty;
        if (RegisteredCommand() is null)
        {
            return true;
        }

        var result = _runner.Run(_schtasks, new[] { "/Delete", "/TN", TaskName, "/F" }, Timeout);
        if (result.Success)
        {
            return true;
        }

        error = Describe(result);
        return false;
    }

    /// <summary>
    /// When the task points at a copy that no longer exists (moved / reinstalled), re-points it at
    /// <paramref name="exePath"/>. Returns true when the task was updated.
    /// </summary>
    public bool RepairIfMoved(string? registeredCommand, string exePath, string userId, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(registeredCommand) || SamePath(registeredCommand, exePath) || File.Exists(registeredCommand))
        {
            return false;
        }

        return Register(exePath, userId, out error);
    }

    private static string Describe(CommandResult result) =>
        result.TimedOut
            ? "schtasks không phản hồi."
            : (string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr).Trim();
}
