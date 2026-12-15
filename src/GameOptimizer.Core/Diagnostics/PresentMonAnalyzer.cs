using System.Globalization;

namespace GameOptimizer.Diagnostics;

public sealed record PresentMonSummary(
    string SourceName,
    string Application,
    int FrameCount,
    double DurationSeconds,
    double AvgFps,
    double OnePercentLowFps,
    double PointOnePercentLowFps,
    double MedianFrameTimeMs,
    double? AvgGpuBusyMs,
    string BottleneckLabel);

public sealed record PresentMonComparison(
    PresentMonSummary Before,
    PresentMonSummary After,
    double AvgFpsDelta,
    double AvgFpsDeltaPercent,
    double OnePercentLowDelta,
    double OnePercentLowDeltaPercent,
    double PointOnePercentLowDelta,
    double PointOnePercentLowDeltaPercent,
    string SummaryText);

/// <summary>
/// Zero-dependency parser and A/B comparator for PresentMon v1/v2 CSV captures
/// (<c>msBetweenPresents</c> / <c>FrameTime</c> and <c>msGPUActive</c> / <c>GPUBusy</c>).
/// </summary>
public static class PresentMonAnalyzer
{
    private const int MinimumValidFrames = 10;

    public static (PresentMonSummary? Summary, string? Error) ParseFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return (null, "Không tìm thấy tệp CSV PresentMon.");
        }

        try
        {
            using var reader = new StreamReader(path);
            return ParseCsv(reader, Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, $"Không đọc được tệp CSV: {ex.Message}");
        }
    }

    public static (PresentMonSummary? Summary, string? Error) ParseCsv(TextReader reader, string sourceName)
    {
        string? headerLine;
        do
        {
            headerLine = reader.ReadLine();
        }
        while (headerLine is not null && string.IsNullOrWhiteSpace(headerLine));

        if (headerLine is null)
        {
            return (null, "Tệp CSV rỗng.");
        }

        var headers = SplitCsvLine(headerLine);
        var appIdx = FindColumn(headers, "Application", "ProcessName");
        var frameTimeIdx = FindColumn(headers, "msBetweenPresents", "FrameTime", "MsBetweenPresents");
        var gpuBusyIdx = FindColumn(headers, "msGPUActive", "GPUBusy", "msGPUBusy");

        if (frameTimeIdx < 0)
        {
            return (null, "Không thấy cột Frame Time (msBetweenPresents / FrameTime) trong tệp PresentMon CSV.");
        }

        var frameTimes = new List<double>(1024);
        var gpuBusyTimes = new List<double>(1024);
        string? detectedApp = null;

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var cols = SplitCsvLine(line);
            if (frameTimeIdx >= cols.Count)
            {
                continue;
            }

            if (!double.TryParse(cols[frameTimeIdx].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ft)
                || !double.IsFinite(ft) || ft <= 0 || ft >= 10_000)
            {
                continue;
            }

            frameTimes.Add(ft);

            if (detectedApp is null && appIdx >= 0 && appIdx < cols.Count)
            {
                var candidate = cols[appIdx].Trim();
                if (!string.IsNullOrWhiteSpace(candidate) && !string.Equals(candidate, "NA", StringComparison.OrdinalIgnoreCase))
                {
                    detectedApp = candidate;
                }
            }

            if (gpuBusyIdx >= 0 && gpuBusyIdx < cols.Count
                && double.TryParse(cols[gpuBusyIdx].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var gb)
                && double.IsFinite(gb) && gb > 0 && gb < 10_000)
            {
                gpuBusyTimes.Add(gb);
            }
        }

        if (frameTimes.Count < MinimumValidFrames)
        {
            return (null, $"Cần tối thiểu {MinimumValidFrames} frame hợp lệ (chỉ đọc được {frameTimes.Count} frame).");
        }

        var totalMs = frameTimes.Sum();
        var avgMs = totalMs / frameTimes.Count;
        var avgFps = 1000.0 / avgMs;

        frameTimes.Sort();
        var medianMs = Percentile(frameTimes, 0.50);
        var p99Ms = Percentile(frameTimes, 0.99);
        var p999Ms = Percentile(frameTimes, 0.999);
        var onePercentLowFps = 1000.0 / p99Ms;
        var pointOnePercentLowFps = 1000.0 / p999Ms;

        double? avgGpuBusy = gpuBusyTimes.Count >= MinimumValidFrames ? gpuBusyTimes.Average() : null;
        var bottleneck = ClassifyBottleneck(medianMs, avgGpuBusy);

        var summary = new PresentMonSummary(
            sourceName,
            detectedApp ?? sourceName,
            frameTimes.Count,
            totalMs / 1000.0,
            avgFps,
            onePercentLowFps,
            pointOnePercentLowFps,
            medianMs,
            avgGpuBusy,
            bottleneck);

        return (summary, null);
    }

    public static PresentMonComparison Compare(PresentMonSummary before, PresentMonSummary after)
    {
        static double DeltaPct(double a, double b) => a > 0 ? ((b - a) / a) * 100.0 : 0.0;

        var avgDelta = after.AvgFps - before.AvgFps;
        var avgPct = DeltaPct(before.AvgFps, after.AvgFps);
        var low1Delta = after.OnePercentLowFps - before.OnePercentLowFps;
        var low1Pct = DeltaPct(before.OnePercentLowFps, after.OnePercentLowFps);
        var low01Delta = after.PointOnePercentLowFps - before.PointOnePercentLowFps;
        var low01Pct = DeltaPct(before.PointOnePercentLowFps, after.PointOnePercentLowFps);

        static string FmtSigned(double delta, double pct) =>
            $"{(delta >= 0 ? "+" : "")}{delta:0.0} ({(pct >= 0 ? "+" : "")}{pct:0.0}%)";

        var summary = $"So sánh A → B: Avg FPS {FmtSigned(avgDelta, avgPct)} · 1% Low {FmtSigned(low1Delta, low1Pct)} · 0.1% Low {FmtSigned(low01Delta, low01Pct)}";

        return new PresentMonComparison(
            before,
            after,
            avgDelta,
            avgPct,
            low1Delta,
            low1Pct,
            low01Delta,
            low01Pct,
            summary);
    }

    public static string FormatSummary(string prefix, PresentMonSummary s)
    {
        var gpuPart = s.AvgGpuBusyMs is { } gb
            ? $" · GPU Busy {gb:0.0} ms / Frame {s.MedianFrameTimeMs:0.0} ms → {s.BottleneckLabel}"
            : $" · Frame {s.MedianFrameTimeMs:0.0} ms ({s.BottleneckLabel})";
        return $"{prefix} [{s.Application} · {s.FrameCount} frames / {s.DurationSeconds:0.1}s]: Avg {s.AvgFps:0.1} FPS · 1% Low {s.OnePercentLowFps:0.1} · 0.1% Low {s.PointOnePercentLowFps:0.1}{gpuPart}";
    }

    private static string ClassifyBottleneck(double medianFrameMs, double? avgGpuBusyMs)
    {
        if (avgGpuBusyMs is not { } gpuBusy || medianFrameMs <= 0)
        {
            return "Chưa có cột GPU Busy";
        }

        var ratio = gpuBusy / medianFrameMs;
        if (ratio >= 0.90)
        {
            return "Nghẽn GPU (GPU-bound)";
        }

        if (ratio <= 0.75)
        {
            return "Nghẽn CPU / Engine (CPU-bound)";
        }

        return "Cân bằng CPU/GPU";
    }

    private static double Percentile(IReadOnlyList<double> sorted, double quantile)
    {
        if (sorted.Count == 0)
        {
            return 0;
        }

        var index = Math.Clamp((int)Math.Ceiling(quantile * sorted.Count) - 1, 0, sorted.Count - 1);
        return sorted[index];
    }

    private static int FindColumn(IReadOnlyList<string> headers, params string[] candidates)
    {
        for (var i = 0; i < headers.Count; i++)
        {
            var h = headers[i].Trim();
            foreach (var c in candidates)
            {
                if (string.Equals(h, c, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static List<string> SplitCsvLine(string line)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (ch == ',' && !inQuotes)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        result.Add(current.ToString());
        return result;
    }
}
