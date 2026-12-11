using System.Text.Json;
using System.Text.Json.Serialization;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Safety;

/// <summary>
/// Local JSON snapshot store (AI.md §2.1). Writes are atomic (temp file + move) so a crash
/// mid-write never leaves a half-written baseline.
/// </summary>
public sealed class JsonBackupStore : IBackupStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _directory;

    public JsonBackupStore(string directory) => _directory = directory;

    public string Directory => _directory;

    public string BaselinePath => Path.Combine(_directory, "baseline.json");

    public bool HasBackup
    {
        get
        {
            try
            {
                return (Load()?.Snapshots.Count ?? 0) > 0;
            }
            catch
            {
                // A corrupt file still means "there is something to look at".
                return File.Exists(BaselinePath);
            }
        }
    }

    public static string Serialize(BackupDocument document) => JsonSerializer.Serialize(document, JsonOptions);

    public static BackupDocument Deserialize(string json) =>
        JsonSerializer.Deserialize<BackupDocument>(json, JsonOptions)
        ?? throw new InvalidDataException("Backup rỗng.");

    public BackupDocument? Load()
    {
        if (!File.Exists(BaselinePath))
        {
            return null;
        }

        try
        {
            var doc = Deserialize(File.ReadAllText(BaselinePath));

            // Dictionaries deserialize with the default comparer; normalize.
            doc.Snapshots = new Dictionary<string, TweakSnapshot>(doc.Snapshots, StringComparer.Ordinal);
            return doc;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"File sao lưu bị hỏng: {BaselinePath}. Không ghi đè để tránh mất giá trị gốc.", ex);
        }
    }

    public BackupDocument LoadOrCreate() =>
        Load() ?? new BackupDocument
        {
            AppVersion = typeof(JsonBackupStore).Assembly.GetName().Version?.ToString() ?? "1.0.0",
            MachineName = Environment.MachineName,
            CreatedAtUtc = DateTime.UtcNow,
        };

    public void Save(BackupDocument document)
    {
        if (document.Snapshots.Count == 0)
        {
            if (File.Exists(BaselinePath))
            {
                File.Delete(BaselinePath);
            }

            return;
        }

        System.IO.Directory.CreateDirectory(_directory);
        document.UpdatedAtUtc = DateTime.UtcNow;
        var tmp = BaselinePath + ".tmp";
        File.WriteAllText(tmp, Serialize(document));
        File.Move(tmp, BaselinePath, overwrite: true);
    }

    public string? Archive()
    {
        if (!File.Exists(BaselinePath))
        {
            return null;
        }

        var dest = Path.Combine(_directory, $"restored-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        File.Move(BaselinePath, dest, overwrite: true);
        return dest;
    }
}
