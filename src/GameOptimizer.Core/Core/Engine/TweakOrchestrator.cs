using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Localization;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;
using GameOptimizer.Tweaks.Gpu;

namespace GameOptimizer.Core.Engine;

public sealed class ApplyOptions
{
    public bool DryRun { get; init; }

    public bool CreateRestorePoint { get; init; }

    public TweakOptions TweakOptions { get; init; } = new();
}

/// <summary>
/// Runs tweaks with the safety protocol of AI.md §2:
///   1. Dry-Run gets read-only services (any write throws).
///   2. Before a tweak touches anything its snapshot is captured AND persisted to disk.
///   3. One failing tweak is logged and skipped; the others continue.
///   4. Restore replays the baseline in reverse order.
/// </summary>
public sealed class TweakOrchestrator
{
    private readonly IReadOnlyList<ITweak> _catalog;
    private readonly SystemServices _services;
    private readonly IBackupStore _backup;
    private readonly IRestorePointService? _restorePoint;
    private readonly ILogSink _log;
    private readonly object _operationLock = new();

    public TweakOrchestrator(
        IReadOnlyList<ITweak> catalog,
        SystemServices services,
        IBackupStore backup,
        ILogSink log,
        IRestorePointService? restorePoint = null)
    {
        _catalog = catalog;
        _services = services;
        _backup = backup;
        _log = log;
        _restorePoint = restorePoint;
    }

    public IReadOnlyList<ITweak> Catalog => _catalog;

    public IBackupStore Backup => _backup;

    /// <summary>Pure selection logic: which tweaks run for this hardware + preset.</summary>
    public static IReadOnlyList<TweakPlanItem> BuildPlan(
        IEnumerable<ITweak> catalog,
        HardwareProfile profile,
        UserPreset preset,
        IReadOnlyCollection<string>? customSelection = null)
    {
        var plan = new List<TweakPlanItem>();
        foreach (var tweak in catalog)
        {
            (bool supported, string reason) support;
            try
            {
                support = tweak.IsSupported(profile);
            }
            catch (Exception ex)
            {
                support = (false, $"Lỗi kiểm tra: {ex.Message}");
            }

            var inPreset = PresetRules.InPreset(tweak, tweak.GetMinPreset(profile), preset, customSelection);
            plan.Add(new TweakPlanItem(tweak, support.supported, support.reason, inPreset, support.supported && inPreset));
        }

        return plan;
    }

    public IReadOnlyList<TweakPlanItem> BuildPlan(HardwareProfile profile, UserPreset preset, IReadOnlyCollection<string>? customSelection = null) =>
        BuildPlan(_catalog, profile, preset, customSelection);

    public Task<RunReport> ApplyAsync(
        HardwareProfile profile,
        UserPreset preset,
        IReadOnlyList<TweakPlanItem> plan,
        ApplyOptions options,
        IProgress<RunProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Apply(profile, preset, plan, options, progress, cancellationToken), CancellationToken.None);

    /// <summary>Runs one tweak by id (quick tools: DNS switch, flush, standby purge).</summary>
    public Task<RunReport> ApplySingleAsync(
        string tweakId,
        HardwareProfile profile,
        UserPreset preset,
        TweakOptions tweakOptions,
        bool dryRun = false)
    {
        var plan = BuildPlan(profile, UserPreset.Custom, new[] { tweakId }).Where(p => p.Tweak.Id == tweakId).ToList();
        if (plan.Count == 0 || !plan[0].Supported)
        {
            var report = new RunReport { DryRun = dryRun };
            var reason = plan.Count == 0 ? "Không tìm thấy hạng mục." : plan[0].Reason;
            _log.Warn($"Bỏ qua: {reason}", tweakId);
            report.Results.Add(new TweakResult(tweakId, TweakOutcome.Skipped, reason));
            return Task.FromResult(report);
        }

        var options = new ApplyOptions { DryRun = dryRun, TweakOptions = tweakOptions };
        return Task.Run(() =>
        {
            lock (_operationLock)
            {
                return ApplyCore(profile, preset, plan, options, switchPreset: false, progress: null, CancellationToken.None);
            }
        });
    }

    public RunReport Apply(
        HardwareProfile profile,
        UserPreset preset,
        IReadOnlyList<TweakPlanItem> plan,
        ApplyOptions options,
        IProgress<RunProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        lock (_operationLock)
        {
            return ApplyCore(profile, preset, plan, options, switchPreset: true, progress, cancellationToken);
        }
    }

    private RunReport ApplyCore(
        HardwareProfile profile,
        UserPreset preset,
        IReadOnlyList<TweakPlanItem> plan,
        ApplyOptions options,
        bool switchPreset,
        IProgress<RunProgress>? progress,
        CancellationToken cancellationToken)
    {
        var dryRun = options.DryRun;
        var report = new RunReport { DryRun = dryRun };
        var services = dryRun ? _services.AsReadOnly() : _services;
        var context = new TweakContext(profile, services, preset, options.TweakOptions, _log);
        var selected = plan.Where(p => p.Selected).ToList();
        var title = switchPreset ? TweakTexts.PresetName(preset) : "Công cụ nhanh";

        _log.Info(dryRun
            ? $"▶ XEM TRƯỚC (Dry-Run) — {title}, {selected.Count} hạng mục. Không ghi gì vào máy."
            : $"▶ BẮT ĐẦU TỐI ƯU — {title}, {selected.Count} hạng mục.");

        if (MarkCancelled(cancellationToken, report))
        {
            return report;
        }

        if (selected.Any(p => p.Tweak.Id == HagsTweak.TweakId) && selected.Any(p => p.Tweak.Id == HagsOffTweak.TweakId))
        {
            const string message = "Chỉ chọn một trong hai mục bật hoặc tắt HAGS.";
            selected.RemoveAll(p => p.Tweak.Id is HagsTweak.TweakId or HagsOffTweak.TweakId);
            report.Results.Add(new TweakResult(HagsTweak.TweakId, TweakOutcome.Failed, message));
            report.Results.Add(new TweakResult(HagsOffTweak.TweakId, TweakOutcome.Failed, message));
            _log.Warn(message);
        }

        BackupDocument? baseline = null;
        if (!dryRun)
        {
            try
            {
                baseline = _backup.LoadOrCreate();
            }
            catch (Exception ex)
            {
                // Without a trustworthy baseline we refuse to modify anything.
                _log.Error($"Không đọc được bản sao lưu — dừng để bảo toàn giá trị gốc. {ex.Message}");
                report.Results.Add(new TweakResult("backup", TweakOutcome.Failed, ex.Message));
                return report;
            }

            if (options.CreateRestorePoint && _restorePoint is not null)
            {
                progress?.Report(new RunProgress(0, selected.Count, "Đang tạo điểm khôi phục Windows…"));
                _log.Info("Đang tạo System Restore Point (có thể mất 10–60 giây)…");
                var (ok, message) = _restorePoint.Create("GameOptimizer - truoc khi toi uu");
                if (ok)
                {
                    _log.Success(message);
                }
                else
                {
                    _log.Warn(message + " Vẫn tiếp tục vì đã có Snapshot JSON.");
                }
            }
        }

        if (switchPreset)
        {
            UndoConflicts(preset, context, baseline, dryRun, report, cancellationToken);
        }

        for (var i = 0; i < selected.Count; i++)
        {
            if (report.Cancelled || MarkCancelled(cancellationToken, report))
            {
                break;
            }

            var tweak = selected[i].Tweak;
            progress?.Report(new RunProgress(i + 1, selected.Count, tweak.Name));
            report.Results.Add(ExecuteOne(tweak, context, baseline, dryRun));
        }

        LogSummary(report);
        return report;
    }

    /// <summary>
    /// Switching preset must really change the machine (see <see cref="PresetRules"/>): Cân bằng / Siêu mát revert the
    /// Esports-only items the app applied earlier, Cân bằng / Esports revert the CPU-boost-off tweak. Reverts use the
    /// stored snapshot (exact original values) and drop it from the backup, exactly like Restore does for those items.
    /// A reverted reboot-bound item is not a reason to reboot: it stops applying at the next normal restart.
    /// Dry-run only reports them.
    /// </summary>
    private bool MarkCancelled(CancellationToken cancellationToken, RunReport report)
    {
        if (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        report.Cancelled = true;
        _log.Warn("Đã hủy theo yêu cầu.");
        return true;
    }

    private void UndoConflicts(UserPreset preset, TweakContext context, BackupDocument? baseline, bool dryRun, RunReport report,
        CancellationToken cancellationToken)
    {
        if (!PresetRules.Ladder.Contains(preset))
        {
            return;
        }

        var known = baseline;
        if (known is null)
        {
            try
            {
                known = _backup.Load();
            }
            catch
            {
                known = null;
            }
        }

        if (known is null)
        {
            return;
        }

        var conflicts = PresetRules.ConflictsToUndo(_catalog, context.Profile, preset);
        var order = known.AppliedOrder.Where(known.Snapshots.ContainsKey).ToList();
        order.AddRange(known.Snapshots.Keys.Where(k => !order.Contains(k)));
        order.Reverse();
        foreach (var id in order.Where(conflicts.Contains))
        {
            if (MarkCancelled(cancellationToken, report))
            {
                return;
            }

            var tweak = _catalog.FirstOrDefault(t => t.Id == id);
            if (tweak is null)
            {
                continue;
            }

            var reason = PresetRules.CoolTweaks.Contains(id)
                ? "giảm FPS, chỉ dùng ở chế độ Siêu mát"
                : preset == UserPreset.Cool
                    ? "làm máy nóng hơn, không dùng ở chế độ Siêu mát"
                    : "chỉ dùng ở chế độ Esports";
            if (tweak.RequiresReboot)
            {
                reason += "; giá trị gốc có hiệu lực ở lần khởi động lại máy tới, không cần khởi động lại ngay";
            }

            if (dryRun)
            {
                report.Results.Add(new TweakResult(id, TweakOutcome.WouldApply, $"Sẽ hoàn tác về giá trị gốc ({reason}).",
                    new[] { new PlannedChange(tweak.Name, "đang áp dụng", "giá trị gốc") }, tweak.RequiresReboot));
                _log.Info($"[Xem trước] Sẽ hoàn tác {tweak.Name} — {reason}.", id);
                continue;
            }

            try
            {
                var snapshot = known.Snapshots[id].Copy();
                var result = tweak.Revert(context, snapshot);
                if (result.Outcome == TweakOutcome.Reverted)
                {
                    SaveSnapshot(known, id, null);
                    _log.Success($"Đã hoàn tác {tweak.Name} về giá trị gốc ({reason}).", id);
                    report.Results.Add(new TweakResult(id, TweakOutcome.Reverted, result.Message, result.Changes, tweak.RequiresReboot));
                }
                else
                {
                    if (snapshot.RestoreProgressChanged)
                    {
                        SaveSnapshot(known, id, snapshot);
                    }

                    _log.Error($"{tweak.Name}: không hoàn tác được — {result.Message}", id);
                    report.Results.Add(result);
                }
            }
            catch (Exception ex)
            {
                _log.Error($"{tweak.Name}: không hoàn tác được — {ex.Message}", id);
                report.Results.Add(new TweakResult(id, TweakOutcome.Failed, ex.Message));
            }
        }
    }

    private static TweakSnapshot MergeSnapshot(TweakSnapshot existing, TweakSnapshot fresh)
    {
        var registry = fresh.Registry.Where(entry => !existing.Registry.Any(e => e.Hive == entry.Hive
            && string.Equals(e.KeyPath, entry.KeyPath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(e.ValueName, entry.ValueName, StringComparison.OrdinalIgnoreCase))).ToList();
        var power = fresh.PowerAcValues?.Where(entry => existing.PowerAcValues?.Any(e => e.Scheme == entry.Scheme
            && e.Subgroup == entry.Subgroup && e.Setting == entry.Setting) != true).ToList();
        var dns = fresh.Ipv4DnsByAdapter?.Where(entry => existing.Ipv4DnsByAdapter?.Keys
            .Contains(entry.Key, StringComparer.OrdinalIgnoreCase) != true).ToList();
        var ownedPowerSchemes = fresh.OwnedPowerSchemeIds?.Where(id => existing.OwnedPowerSchemeIds?.Contains(id) != true).ToList();
        var extraData = fresh.Data.Where(kv => !existing.Data.ContainsKey(kv.Key)).ToList();
        if (registry.Count == 0 && power is not { Count: > 0 } && dns is not { Count: > 0 }
            && ownedPowerSchemes is not { Count: > 0 } && extraData.Count == 0)
        {
            return existing;
        }

        Dictionary<string, string> mergedData;
        if (extraData.Count > 0)
        {
            mergedData = new Dictionary<string, string>(existing.Data, StringComparer.Ordinal);
            foreach (var kv in extraData)
            {
                mergedData[kv.Key] = kv.Value;
            }
        }
        else
        {
            mergedData = existing.Data;
        }

        return new TweakSnapshot
        {
            TweakId = existing.TweakId,
            CapturedAtUtc = existing.CapturedAtUtc,
            Data = mergedData,
            Registry = existing.Registry.Concat(registry).ToList(),
            PowerAcValues = power is { Count: > 0 } ? (existing.PowerAcValues ?? []).Concat(power).ToList() : existing.PowerAcValues,
            Ipv4DnsByAdapter = dns is { Count: > 0 }
                ? (existing.Ipv4DnsByAdapter ?? []).Concat(dns).ToDictionary(StringComparer.OrdinalIgnoreCase)
                : existing.Ipv4DnsByAdapter,
            OwnedPowerSchemeIds = ownedPowerSchemes is { Count: > 0 }
                ? (existing.OwnedPowerSchemeIds ?? []).Concat(ownedPowerSchemes).ToList()
                : existing.OwnedPowerSchemeIds,
            NvidiaGameSetting = existing.NvidiaGameSetting,
        };
    }

    /// <summary>Keeps the in-memory baseline in step with the atomic store when a save fails.</summary>
    private void SaveSnapshot(BackupDocument baseline, string id, TweakSnapshot? snapshot)
    {
        var previous = baseline.Snapshots.GetValueOrDefault(id);
        var previousOrder = baseline.AppliedOrder.ToList();
        if (snapshot is null)
        {
            baseline.Snapshots.Remove(id);
            baseline.AppliedOrder.Remove(id);
        }
        else
        {
            baseline.Snapshots[id] = snapshot;
            if (previous is null)
            {
                baseline.AppliedOrder.Remove(id);
                baseline.AppliedOrder.Add(id);
            }
        }

        try
        {
            _backup.Save(baseline);
        }
        catch
        {
            if (previous is null)
            {
                baseline.Snapshots.Remove(id);
            }
            else
            {
                baseline.Snapshots[id] = previous;
            }

            baseline.AppliedOrder = previousOrder;
            throw;
        }
    }

    private TweakResult ExecuteOne(ITweak tweak, TweakContext context, BackupDocument? baseline, bool dryRun)
    {
        try
        {
            TweakSnapshot? previous = null;
            var snapshotChanged = false;
            if (!dryRun && baseline is not null && !tweak.IsStateless)
            {
                var fresh = tweak.CaptureSnapshot(context)
                    ?? throw new InvalidOperationException("Không lấy được giá trị gốc để sao lưu.");
                previous = baseline.Snapshots.GetValueOrDefault(tweak.Id);
                var updated = previous is null ? fresh : MergeSnapshot(previous, fresh);
                if (!ReferenceEquals(updated, previous))
                {
                    SaveSnapshot(baseline, tweak.Id, updated);
                    snapshotChanged = true;
                }

                context = new TweakContext(context.Profile, context.Services, context.Preset, context.Options, context.Log)
                {
                    CapturedSnapshot = fresh,
                    BaselineSnapshot = updated,
                };
            }

            var result = tweak.Apply(context, dryRun);

            // A no-op has nothing new to revert, even when an older snapshot already existed.
            if (snapshotChanged && baseline is not null && result.Outcome is TweakOutcome.AlreadyOptimal or TweakOutcome.Skipped)
            {
                SaveSnapshot(baseline, tweak.Id, previous);
            }

            if (!dryRun && result.Outcome == TweakOutcome.Applied && !tweak.IsStateless)
            {
                result.Verified = SafeVerify(tweak, context);
            }

            LogResult(tweak, result, dryRun);
            return result;
        }
        catch (DryRunViolationException ex)
        {
            _log.Error($"{tweak.Name}: {ex.Message}", tweak.Id);
            return new TweakResult(tweak.Id, TweakOutcome.Failed, ex.Message);
        }
        catch (Exception ex)
        {
            _log.Error($"{tweak.Name}: lỗi — {ex.Message}. Bỏ qua và tiếp tục.", tweak.Id);
            return new TweakResult(tweak.Id, TweakOutcome.Failed, ex.Message);
        }
    }

    private bool SafeVerify(ITweak tweak, TweakContext context)
    {
        try
        {
            return tweak.Verify(context);
        }
        catch (Exception ex)
        {
            _log.Warn($"Không kiểm chứng được: {ex.Message}", tweak.Id);
            return false;
        }
    }

    /// <param name="options">
    /// The live options of the caller (the App's <c>_options</c>). Restore needs them: tweaks read the "#viagpo" marker
    /// to undo values applied through the local Group Policy, and clear OS-locked / policy markers on success, so the
    /// caller's state.json does not keep stale markers. Null only for callers without persisted state.
    /// </param>
    public Task<RunReport> RestoreAsync(HardwareProfile profile, IProgress<RunProgress>? progress = null, TweakOptions? options = null) =>
        Task.Run(() => Restore(profile, progress, options));

    public RunReport Restore(HardwareProfile profile, IProgress<RunProgress>? progress = null, TweakOptions? options = null)
    {
        lock (_operationLock)
        {
            return RestoreCore(profile, progress, options);
        }
    }

    private RunReport RestoreCore(HardwareProfile profile, IProgress<RunProgress>? progress, TweakOptions? options)
    {
        var report = new RunReport { IsRestore = true };
        BackupDocument? baseline;
        try
        {
            baseline = _backup.Load();
        }
        catch (Exception ex)
        {
            _log.Error(ex.Message);
            report.Results.Add(new TweakResult("backup", TweakOutcome.Failed, ex.Message));
            return report;
        }

        if (baseline is null || baseline.Snapshots.Count == 0)
        {
            _log.Info("Không có bản sao lưu nào — hệ thống đang ở nguyên trạng.");
            return report;
        }

        _log.Info($"▶ KHÔI PHỤC MẶC ĐỊNH — {baseline.Snapshots.Count} hạng mục từ bản sao lưu {baseline.CreatedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm}.");
        var context = new TweakContext(profile, _services, UserPreset.Custom, options ?? new TweakOptions(), _log);

        var order = baseline.AppliedOrder.Where(baseline.Snapshots.ContainsKey).ToList();
        order.AddRange(baseline.Snapshots.Keys.Where(k => !order.Contains(k)));
        order.Reverse();

        for (var i = 0; i < order.Count; i++)
        {
            var id = order[i];
            var tweak = _catalog.FirstOrDefault(t => t.Id == id) ?? LegacyNvidiaProfileRestore.Find(id);
            progress?.Report(new RunProgress(i + 1, order.Count, tweak?.Name ?? id));
            if (tweak is null)
            {
                _log.Warn($"Không còn hạng mục '{id}' trong phiên bản này — giữ lại trong bản sao lưu.");
                continue;
            }

            try
            {
                var result = tweak.Revert(context, baseline.Snapshots[id]);
                report.Results.Add(result);
                if (result.Outcome == TweakOutcome.Reverted)
                {
                    baseline.Snapshots.Remove(id);
                    baseline.AppliedOrder.Remove(id);
                    _log.Success($"{tweak.Name}: {result.Message}", id);
                }
                else
                {
                    _log.Error($"{tweak.Name}: {result.Message}", id);
                }
            }
            catch (Exception ex)
            {
                report.Results.Add(new TweakResult(id, TweakOutcome.Failed, ex.Message));
                _log.Error($"{tweak.Name}: không khôi phục được — {ex.Message}", id);
            }
        }

        try
        {
            if (baseline.Snapshots.Count == 0)
            {
                var archived = _backup.Archive();
                _log.Success($"✔ Đã khôi phục toàn bộ về nguyên trạng. Bản sao lưu được lưu trữ tại {archived}.");
            }
            else
            {
                _backup.Save(baseline);
                _log.Warn($"Còn {baseline.Snapshots.Count} hạng mục chưa khôi phục được — giữ trong bản sao lưu để thử lại.");
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Không cập nhật được bản sao lưu sau khi khôi phục: {ex.Message}");
            report.Results.Add(new TweakResult("backup", TweakOutcome.Failed, ex.Message));
        }

        return report;
    }

    private void LogResult(ITweak tweak, TweakResult result, bool dryRun)
    {
        var level = result.Outcome switch
        {
            TweakOutcome.Applied or TweakOutcome.Executed => LogLevel.Success,
            TweakOutcome.Failed => LogLevel.Error,
            TweakOutcome.Skipped => LogLevel.Warning,
            _ => LogLevel.Info,
        };

        var verify = result.Verified switch
        {
            true => " ✓ đã kiểm chứng",
            false => " ⚠ chưa xác nhận được (có thể cần khởi động lại)",
            _ => string.Empty,
        };

        _log.Write(new LogEntry(DateTime.Now, level, $"{tweak.Name}: {result.Message}{verify}", tweak.Id));
        foreach (var change in result.Changes)
        {
            _log.Change(tweak.Id, change, dryRun);
        }
    }

    private void LogSummary(RunReport report)
    {
        if (report.DryRun)
        {
            _log.Info($"■ Xem trước xong: {report.Count(TweakOutcome.WouldApply)} hạng mục sẽ thay đổi ({report.ChangeCount} giá trị), "
                + $"{report.Count(TweakOutcome.AlreadyOptimal)} đã tối ưu, {report.Count(TweakOutcome.Skipped)} bỏ qua.");
            return;
        }

        var msg = $"■ Hoàn tất: {report.Count(TweakOutcome.Applied)} áp dụng, {report.Count(TweakOutcome.Executed)} tác vụ dọn dẹp, "
            + $"{report.Count(TweakOutcome.AlreadyOptimal)} đã tối ưu sẵn, {report.Count(TweakOutcome.Skipped)} bỏ qua, {report.Count(TweakOutcome.Failed)} lỗi.";
        if (report.Count(TweakOutcome.Failed) > 0)
        {
            _log.Warn(msg);
        }
        else
        {
            _log.Success(msg);
        }

        if (report.RebootRequired)
        {
            _log.Warn("Một số thay đổi cần khởi động lại máy để có hiệu lực.");
        }
    }
}
