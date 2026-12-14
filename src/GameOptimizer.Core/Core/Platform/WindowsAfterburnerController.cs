using System.Diagnostics;
using System.Runtime.Versioning;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using Microsoft.Win32;

namespace GameOptimizer.Core.Platform;

/// <summary>
/// Launches / closes the user's installed MSI Afterburner (+ RTSS overlay). Finding it never scans whole drives:
/// user path → running process → MSI registry keys → App Paths → default install folders.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsAfterburnerController : IAfterburnerController
{
    private static readonly string[] RegistryKeys =
    {
        @"SOFTWARE\WOW6432Node\MSI\Afterburner",
        @"SOFTWARE\MSI\Afterburner",
    };

    public bool IsAfterburnerRunning => AnyRunning(AfterburnerLocator.AfterburnerProcess);

    public bool IsOverlayRunning => AfterburnerLocator.OverlayProcesses.Any(AnyRunning);

    public string? Locate(string? customPath) => AfterburnerLocator.Locate(Candidates(customPath), File.Exists);

    public bool Start(string afterburnerExe, out string error)
    {
        error = string.Empty;
        try
        {
            if (!File.Exists(afterburnerExe))
            {
                error = "Không tìm thấy file MSIAfterburner.exe.";
                return false;
            }

            // Afterburner itself starts RTSS when its On-Screen Display is enabled.
            using var process = Process.Start(new ProcessStartInfo(afterburnerExe)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(afterburnerExe) ?? string.Empty,
            });
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool ApplyProfile(string afterburnerExe, int profileNumber, out string error)
    {
        error = string.Empty;
        if (profileNumber is < 1 or > 5)
        {
            error = "Profile MSI Afterburner phải nằm trong khoảng 1–5.";
            return false;
        }

        try
        {
            if (!File.Exists(afterburnerExe))
            {
                error = "Không tìm thấy file MSIAfterburner.exe.";
                return false;
            }

            using var process = Process.Start(new ProcessStartInfo(afterburnerExe, $"-Profile{profileNumber}")
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(afterburnerExe) ?? string.Empty,
            });
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public int Stop(out string error)
    {
        error = string.Empty;
        var closed = 0;
        var failures = new List<string>();

        // Afterburner first (graceful close lets it save its settings), then the overlay server and its helpers.
        closed += CloseAll(AfterburnerLocator.AfterburnerProcess, graceful: true, requireRtssPath: false, failures);
        foreach (var name in AfterburnerLocator.OverlayProcesses)
        {
            closed += CloseAll(name, graceful: false, requireRtssPath: false, failures);
        }

        foreach (var name in AfterburnerLocator.OverlayHelperProcesses)
        {
            closed += CloseAll(name, graceful: false, requireRtssPath: true, failures);
        }

        error = string.Join("; ", failures);
        return closed;
    }

    private static int CloseAll(string name, bool graceful, bool requireRtssPath, List<string> failures)
    {
        var closed = 0;
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try
                {
                    if (requireRtssPath && !AfterburnerLocator.IsRtssPath(TryPath(process)))
                    {
                        continue;
                    }

                    if (graceful && process.CloseMainWindow() && process.WaitForExit(2000))
                    {
                        closed++;
                        continue;
                    }

                    if (!process.HasExited)
                    {
                        process.Kill();
                        process.WaitForExit(2000);
                    }

                    closed++;
                }
                catch (Exception ex)
                {
                    failures.Add($"{name}: {ex.Message}");
                }
            }
        }

        return closed;
    }

    private static IEnumerable<string?> Candidates(string? customPath)
    {
        yield return customPath;

        foreach (var process in Process.GetProcessesByName(AfterburnerLocator.AfterburnerProcess))
        {
            using (process)
            {
                yield return TryPath(process);
            }
        }

        foreach (var keyPath in RegistryKeys)
        {
            foreach (var value in ReadValues(keyPath, "InstallPath", "Path", string.Empty))
            {
                yield return value;
            }
        }

        foreach (var value in ReadValues(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\MSIAfterburner.exe", string.Empty, "Path"))
        {
            yield return value;
        }

        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "MSI Afterburner");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MSI Afterburner");
    }

    private static IEnumerable<string?> ReadValues(string keyPath, params string[] names)
    {
        var values = new List<string?>();
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(keyPath);
            if (key is not null)
            {
                values.AddRange(names.Select(n => key.GetValue(n) as string));
            }
        }
        catch
        {
            // Unreadable key: just not a candidate.
        }

        return values;
    }

    private static string? TryPath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    private static bool AnyRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var p in processes)
        {
            p.Dispose();
        }

        return processes.Length > 0;
    }
}
