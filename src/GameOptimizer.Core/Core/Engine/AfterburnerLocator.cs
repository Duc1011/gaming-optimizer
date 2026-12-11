namespace GameOptimizer.Core.Engine;

/// <summary>Pure path logic for finding MSIAfterburner.exe (unit-tested; the Windows controller supplies candidates).</summary>
public static class AfterburnerLocator
{
    public const string ExeName = "MSIAfterburner.exe";
    public const string AfterburnerProcess = "MSIAfterburner";

    /// <summary>RTSS main process + hook loaders (names are specific to RivaTuner Statistics Server).</summary>
    public static readonly IReadOnlyList<string> OverlayProcesses = new[] { "RTSS", "RTSSHooksLoader64", "RTSSHooksLoader" };

    /// <summary>RTSS video-capture helper: generic name, so only closed when it lives in the RivaTuner folder.</summary>
    public static readonly IReadOnlyList<string> OverlayHelperProcesses = new[] { "EncoderServer64", "EncoderServer" };

    /// <summary>
    /// Turns a registry / shortcut / user value into an exe path: accepts a folder, the exe itself, a quoted path or an
    /// icon reference like <c>"C:\…\MSIAfterburner.exe",0</c>. Returns null for anything that is not MSIAfterburner.exe.
    /// </summary>
    public static string? Normalize(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return null;
        }

        var text = candidate.Trim();
        var exeAt = text.IndexOf(ExeName, StringComparison.OrdinalIgnoreCase);
        if (exeAt >= 0)
        {
            text = text[..(exeAt + ExeName.Length)];
        }

        text = text.Trim().Trim('"').Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return FileName(text).Equals(ExeName, StringComparison.OrdinalIgnoreCase) ? text : null;
        }

        return text.TrimEnd('\\', '/') + "\\" + ExeName;
    }

    /// <summary>First candidate (in priority order) that normalizes to an existing MSIAfterburner.exe.</summary>
    public static string? Locate(IEnumerable<string?> candidates, Func<string, bool> fileExists)
    {
        foreach (var candidate in candidates)
        {
            var path = Normalize(candidate);
            if (path is not null && fileExists(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>True when a helper process path belongs to RivaTuner Statistics Server.</summary>
    public static bool IsRtssPath(string? path) =>
        path is not null && path.Contains("RivaTuner", StringComparison.OrdinalIgnoreCase);

    private static string FileName(string path) => path[(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
}
