using System.Runtime.Versioning;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Hardware;

namespace GameOptimizer.Core.Platform;

/// <summary>
/// Structured, allowlisted system command service for opt-in Advanced tweaks:
///   - bcdedit (strictly allowlisted to disabledynamictick and vsmlaunchtype — NEVER HPET/clock forcing!)
///   - Windows Defender folder exclusions (Add/Remove/Get-MpPreference — keeps real-time protection ON)
///   - Per-game Exploit Protection CFG (Get/Set-ProcessMitigation)
///   - Memory Compression (Get/Enable/Disable-MMAgent)
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsSystemCommandService : ISystemCommandService
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    // Strictly allowlisted BCDEdit identifiers — HPET/clock-forcing flags are permanently forbidden.
    private static readonly HashSet<string> AllowedBcdKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "disabledynamictick",
        "vsmlaunchtype",
    };

    private readonly ProcessRunner _runner;

    public WindowsSystemCommandService(ProcessRunner runner) => _runner = runner;

    private static string BcdEdit => ProcessRunner.System32("bcdedit.exe");

    public string? ReadBcdValue(string key)
    {
        if (!AllowedBcdKeys.Contains(key))
        {
            return null;
        }

        var r = _runner.Run(BcdEdit, new[] { "/enum", "{current}" }, Timeout);
        return r.Success ? ParseBcdEnumValue(r.StdOut, key) : null;
    }

    public bool SetBcdValue(string key, string value)
    {
        if (!AllowedBcdKeys.Contains(key) || string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return _runner.Run(BcdEdit, new[] { "/set", "{current}", key, value.Trim() }, Timeout).Success;
    }

    public bool DeleteBcdValue(string key)
    {
        if (!AllowedBcdKeys.Contains(key))
        {
            return false;
        }

        var r = _runner.Run(BcdEdit, new[] { "/deletevalue", "{current}", key }, Timeout);
        return r.Success || ReadBcdValue(key) is null;
    }

    public IReadOnlyList<string>? GetDefenderExclusions()
    {
        try
        {
            var r = _runner.Run(
                ProcessRunner.WindowsPowerShell,
                new[]
                {
                    "-NoProfile",
                    "-NonInteractive",
                    "-Command",
                    "$p = (Get-MpPreference -ErrorAction Stop).ExclusionPath; if ($p) { $p -join \"`n\" }",
                },
                Timeout);
            if (!r.Success)
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(r.StdOut))
            {
                return Array.Empty<string>();
            }

            return r.StdOut
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return null;
        }
    }

    public bool AddDefenderExclusion(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return false;
        }

        var escaped = EscapePsSingleQuoted(folderPath.Trim());
        var r = _runner.Run(
            ProcessRunner.WindowsPowerShell,
            new[] { "-NoProfile", "-NonInteractive", "-Command", $"Add-MpPreference -ExclusionPath '{escaped}'" },
            Timeout);
        return r.Success;
    }

    public bool RemoveDefenderExclusion(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return false;
        }

        var escaped = EscapePsSingleQuoted(folderPath.Trim());
        var r = _runner.Run(
            ProcessRunner.WindowsPowerShell,
            new[] { "-NoProfile", "-NonInteractive", "-Command", $"Remove-MpPreference -ExclusionPath '{escaped}'" },
            Timeout);
        return r.Success;
    }

    public bool? GetProcessCfgDisabled(string executableName)
    {
        var name = SanitizeExeName(executableName);
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var escaped = EscapePsSingleQuoted(name);
        var output = _runner.PowerShell(
            $"$m = Get-ProcessMitigation -Name '{escaped}' -ErrorAction SilentlyContinue; if ($m) {{ $m.Cfg.Enable }}",
            Timeout);
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var val = output.Split('\n')[0].Trim();
        if (val.Equals("OFF", StringComparison.OrdinalIgnoreCase) || val.Equals("False", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (val.Equals("ON", StringComparison.OrdinalIgnoreCase) || val.Equals("True", StringComparison.OrdinalIgnoreCase) || val.Equals("NOTSET", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return null;
    }

    public bool SetProcessCfgDisabled(string executableName, bool disabled)
    {
        var name = SanitizeExeName(executableName);
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        var escaped = EscapePsSingleQuoted(name);
        var cmd = disabled
            ? $"Set-ProcessMitigation -Name '{escaped}' -Disable CFG"
            : $"Set-ProcessMitigation -Name '{escaped}' -Remove -Disable CFG";
        var r = _runner.Run(
            ProcessRunner.WindowsPowerShell,
            new[] { "-NoProfile", "-NonInteractive", "-Command", cmd },
            Timeout);
        return r.Success;
    }

    public bool? GetMemoryCompressionEnabled()
    {
        var output = _runner.PowerShell("(Get-MMAgent).MemoryCompression", Timeout);
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        var val = output.Split('\n')[0].Trim();
        if (val.Equals("True", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (val.Equals("False", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return null;
    }

    public bool SetMemoryCompressionEnabled(bool enabled)
    {
        var cmd = enabled ? "Enable-MMAgent -MemoryCompression" : "Disable-MMAgent -MemoryCompression";
        var r = _runner.Run(
            ProcessRunner.WindowsPowerShell,
            new[] { "-NoProfile", "-NonInteractive", "-Command", cmd },
            Timeout);
        return r.Success;
    }

    public bool? IsSystemDriveBitLockerProtected()
    {
        var drive = ResolveSystemDrive();
        try
        {
            var rows = Cim.Query(
                @"root\cimv2\Security\MicrosoftVolumeEncryption",
                "Win32_EncryptableVolume",
                $"DriveLetter = '{drive}'",
                "ProtectionStatus");
            if (rows.Count > 0)
            {
                return rows[0].Int("ProtectionStatus") switch
                {
                    1 => true,
                    0 => false,
                    _ => null,
                };
            }
        }
        catch
        {
            // Fall back to manage-bde below.
        }

        try
        {
            var r = _runner.Run(ProcessRunner.System32("manage-bde.exe"), new[] { "-status", drive }, Timeout);
            return r.Success ? ParseManageBdeProtection(r.StdOut) : null;
        }
        catch
        {
            return null;
        }
    }

    public bool SuspendSystemDriveBitLocker(int rebootCount = 1)
    {
        var count = Math.Clamp(rebootCount, 1, 15);
        try
        {
            var r = _runner.Run(
                ProcessRunner.WindowsPowerShell,
                new[]
                {
                    "-NoProfile",
                    "-NonInteractive",
                    "-Command",
                    $"Suspend-BitLocker -MountPoint $env:SystemDrive -RebootCount {count} -ErrorAction Stop",
                },
                Timeout);
            return r.Success;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Parses "manage-bde -status" output for Protection On/Off (pure, unit-testable).</summary>
    public static bool? ParseManageBdeProtection(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        foreach (var raw in output.Split('\n'))
        {
            var colon = raw.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var key = raw[..colon].Trim();
            if (!key.Contains("Protection Status", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var val = raw[(colon + 1)..].Trim();
            if (val.Contains("Protection On", StringComparison.OrdinalIgnoreCase)
                || val.Equals("On", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (val.Contains("Protection Off", StringComparison.OrdinalIgnoreCase)
                || val.Equals("Off", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return null;
    }

    /// <summary>
    /// Normalizes localized bcdedit Yes/No strings into canonical "yes" or "no" (returns trimmed lowercase
    /// for other values, or null when blank).
    /// </summary>
    public static string? NormalizeBcdYesNo(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var norm = raw.Trim().ToLowerInvariant();
        return norm switch
        {
            "yes" or "có" or "ja" or "oui" or "sí" or "si" or "sim" or "true" or "1" or "да" or "はい" or "是" => "yes",
            "no" or "không" or "nein" or "non" or "não" or "false" or "0" or "нет" or "いいえ" or "否" => "no",
            _ => norm,
        };
    }

    /// <summary>True when a localized bcdedit boolean value means Yes / Enabled (English, Vietnamese, etc.).</summary>
    public static bool IsBcdAffirmative(string? value) => NormalizeBcdYesNo(value) == "yes";

    private static string ResolveSystemDrive()
    {
        var env = Environment.GetEnvironmentVariable("SystemDrive");
        if (!string.IsNullOrWhiteSpace(env) && env.Length >= 2 && char.IsLetter(env[0]) && env[1] == ':')
        {
            return env[..2].ToUpperInvariant();
        }

        var root = Path.GetPathRoot(Environment.SystemDirectory);
        return !string.IsNullOrWhiteSpace(root) && root.Length >= 2 ? root[..2].ToUpperInvariant() : "C:";
    }

    /// <summary>Parses a key's value from "bcdedit /enum {current}" output (pure, unit-testable).</summary>
    public static string? ParseBcdEnumValue(string output, string key)
    {
        if (string.IsNullOrWhiteSpace(output) || string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith(key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.Length > key.Length && char.IsWhiteSpace(line[key.Length]))
            {
                return line[key.Length..].Trim();
            }
        }

        return null;
    }

    private static string EscapePsSingleQuoted(string value) => value.Replace("'", "''");

    private static string SanitizeExeName(string executableName)
    {
        var name = Path.GetFileName(executableName.Trim());
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(new[] { ';', '|', '&', '$', '`', '\r', '\n' }) >= 0)
        {
            return string.Empty;
        }

        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
    }
}
