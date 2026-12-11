using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Localization;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;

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

        return ApplyAsync(profile, preset, plan, new ApplyOptions { DryRun = dryRun, TweakOptions = tweakOptions });
    }

    public RunReport Apply(
        HardwareProfile profile,
        UserPreset preset,
        IReadOnlyList<TweakPlanItem> plan,
        ApplyOptions options,
        IProgress<RunProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var dryRun = options.DryRun;
        var report = new RunReport { DryRun = dryRun };
        var services = dryRun ? _services.AsReadOnly() : _services;
        var context = new TweakContext(profile, services, preset, options.TweakOptions, _log);
        var selected = plan.Where(p => p.Selected).ToList();

        _log.Info(dryRun
            ? $"▶ XEM TRƯỚC (Dry-Run) — {TweakTexts.PresetName(preset)}, {selected.Count} hạng mục. Không ghi gì vào máy."
            : $"▶ BẮT ĐẦU TỐI ƯU — {TweakTexts.PresetName(preset)}, {selected.Count} hạng mục.");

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

        UndoConflicts(preset, context, baseline, dryRun, report);

        for (var i = 0; i < selected.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                report.Cancelled = true;
                _log.Warn("Đã hủy theo yêu cầu.");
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
    /// Switching preset must really change the machine: Siêu mát reverts heat-adding tweaks the app applied earlier,
    /// Cân bằng / Esports revert the CPU-boost-off tweak. Reverts use the stored snapshot (exact original values) and
    /// drop it from the backup, exactly like Restore does for those items. Dry-run only reports them.
    /// </summary>
    private void UndoConflicts(UserPreset preset, TweakContext context, BackupDocument? baseline, bool dryRun, RunReport report)
    {
        var conflicts = PresetRules.ConflictsToUndo(preset);
        if (conflicts.Count == 0)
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

        var order = known.AppliedOrder.Where(known.Snapshots.ContainsKey).ToList();
        order.AddRange(known.Snapshots.Keys.Where(k => !order.Contains(k)));
        order.Reverse();
        var reason = preset == UserPreset.Cool
            ? "làm máy nóng hơn, không dùng ở chế độ Siêu mát"
            : "giảm FPS, chỉ dùng ở chế độ Siêu mát";

        foreach (var id in order.Where(conflicts.Contains))
        {
            var tweak = _catalog.FirstOrDefault(t => t.Id == id);
            if (tweak is null)
            {
                continue;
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
                var result = tweak.Revert(context, known.Snapshots[id]);
                if (result.Outcome != TweakOutcome.Failed)
                {
                    known.Snapshots.Remove(id);
                    known.AppliedOrder.Remove(id);
                    _backup.Save(known);
                    _log.Success($"Đã hoàn tác {tweak.Name} về giá trị gốc ({reason}).", id);
                    report.Results.Add(new TweakResult(id, TweakOutcome.Reverted, result.Message, result.Changes, tweak.RequiresReboot));
                }
                else
                {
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

    /// <summary>
    /// Adds registry values the tweak now targets but the stored snapshot lacks. Values already in the snapshot keep
    /// their original (pre-optimization) data. Returns true when the snapshot changed.
    /// </summary>
    private bool TopUpSnapshot(ITweak tweak, TweakContext context, TweakSnapshot existing)
    {
        TweakSnapshot? fresh;
        try
        {
            fresh = tweak.CaptureSnapshot(context);
        }
        catch (Exception ex)
        {
            _log.Warn($"[{tweak.Id}] Không bổ sung được bản sao lưu: {ex.Message}");
            return false;
        }

        if (fresh is null || fresh.Registry.Count == 0)
        {
            return false;
        }

        var added = 0;
        foreach (var entry in fresh.Registry)
        {
            var known = existing.Registry.Any(e => e.Hive == entry.Hive
                && string.Equals(e.KeyPath, entry.KeyPath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(e.ValueName, entry.ValueName, StringComparison.OrdinalIgnoreCase));
            if (!known)
            {
                existing.Registry.Add(entry);
                added++;
            }
        }

        if (added > 0)
        {
            _log.Info($"[{tweak.Id}] Bổ sung {added} giá trị mới vào bản sao lưu trước khi ghi (giữ khôi phục đối xứng).");
        }

        return added > 0;
    }

    private TweakResult ExecuteOne(ITweak tweak, TweakContext context, BackupDocument? baseline, bool dryRun)
    {
        var addedSnapshot = false;
        try
        {
            if (!dryRun && baseline is not null && !tweak.IsStateless && !baseline.Snapshots.ContainsKey(tweak.Id))
            {
                var snapshot = tweak.CaptureSnapshot(context);
                if (snapshot is not null)
                {
                    baseline.Snapshots[tweak.Id] = snapshot;
                    baseline.AppliedOrder.Remove(tweak.Id);
                    baseline.AppliedOrder.Add(tweak.Id);
                    _backup.Save(baseline); // Persisted BEFORE the first write (crash-safe).
                    addedSnapshot = true;
                }
            }
            else if (!dryRun && baseline is not null && !tweak.IsStateless
                && baseline.Snapshots.TryGetValue(tweak.Id, out var existing)
                && TopUpSnapshot(tweak, context, existing))
            {
                // The tweak gained targets since its snapshot was taken (app update, new game .exe, new adapter):
                // capture their pristine values too, BEFORE writing, so Restore stays 100% symmetric.
                _backup.Save(baseline);
            }

            var result = tweak.Apply(context, dryRun);

            // Prevent snapshot pollution (#4 §4.2): if the tweak did not mutate state, remove its
            // newly captured snapshot so HasBackup stays false and Restore never touches untouched settings.
            if (addedSnapshot && baseline is not null && result.Outcome is TweakOutcome.AlreadyOptimal or TweakOutcome.Skipped)
            {
                baseline.Snapshots.Remove(tweak.Id);
                baseline.AppliedOrder.Remove(tweak.Id);
                _backup.Save(baseline);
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
            var tweak = _catalog.FirstOrDefault(t => t.Id == id);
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
                if (result.Outcome != TweakOutcome.Failed)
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
