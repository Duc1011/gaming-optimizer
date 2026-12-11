using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using GameOptimizer.Core.Platform;

namespace GameOptimizer.Hardware;

/// <summary>
/// Minimal WMI/CIM reader without the System.Management NuGet package: late-bound COM
/// (WbemScripting.SWbemLocator) first, Windows PowerShell Get-CimInstance as a fallback.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Cim
{
    public static List<Dictionary<string, object?>> Query(string @namespace, string className, string? where, params string[] properties)
    {
        try
        {
            return QueryCom(@namespace, className, where, properties);
        }
        catch
        {
            return QueryPowerShell(@namespace, className, where, properties);
        }
    }

    private static List<Dictionary<string, object?>> QueryCom(string ns, string className, string? where, string[] props)
    {
        var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator", throwOnError: true)!;
        dynamic locator = Activator.CreateInstance(type)!;
        var rows = new List<Dictionary<string, object?>>();
        try
        {
            dynamic service = locator.ConnectServer(".", ns);
            var wql = $"SELECT {string.Join(", ", props)} FROM {className}" + (where is null ? string.Empty : $" WHERE {where}");
            dynamic set = service.ExecQuery(wql);
            int count = set.Count;
            for (var i = 0; i < count; i++)
            {
                dynamic item = set.ItemIndex(i);
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in props)
                {
                    try
                    {
                        row[p] = (object?)item.Properties_.Item(p).Value;
                    }
                    catch
                    {
                        row[p] = null;
                    }
                }

                rows.Add(row);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(locator);
        }

        return rows;
    }

    private static List<Dictionary<string, object?>> QueryPowerShell(string ns, string className, string? where, string[] props)
    {
        var filter = where is null ? string.Empty : $" -Filter \"{where.Replace("\"", string.Empty)}\"";
        var command =
            $"Get-CimInstance -Namespace '{ns}' -ClassName {className}{filter} | Select-Object {string.Join(",", props)} | ConvertTo-Json -Compress -Depth 3";
        var json = new ProcessRunner().PowerShell(command, TimeSpan.FromSeconds(30));
        var rows = new List<Dictionary<string, object?>>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return rows;
        }

        using var doc = JsonDocument.Parse(json);
        var items = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().ToList()
            : new List<JsonElement> { doc.RootElement };

        foreach (var item in items)
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in props)
            {
                row[p] = item.TryGetProperty(p, out var v) ? Convert(v) : null;
            }

            rows.Add(row);
        }

        return rows;
    }

    private static object? Convert(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.TryGetInt64(out var l) ? l : e.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array => e.EnumerateArray().Select(Convert).ToArray(),
        _ => null,
    };

    public static string Str(this Dictionary<string, object?> row, string key) => row.TryGetValue(key, out var v) ? v?.ToString()?.Trim() ?? string.Empty : string.Empty;

    public static int Int(this Dictionary<string, object?> row, string key)
    {
        if (!row.TryGetValue(key, out var v) || v is null)
        {
            return 0;
        }

        try
        {
            return v is string s ? (s.Length == 1 ? s[0] : int.Parse(s, System.Globalization.CultureInfo.InvariantCulture)) : System.Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch
        {
            return 0;
        }
    }

    public static ulong Ulong(this Dictionary<string, object?> row, string key)
    {
        if (!row.TryGetValue(key, out var v) || v is null)
        {
            return 0;
        }

        try
        {
            return System.Convert.ToUInt64(v, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch
        {
            return 0;
        }
    }

    public static int[] Ints(this Dictionary<string, object?> row, string key)
    {
        if (!row.TryGetValue(key, out var v) || v is not Array array)
        {
            return Array.Empty<int>();
        }

        var list = new List<int>();
        foreach (var item in array)
        {
            try
            {
                list.Add(System.Convert.ToInt32(item, System.Globalization.CultureInfo.InvariantCulture));
            }
            catch
            {
                // ignore malformed entries
            }
        }

        return list.ToArray();
    }
}
