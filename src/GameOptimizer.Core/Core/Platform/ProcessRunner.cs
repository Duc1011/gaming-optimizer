using System.Diagnostics;
using System.Runtime.Versioning;
using GameOptimizer.Core.Contracts;

namespace GameOptimizer.Core.Platform;

/// <summary>
/// Runs system tools without a flashing console window (AI.md §6.2): absolute System32 paths
/// (no PATH hijack), argument list (no shell parsing), captured stdout/stderr, hard timeout.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ProcessRunner : ICommandRunner
{
    public static string System32(string exe) => Path.Combine(Environment.SystemDirectory, exe);

    public static string WindowsPowerShell =>
        Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");

    public CommandResult Run(string executable, IEnumerable<string> arguments, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi);
        if (process is null)
        {
            return new CommandResult(-1, string.Empty, "Không khởi động được tiến trình.", false);
        }

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit((int)timeout.TotalMilliseconds))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Process may have exited in the meantime.
            }

            return new CommandResult(-1, string.Empty, "Hết thời gian chờ.", true);
        }

        process.WaitForExit();
        return new CommandResult(process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult(), false);
    }

    /// <summary>Runs a Windows PowerShell one-liner and returns trimmed stdout (null on failure).</summary>
    public string? PowerShell(string command, TimeSpan timeout)
    {
        var r = Run(
            WindowsPowerShell,
            new[] { "-NoProfile", "-NonInteractive", "-Command", command },
            timeout);
        return r.Success ? r.StdOut.Trim() : null;
    }
}
