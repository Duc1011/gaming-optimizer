using System.Text;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Safety;

public static class LogExtensions
{
    public static void Info(this ILogSink log, string message, string? tweakId = null) =>
        log.Write(new LogEntry(DateTime.Now, LogLevel.Info, message, tweakId));

    public static void Success(this ILogSink log, string message, string? tweakId = null) =>
        log.Write(new LogEntry(DateTime.Now, LogLevel.Success, message, tweakId));

    public static void Warn(this ILogSink log, string message, string? tweakId = null) =>
        log.Write(new LogEntry(DateTime.Now, LogLevel.Warning, message, tweakId));

    public static void Error(this ILogSink log, string message, string? tweakId = null) =>
        log.Write(new LogEntry(DateTime.Now, LogLevel.Error, message, tweakId));

    public static void Debug(this ILogSink log, string message, string? tweakId = null) =>
        log.Write(new LogEntry(DateTime.Now, LogLevel.Debug, message, tweakId));

    public static void Change(this ILogSink log, string tweakId, PlannedChange change, bool dryRun) =>
        log.Write(new LogEntry(
            DateTime.Now,
            LogLevel.Info,
            (dryRun ? "  [xem trước] " : "  ") + change.Target,
            tweakId,
            change.OldValue,
            change.NewValue));
}

public sealed class NullLogSink : ILogSink
{
    public static readonly NullLogSink Instance = new();

    public void Write(LogEntry entry)
    {
    }
}

/// <summary>Forwards entries to a callback (used by the UI).</summary>
public sealed class CallbackLogSink : ILogSink
{
    private readonly Action<LogEntry> _callback;

    public CallbackLogSink(Action<LogEntry> callback) => _callback = callback;

    public void Write(LogEntry entry) => _callback(entry);
}

public sealed class CompositeLogSink : ILogSink
{
    private readonly ILogSink[] _sinks;

    public CompositeLogSink(params ILogSink[] sinks) => _sinks = sinks;

    public void Write(LogEntry entry)
    {
        foreach (var sink in _sinks)
        {
            try
            {
                sink.Write(entry);
            }
            catch
            {
                // A broken sink must never break the optimizer (AI.md §6.3 fault isolation).
            }
        }
    }
}

public sealed class MemoryLogSink : ILogSink
{
    private readonly List<LogEntry> _entries = new();

    public IReadOnlyList<LogEntry> Entries
    {
        get
        {
            lock (_entries)
            {
                return _entries.ToList();
            }
        }
    }

    public void Write(LogEntry entry)
    {
        lock (_entries)
        {
            _entries.Add(entry);
        }
    }
}

/// <summary>Structured file log: logs/app-YYYYMMDD.log (AI.md §6.4).</summary>
public sealed class FileLogSink : ILogSink
{
    private readonly string _directory;
    private readonly object _gate = new();

    public FileLogSink(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(directory);
    }

    public string DirectoryPath => _directory;

    public string CurrentFile => Path.Combine(_directory, $"app-{DateTime.Now:yyyyMMdd}.log");

    public void Write(LogEntry entry)
    {
        var sb = new StringBuilder();
        sb.Append(entry.Time.ToString("yyyy-MM-dd HH:mm:ss.fff"));
        sb.Append(" [").Append(entry.Level.ToString().ToUpperInvariant().PadRight(7)).Append(']');
        if (!string.IsNullOrEmpty(entry.TweakId))
        {
            sb.Append(" [").Append(entry.TweakId).Append(']');
        }

        sb.Append(' ').Append(entry.Message.Trim());
        if (entry.OldValue is not null || entry.NewValue is not null)
        {
            sb.Append(" | old=").Append(entry.OldValue ?? "∅").Append(" new=").Append(entry.NewValue ?? "∅");
        }

        lock (_gate)
        {
            File.AppendAllText(CurrentFile, sb.AppendLine().ToString(), Encoding.UTF8);
        }
    }
}
