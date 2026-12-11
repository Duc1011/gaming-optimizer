namespace GameOptimizer.Core.Models;

public enum RegHive
{
    LocalMachine,
    CurrentUser,
}

public enum RegKind
{
    String,
    ExpandString,
    DWord,
    QWord,
    MultiString,
    Binary,
}

/// <summary>
/// A registry value. Numeric kinds (DWord/QWord) carry a <see cref="long"/>, string kinds a <see cref="string"/>,
/// MultiString a <c>string[]</c> and Binary a <c>byte[]</c>.
/// </summary>
public sealed record RegValue(RegKind Kind, object Data)
{
    public static RegValue DWord(long value) => new(RegKind.DWord, value);

    public static RegValue Text(string value) => new(RegKind.String, value);

    public static RegValue Binary(byte[] value) => new(RegKind.Binary, value);

    public long? AsNumber => Kind is RegKind.DWord or RegKind.QWord ? Convert.ToInt64(Data) : null;

    public string? AsText => Kind is RegKind.String or RegKind.ExpandString ? Data as string : null;

    public byte[]? AsBytes => Kind == RegKind.Binary ? Data as byte[] : null;
}

/// <summary>Desired value for one registry location.</summary>
/// <param name="CreateKeyIfMissing">
/// When false the tweak only edits existing keys (e.g. MSI properties, NIC interface keys): it never invents device keys.
/// </param>
/// <param name="BestEffort">
/// Optional "bonus" value (e.g. HKLM\SOFTWARE\Policies keys that Windows 11 may ACL-lock). It is written when possible,
/// but never required for <c>IsOptimal</c> / <c>Verify()</c>, and an access-denied write is skipped instead of failing.
/// </param>
public sealed record RegistryTarget(
    RegHive Hive,
    string KeyPath,
    string ValueName,
    RegValue Desired,
    bool CreateKeyIfMissing = true,
    bool BestEffort = false)
{
    public string Display => $"{(Hive == RegHive.LocalMachine ? "HKLM" : "HKCU")}\\{KeyPath}\\{ValueName}";
}

/// <summary>
/// Exact original state of one registry value, including "key/value did not exist"
/// so that a revert deletes instead of writing junk (AI.md §2.1).
/// </summary>
public sealed class RegistryValueSnapshot
{
    public RegHive Hive { get; set; }

    public string KeyPath { get; set; } = string.Empty;

    public string ValueName { get; set; } = string.Empty;

    public bool KeyExisted { get; set; }

    public bool ValueExisted { get; set; }

    public RegKind? Kind { get; set; }

    public long? Number { get; set; }

    public string? Text { get; set; }

    public string[]? MultiText { get; set; }

    public static RegistryValueSnapshot From(RegHive hive, string keyPath, string valueName, bool keyExisted, RegValue? value)
    {
        var s = new RegistryValueSnapshot
        {
            Hive = hive,
            KeyPath = keyPath,
            ValueName = valueName,
            KeyExisted = keyExisted,
            ValueExisted = value is not null,
            Kind = value?.Kind,
        };

        if (value is null)
        {
            return s;
        }

        switch (value.Kind)
        {
            case RegKind.DWord:
            case RegKind.QWord:
                s.Number = Convert.ToInt64(value.Data);
                break;
            case RegKind.String:
            case RegKind.ExpandString:
                s.Text = value.Data as string ?? string.Empty;
                break;
            case RegKind.MultiString:
                s.MultiText = (value.Data as string[])?.ToArray() ?? Array.Empty<string>();
                break;
            case RegKind.Binary:
                s.Text = Convert.ToBase64String(value.Data as byte[] ?? Array.Empty<byte>());
                break;
        }

        return s;
    }

    public RegValue? ToRegValue()
    {
        if (!ValueExisted || Kind is null)
        {
            return null;
        }

        return Kind.Value switch
        {
            RegKind.DWord or RegKind.QWord => new RegValue(Kind.Value, Number ?? 0L),
            RegKind.String or RegKind.ExpandString => new RegValue(Kind.Value, Text ?? string.Empty),
            RegKind.MultiString => new RegValue(Kind.Value, MultiText ?? Array.Empty<string>()),
            RegKind.Binary => new RegValue(Kind.Value, Convert.FromBase64String(Text ?? string.Empty)),
            _ => null,
        };
    }
}
