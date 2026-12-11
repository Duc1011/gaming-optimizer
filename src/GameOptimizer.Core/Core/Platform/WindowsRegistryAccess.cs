using System.Runtime.Versioning;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;
using Microsoft.Win32;

namespace GameOptimizer.Core.Platform;

/// <summary>Real registry, always through the 64-bit view (no WOW6432Node redirection, AI.md §6.1).</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsRegistryAccess : IRegistryAccess
{
    private static RegistryKey OpenBase(RegHive hive) =>
        RegistryKey.OpenBaseKey(
            hive == RegHive.LocalMachine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
            Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);

    public bool KeyExists(RegHive hive, string keyPath)
    {
        using var root = OpenBase(hive);
        using var key = root.OpenSubKey(keyPath, writable: false);
        return key is not null;
    }

    public RegValue? GetValue(RegHive hive, string keyPath, string valueName)
    {
        using var root = OpenBase(hive);
        using var key = root.OpenSubKey(keyPath, writable: false);
        if (key is null)
        {
            return null;
        }

        var raw = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (raw is null)
        {
            return null;
        }

        return key.GetValueKind(valueName) switch
        {
            RegistryValueKind.DWord => RegValue.DWord(unchecked((uint)Convert.ToInt32(raw))),
            RegistryValueKind.QWord => new RegValue(RegKind.QWord, Convert.ToInt64(raw)),
            RegistryValueKind.String => new RegValue(RegKind.String, raw as string ?? string.Empty),
            RegistryValueKind.ExpandString => new RegValue(RegKind.ExpandString, raw as string ?? string.Empty),
            RegistryValueKind.MultiString => new RegValue(RegKind.MultiString, raw as string[] ?? Array.Empty<string>()),
            _ => new RegValue(RegKind.Binary, raw as byte[] ?? Array.Empty<byte>()),
        };
    }

    public void SetValue(RegHive hive, string keyPath, string valueName, RegValue value)
    {
        using var root = OpenBase(hive);
        using var key = root.CreateSubKey(keyPath, writable: true)
            ?? throw new UnauthorizedAccessException($"Không mở được {keyPath}");

        switch (value.Kind)
        {
            case RegKind.DWord:
                key.SetValue(valueName, unchecked((int)(uint)Convert.ToInt64(value.Data)), RegistryValueKind.DWord);
                break;
            case RegKind.QWord:
                key.SetValue(valueName, Convert.ToInt64(value.Data), RegistryValueKind.QWord);
                break;
            case RegKind.String:
                key.SetValue(valueName, (string)value.Data, RegistryValueKind.String);
                break;
            case RegKind.ExpandString:
                key.SetValue(valueName, (string)value.Data, RegistryValueKind.ExpandString);
                break;
            case RegKind.MultiString:
                key.SetValue(valueName, (string[])value.Data, RegistryValueKind.MultiString);
                break;
            default:
                key.SetValue(valueName, (byte[])value.Data, RegistryValueKind.Binary);
                break;
        }
    }

    public void DeleteValue(RegHive hive, string keyPath, string valueName)
    {
        using var root = OpenBase(hive);
        using var key = root.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public void DeleteKeyIfEmpty(RegHive hive, string keyPath)
    {
        var trimmed = keyPath.TrimEnd('\\');
        var slash = trimmed.LastIndexOf('\\');
        if (slash <= 0)
        {
            return; // Never delete top-level keys.
        }

        using var root = OpenBase(hive);
        using (var key = root.OpenSubKey(trimmed, writable: false))
        {
            if (key is null || key.ValueCount > 0 || key.SubKeyCount > 0)
            {
                return;
            }
        }

        using var parent = root.OpenSubKey(trimmed[..slash], writable: true);
        parent?.DeleteSubKey(trimmed[(slash + 1)..], throwOnMissingSubKey: false);
    }

    public IReadOnlyList<string> GetSubKeyNames(RegHive hive, string keyPath)
    {
        using var root = OpenBase(hive);
        using var key = root.OpenSubKey(keyPath, writable: false);
        return key?.GetSubKeyNames() ?? Array.Empty<string>();
    }

    public IReadOnlyList<string> GetValueNames(RegHive hive, string keyPath)
    {
        using var root = OpenBase(hive);
        using var key = root.OpenSubKey(keyPath, writable: false);
        return key?.GetValueNames() ?? Array.Empty<string>();
    }
}
