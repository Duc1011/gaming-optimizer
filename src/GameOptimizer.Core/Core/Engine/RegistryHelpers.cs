using System.Globalization;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Engine;

public static class RegistryValueComparer
{
    public static bool AreEqual(RegValue? a, RegValue? b)
    {
        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        if (IsNumeric(a.Kind) && IsNumeric(b.Kind))
        {
            return Convert.ToInt64(a.Data) == Convert.ToInt64(b.Data);
        }

        if (IsText(a.Kind) && IsText(b.Kind))
        {
            return string.Equals(a.Data as string, b.Data as string, StringComparison.OrdinalIgnoreCase);
        }

        if (a.Kind == RegKind.MultiString && b.Kind == RegKind.MultiString)
        {
            return ((string[])a.Data).SequenceEqual((string[])b.Data, StringComparer.OrdinalIgnoreCase);
        }

        if (a.Kind == RegKind.Binary && b.Kind == RegKind.Binary)
        {
            return ((byte[])a.Data).AsSpan().SequenceEqual((byte[])b.Data);
        }

        return false;
    }

    public static string Format(RegValue? value)
    {
        if (value is null)
        {
            return "(chưa có)";
        }

        return value.Kind switch
        {
            RegKind.DWord or RegKind.QWord => FormatNumber(Convert.ToInt64(value.Data)),
            RegKind.String or RegKind.ExpandString => $"\"{value.Data}\"",
            RegKind.MultiString => string.Join(" | ", (string[])value.Data),
            _ => $"{((byte[])value.Data).Length} bytes",
        };
    }

    private static string FormatNumber(long n) =>
        n is >= 0 and < 10 ? n.ToString(CultureInfo.InvariantCulture) : $"{n} (0x{n:X})";

    private static bool IsNumeric(RegKind k) => k is RegKind.DWord or RegKind.QWord;

    private static bool IsText(RegKind k) => k is RegKind.String or RegKind.ExpandString;
}

public static class RegistrySnapshotHelper
{
    public static RegistryValueSnapshot Capture(IRegistryAccess registry, RegHive hive, string keyPath, string valueName)
    {
        var keyExists = registry.KeyExists(hive, keyPath);
        var value = keyExists ? registry.GetValue(hive, keyPath, valueName) : null;
        return RegistryValueSnapshot.From(hive, keyPath, valueName, keyExists, value);
    }

    /// <summary>Puts one value back exactly as captured (re-creates, rewrites or deletes).</summary>
    public static void Restore(IRegistryAccess registry, RegistryValueSnapshot snapshot)
    {
        var original = snapshot.ToRegValue();
        if (original is not null)
        {
            registry.SetValue(snapshot.Hive, snapshot.KeyPath, snapshot.ValueName, original);
            return;
        }

        if (registry.KeyExists(snapshot.Hive, snapshot.KeyPath))
        {
            registry.DeleteValue(snapshot.Hive, snapshot.KeyPath, snapshot.ValueName);
        }

        if (!snapshot.KeyExisted)
        {
            registry.DeleteKeyIfEmpty(snapshot.Hive, snapshot.KeyPath);
        }
    }
}
