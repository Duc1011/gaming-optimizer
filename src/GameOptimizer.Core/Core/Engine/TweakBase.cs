using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Localization;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.Core.Engine;

public abstract class TweakBase : ITweak
{
    protected TweakBase(
        string id,
        TweakCategory category,
        RiskLevel risk,
        PresetLevel minPreset,
        bool requiresReboot,
        bool isStateless = false)
    {
        Id = id;
        Category = category;
        RiskLevel = risk;
        MinPreset = minPreset;
        RequiresReboot = requiresReboot;
        IsStateless = isStateless;

        var text = TweakTexts.Get(id);
        Name = text.Name;
        Description = text.Description;
        TechnicalDetail = text.TechnicalDetail;
    }

    public string Id { get; }

    public string Name { get; }

    public string Description { get; }

    public string TechnicalDetail { get; }

    public TweakCategory Category { get; }

    public RiskLevel RiskLevel { get; }

    public PresetLevel MinPreset { get; }

    public bool RequiresReboot { get; }

    public bool IsStateless { get; }

    public virtual PresetLevel GetMinPreset(HardwareProfile profile) => MinPreset;

    public abstract (bool Supported, string Reason) IsSupported(HardwareProfile profile);

    public abstract TweakState GetCurrentState(TweakContext context);

    public abstract TweakSnapshot? CaptureSnapshot(TweakContext context);

    public abstract TweakResult Apply(TweakContext context, bool dryRun);

    public abstract TweakResult Revert(TweakContext context, TweakSnapshot snapshot);

    public abstract bool Verify(TweakContext context);

    protected static (bool Supported, string Reason) Ok() => (true, string.Empty);

    protected static (bool Supported, string Reason) No(string reason) => (false, reason);

    protected TweakSnapshot NewSnapshot() => new() { TweakId = Id, CapturedAtUtc = DateTime.UtcNow };

    protected TweakResult Result(TweakOutcome outcome, string message, params PlannedChange[] changes) =>
        Result(outcome, message, (IReadOnlyList<PlannedChange>)changes);

    protected TweakResult Result(TweakOutcome outcome, string message, IReadOnlyList<PlannedChange> changes) =>
        new(Id, outcome, message, changes, RequiresReboot && outcome == TweakOutcome.Applied);

    protected TweakResult Reverted(string message = "Đã khôi phục giá trị gốc.") => Result(TweakOutcome.Reverted, message);

    protected static void CaptureAcPowerValue(TweakContext context, TweakSnapshot snapshot, Guid scheme, Guid subgroup, Guid setting)
    {
        if (context.Services.Power.ReadAcValueIndex(scheme, subgroup, setting) is { } value)
        {
            (snapshot.PowerAcValues ??= []).Add(new PowerAcValueSnapshot(scheme, subgroup, setting, value));
        }
    }

    // An OEM service or another optimizer can switch the active plan after capture. Only write targets that were saved.
    protected static uint? GetCapturedAcPowerValue(TweakContext context, Guid scheme, Guid subgroup, Guid setting) =>
        context.CapturedSnapshot is { } saved
            ? saved.PowerAcValues?.FirstOrDefault(value => value.Scheme == scheme && value.Subgroup == subgroup && value.Setting == setting)?.Value
            : context.Services.Power.ReadAcValueIndex(scheme, subgroup, setting);

    protected TweakResult RevertAcPowerValues(TweakContext context, TweakSnapshot snapshot, Guid subgroup,
        params (Guid Setting, string Key)[] legacySettings)
    {
        var originals = snapshot.PowerAcValues?.ToList() ?? [];
        if (snapshot.Data.TryGetValue("Scheme", out var schemeText) && Guid.TryParse(schemeText, out var legacyScheme))
        {
            foreach (var (setting, key) in legacySettings)
            {
                if (!snapshot.Data.TryGetValue(key, out var text) || !uint.TryParse(text, out var value))
                {
                    continue;
                }

                // The old-format entry predates any typed entry captured during a later reapply.
                originals.RemoveAll(entry => entry.Scheme == legacyScheme && entry.Subgroup == subgroup && entry.Setting == setting);
                originals.Add(new PowerAcValueSnapshot(legacyScheme, subgroup, setting, value));
            }
        }

        if (originals.Count == 0)
        {
            return Reverted("Không có giá trị nguồn gốc để ghi lại.");
        }

        var power = context.Services.Power;
        var plans = power.ListSchemes().Select(s => s.Id).ToHashSet();
        if (plans.Count == 0)
        {
            return Result(TweakOutcome.Failed, "Không đọc được danh sách Power Plan để khôi phục.");
        }

        var unresolved = new List<PowerAcValueSnapshot>();
        foreach (var value in originals.Where(value => plans.Contains(value.Scheme)))
        {
            // Equal on disk can still mean a previous write succeeded without activating the settings of the live plan.
            if (!power.WriteAcValueIndex(value.Scheme, value.Subgroup, value.Setting, value.Value))
            {
                unresolved.Add(value);
            }
        }

        if (unresolved.Count == 0)
        {
            return Reverted();
        }

        if (unresolved.Count < originals.Count)
        {
            snapshot.PowerAcValues = unresolved;
            snapshot.Data.Remove("Scheme");
            foreach (var (_, key) in legacySettings)
            {
                snapshot.Data.Remove(key);
            }

            snapshot.RestoreProgressChanged = true;
        }

        return Result(TweakOutcome.Failed, "Không ghi lại được toàn bộ thiết lập nguồn.");
    }
}

/// <summary>One-shot actions (flush/purge/clean): nothing to snapshot or revert (AI.md §2.2).</summary>
public abstract class StatelessTweakBase : TweakBase
{
    protected StatelessTweakBase(string id, TweakCategory category, RiskLevel risk, PresetLevel minPreset)
        : base(id, category, risk, minPreset, requiresReboot: false, isStateless: true)
    {
    }

    public override TweakState GetCurrentState(TweakContext context) =>
        new(false, "Tác vụ dọn dẹp — chạy mỗi lần tối ưu", IsStateless: true);

    public override TweakSnapshot? CaptureSnapshot(TweakContext context) => null;

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot) =>
        Result(TweakOutcome.Reverted, "Tác vụ một lần — không có gì để khôi phục.");

    public override bool Verify(TweakContext context) => true;
}

/// <summary>
/// Base for tweaks that only set registry values. Gives symmetric Apply/Revert/Verify for free:
/// snapshot = exact prior value (or absence), revert = rewrite or delete, verify = re-read.
/// </summary>
public abstract class RegistryTweakBase : TweakBase
{
    protected RegistryTweakBase(string id, TweakCategory category, RiskLevel risk, PresetLevel minPreset, bool requiresReboot)
        : base(id, category, risk, minPreset, requiresReboot)
    {
    }

    /// <summary>Message used when <see cref="GetTargets"/> yields nothing on this machine.</summary>
    protected virtual string NoTargetsMessage => "Không có mục phù hợp trên máy này.";

    protected abstract IReadOnlyList<RegistryTarget> GetTargets(TweakContext context);

    /// <summary>Lets a tweak treat equivalent values as optimal (e.g. Windows defaults).</summary>
    protected virtual bool IsEquivalent(RegistryTarget target, RegValue? current) =>
        RegistryValueComparer.AreEqual(current, target.Desired);

    protected static RegValue? Read(TweakContext context, RegistryTarget t) =>
        context.Services.Registry.GetValue(t.Hive, t.KeyPath, t.ValueName);

    protected static bool HasCapturedRegistryTarget(TweakContext context, RegistryTarget target) =>
        context.CapturedSnapshot is not { } saved || saved.Registry.Any(entry => entry.Hive == target.Hive
            && string.Equals(entry.KeyPath, target.KeyPath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(entry.ValueName, target.ValueName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Best-effort read: null + false when the OS denies access.</summary>
    protected static bool TryRead(TweakContext context, RegistryTarget t, out RegValue? value)
    {
        try
        {
            value = Read(context, t);
            return true;
        }
        catch (Exception ex) when (RegistryAccessErrors.IsAccessError(ex))
        {
            value = null;
            return false;
        }
    }

    /// <summary>Required targets decide IsOptimal / Verify; best-effort targets never do.</summary>
    protected static IReadOnlyList<RegistryTarget> Required(IReadOnlyList<RegistryTarget> targets) =>
        targets.Any(t => !t.BestEffort) ? targets.Where(t => !t.BestEffort).ToList() : targets;

    /// <summary>gpupdate budget for the local Group Policy fallback (Atlas OS waits up to 600 s; 90 s is ample locally).</summary>
    protected static readonly TimeSpan PolicyRefreshTimeout = TimeSpan.FromSeconds(90);

    /// <summary>
    /// True when an OS-refused <c>HKLM\SOFTWARE\Policies</c> DWORD may be written through the local Group Policy
    /// object on this run (available edition, and the policy route has not already failed for this value).
    /// </summary>
    protected static bool CanUseMachinePolicy(TweakContext context, RegistryTarget t) =>
        MachinePolicyPaths.IsPolicyDword(t.Hive, t.KeyPath, t.Desired)
        && context.Services.MachinePolicy.IsAvailable
        && !context.Options.IsOsLocked(MachinePolicyPaths.PolicyFailedMarker(t.Display));

    /// <summary>
    /// Fallback for a policy value whose direct write Windows refused: set it in the local GPO, refresh policy, then
    /// read the registry back. If Windows did not apply it, the GPO entry is rolled back so nothing lands later
    /// outside the backup's knowledge.
    /// </summary>
    protected bool TryApplyViaMachinePolicy(TweakContext context, RegistryTarget t, RegValue? before)
    {
        if (!CanUseMachinePolicy(context, t))
        {
            return false;
        }

        var policy = context.Services.MachinePolicy;
        try
        {
            policy.SetDword(t.KeyPath, t.ValueName, unchecked((uint)(t.Desired.AsNumber ?? 0)));
            var refreshed = RefreshPolicyWithNotice(context);
            if (TryRead(context, t, out var now) && IsEquivalent(t, now))
            {
                context.Options.ClearOsLocked(t.Display);
                context.Options.ClearOsLocked(MachinePolicyPaths.PolicyFailedMarker(t.Display));
                context.Options.MarkOsLocked(MachinePolicyPaths.PolicyAppliedMarker(t.Display));
                context.Log.Write(new LogEntry(DateTime.Now, LogLevel.Info,
                    $"Ghi trực tiếp bị Windows từ chối → đã đặt qua Local Group Policy (gpupdate) và kiểm chứng: {t.Display}", Id));
                return true;
            }

            RollbackPolicy(policy, t.KeyPath, t.ValueName, before);
            context.Log.Write(new LogEntry(DateTime.Now, LogLevel.Warning,
                refreshed
                    ? $"Local Group Policy không áp được giá trị — đã hoàn tác mục GPO: {t.Display}"
                    : $"gpupdate không hoàn tất — đã hoàn tác mục GPO: {t.Display}", Id));
        }
        catch (DryRunViolationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            RollbackPolicy(policy, t.KeyPath, t.ValueName, before);
            context.Log.Write(new LogEntry(DateTime.Now, LogLevel.Warning, $"Không ghi được Local Group Policy cho {t.Display}: {ex.Message}", Id));
        }

        context.Options.MarkOsLocked(MachinePolicyPaths.PolicyFailedMarker(t.Display));
        return false;
    }

    /// <summary>gpupdate can take several seconds: tell the user first so the app does not look frozen.</summary>
    protected bool RefreshPolicyWithNotice(TweakContext context)
    {
        context.Log.Write(new LogEntry(DateTime.Now, LogLevel.Info,
            "Đang cập nhật Local Group Policy (gpupdate), có thể mất vài giây…", Id));
        return context.Services.MachinePolicy.Refresh(PolicyRefreshTimeout);
    }

    /// <summary>Restores a refused policy value through the local GPO (delete = "Not configured"), then verifies.</summary>
    protected bool TryRestoreViaMachinePolicy(TweakContext context, RegistryValueSnapshot entry)
    {
        var original = entry.ToRegValue();
        var policy = context.Services.MachinePolicy;
        if (!MachinePolicyPaths.IsPolicyDword(entry.Hive, entry.KeyPath, original) || !policy.IsAvailable)
        {
            return false;
        }

        var display = MachinePolicyPaths.Display(entry.Hive, entry.KeyPath, entry.ValueName);
        try
        {
            if (original is null)
            {
                policy.DeleteValue(entry.KeyPath, entry.ValueName);
            }
            else
            {
                policy.SetDword(entry.KeyPath, entry.ValueName, unchecked((uint)(original.AsNumber ?? 0)));
            }

            RefreshPolicyWithNotice(context);
            var now = context.Services.Registry.GetValue(entry.Hive, entry.KeyPath, entry.ValueName);
            var ok = original is null ? now is null : RegistryValueComparer.AreEqual(now, original);
            context.Log.Write(new LogEntry(DateTime.Now, ok ? LogLevel.Info : LogLevel.Warning,
                ok
                    ? $"Đã khôi phục qua Local Group Policy: {display}"
                    : $"Local Group Policy chưa khôi phục được: {display}", Id));
            return ok;
        }
        catch (DryRunViolationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            context.Log.Write(new LogEntry(DateTime.Now, LogLevel.Warning, $"Không khôi phục được qua Local Group Policy {display}: {ex.Message}", Id));
            return false;
        }
    }

    /// <summary>True when Apply put this value in the local GPO: Restore must go through the GPO as well, otherwise
    /// the next policy refresh would write the optimized value back.</summary>
    protected static bool WasAppliedViaPolicy(TweakContext context, RegistryValueSnapshot entry) =>
        context.Options.IsOsLocked(MachinePolicyPaths.PolicyAppliedMarker(MachinePolicyPaths.Display(entry.Hive, entry.KeyPath, entry.ValueName)));

    /// <summary>Clears every lock / policy marker of a target after a restore.</summary>
    protected static void ClearMarkers(TweakContext context, RegistryTarget t)
    {
        context.Options.ClearOsLocked(t.Display);
        context.Options.ClearOsLocked(MachinePolicyPaths.PolicyFailedMarker(t.Display));
        context.Options.ClearOsLocked(MachinePolicyPaths.PolicyAppliedMarker(t.Display));
    }

    private static void RollbackPolicy(IMachinePolicyService policy, string keyPath, string valueName, RegValue? before)
    {
        try
        {
            if (before?.Kind == RegKind.DWord)
            {
                policy.SetDword(keyPath, valueName, unchecked((uint)(before.AsNumber ?? 0)));
            }
            else
            {
                policy.DeleteValue(keyPath, valueName);
            }
        }
        catch
        {
            // Best effort: the entry was never applied to the registry, and the original error is already logged.
        }
    }

    public override TweakState GetCurrentState(TweakContext context)
    {
        var targets = GetTargets(context);
        if (targets.Count == 0)
        {
            return new TweakState(false, NoTargetsMessage);
        }

        var required = Required(targets);
        var values = required.Select(target => Read(context, target)).ToArray();
        var matched = required.Where((target, index) => IsEquivalent(target, values[index])).Count();
        var optimal = matched == required.Count;
        var summary = TweakTexts.RegistryState(Id, values, matched);
        return new TweakState(optimal, optimal ? summary + DescribeOptional(context, targets) : summary);
    }

    /// <summary>Short note about best-effort targets that are not (or cannot be) set.</summary>
    protected string DescribeOptional(TweakContext context, IReadOnlyList<RegistryTarget> targets)
    {
        var optional = targets.Where(t => t.BestEffort && targets.Any(x => !x.BestEffort)).ToList();
        if (optional.Count == 0)
        {
            return string.Empty;
        }

        var locked = optional.Count(t => context.Options.IsOsLocked(t.Display));
        var unset = optional.Count(t => !context.Options.IsOsLocked(t.Display) && (!TryRead(context, t, out var v) || !IsEquivalent(t, v)));
        if (locked > 0)
        {
            return $" (bỏ qua {locked} khóa chính sách tùy chọn bị Windows khóa quyền ghi — không ảnh hưởng)";
        }

        return unset > 0 ? $" ({unset} khóa chính sách tùy chọn chưa đặt — không bắt buộc)" : string.Empty;
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        foreach (var t in GetTargets(context))
        {
            try
            {
                snapshot.Registry.Add(RegistrySnapshotHelper.Capture(context.Services.Registry, t.Hive, t.KeyPath, t.ValueName));
            }
            catch (Exception ex) when (t.BestEffort && RegistryAccessErrors.IsAccessError(ex))
            {
                context.Log.Write(new LogEntry(DateTime.Now, LogLevel.Warning, $"Không đọc được khóa tùy chọn để sao lưu — bỏ qua: {t.Display}", Id));
            }
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var targets = GetTargets(context);
        if (targets.Count == 0)
        {
            return Result(TweakOutcome.Skipped, NoTargetsMessage);
        }

        var registry = context.Services.Registry;
        var pending = new List<(RegistryTarget Target, RegValue? Current)>();
        foreach (var t in targets)
        {
            if (t.BestEffort && context.Options.IsOsLocked(t.Display) && !CanUseMachinePolicy(context, t))
            {
                continue; // Known OS-locked optional key with no policy route left: don't retry on every run.
            }

            if (!TryRead(context, t, out var current))
            {
                if (t.BestEffort)
                {
                    continue;
                }

                throw new UnauthorizedAccessException($"Không đọc được {t.Display}");
            }

            if (IsEquivalent(t, current))
            {
                continue;
            }

            if (!t.CreateKeyIfMissing && !registry.KeyExists(t.Hive, t.KeyPath))
            {
                continue; // Never invent device/interface keys.
            }

            if (!HasCapturedRegistryTarget(context, t))
            {
                if (!t.BestEffort)
                {
                    throw new InvalidOperationException($"Chưa sao lưu được giá trị gốc: {t.Display}");
                }

                context.Log.Write(new LogEntry(DateTime.Now, LogLevel.Warning, $"Bỏ qua khóa tùy chọn chưa sao lưu: {t.Display}", Id));
                continue;
            }

            pending.Add((t, current));
        }

        if (pending.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, "Đã ở trạng thái tối ưu." + DescribeOptional(context, targets));
        }

        var planned = pending.Select(p => new PlannedChange(p.Target.Display, RegistryValueComparer.Format(p.Current), RegistryValueComparer.Format(p.Target.Desired))).ToList();
        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, $"Sẽ thay đổi {pending.Count} giá trị.", planned);
        }

        var applied = new List<PlannedChange>();
        var skipped = new List<string>();
        for (var i = 0; i < pending.Count; i++)
        {
            var t = pending[i].Target;
            try
            {
                registry.SetValue(t.Hive, t.KeyPath, t.ValueName, t.Desired);
                context.Options.ClearOsLocked(t.Display);
                applied.Add(planned[i]);
            }
            catch (Exception ex) when (t.BestEffort && RegistryAccessErrors.IsAccessError(ex))
            {
                if (TryApplyViaMachinePolicy(context, t, pending[i].Current))
                {
                    applied.Add(planned[i]);
                    continue;
                }

                context.Options.MarkOsLocked(t.Display);
                skipped.Add(t.Display);
                context.Log.Write(new LogEntry(DateTime.Now, LogLevel.Warning, $"Bỏ qua khóa tùy chọn bị Windows khóa quyền ghi: {t.Display}", Id));
            }
        }

        var note = skipped.Count > 0 ? $" (bỏ qua {skipped.Count} khóa tùy chọn bị khóa quyền)" : string.Empty;
        return applied.Count > 0
            ? Result(TweakOutcome.Applied, $"Đã thay đổi {applied.Count} giá trị{note}.", applied)
            : Result(TweakOutcome.AlreadyOptimal, "Các giá trị bắt buộc đã tối ưu" + note + ".");
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        // Reverse order so values are removed before their (app-created) key is deleted.
        var skipped = 0;
        for (var i = snapshot.Registry.Count - 1; i >= 0; i--)
        {
            var entry = snapshot.Registry[i];
            if (WasAppliedViaPolicy(context, entry) && TryRestoreViaMachinePolicy(context, entry))
            {
                continue;
            }

            try
            {
                RegistrySnapshotHelper.Restore(context.Services.Registry, entry);
            }
            catch (Exception ex) when (RegistryAccessErrors.IsAccessError(ex) && IsBestEffortEntry(context, entry))
            {
                if (!TryRestoreViaMachinePolicy(context, entry))
                {
                    skipped++;
                }
            }
        }

        foreach (var t in GetTargets(context))
        {
            ClearMarkers(context, t);
        }

        return skipped > 0 ? Reverted($"Đã khôi phục (bỏ qua {skipped} khóa tùy chọn bị khóa quyền).") : Reverted();
    }

    private bool IsBestEffortEntry(TweakContext context, RegistryValueSnapshot entry) =>
        GetTargets(context).Any(t => t.BestEffort && t.Hive == entry.Hive
            && string.Equals(t.KeyPath, entry.KeyPath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(t.ValueName, entry.ValueName, StringComparison.OrdinalIgnoreCase));

    public override bool Verify(TweakContext context)
    {
        var registry = context.Services.Registry;
        return Required(GetTargets(context))
            .Where(t => t.CreateKeyIfMissing || registry.KeyExists(t.Hive, t.KeyPath))
            .All(t => IsEquivalent(t, Read(context, t)));
    }
}

/// <summary>Classifies registry exceptions caused by OS ACLs / policy locks.</summary>
public static class RegistryAccessErrors
{
    public static bool IsAccessError(Exception ex) => ex is UnauthorizedAccessException or System.Security.SecurityException;
}

/// <summary>Sets one AC power-setting index on the active scheme (AC only, battery left alone).</summary>
public abstract class PowerSettingTweakBase : TweakBase
{
    private readonly Guid _subgroup;
    private readonly Guid _setting;
    private readonly uint _desired;
    private readonly string _label;

    protected PowerSettingTweakBase(
        string id,
        TweakCategory category,
        RiskLevel risk,
        PresetLevel minPreset,
        Guid subgroup,
        Guid setting,
        uint desired,
        string label)
        : base(id, category, risk, minPreset, requiresReboot: false)
    {
        _subgroup = subgroup;
        _setting = setting;
        _desired = desired;
        _label = label;
    }

    public override TweakState GetCurrentState(TweakContext context)
    {
        var active = context.Services.Power.GetActiveScheme();
        if (active is null)
        {
            return new TweakState(false, "Không đọc được Power Plan");
        }

        var value = context.Services.Power.ReadAcValueIndex(active.Value, _subgroup, _setting);
        return new TweakState(value == _desired, $"{_label} (AC) = {Describe(value)}");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var active = context.Services.Power.GetActiveScheme();
        if (active is not null)
        {
            CaptureAcPowerValue(context, snapshot, active.Value, _subgroup, _setting);
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var power = context.Services.Power;
        if (!dryRun && context.Profile.IsLaptop && context.Services.Native.GetCurrentPowerSource() == PowerSource.Battery)
        {
            return Result(TweakOutcome.Skipped, "Máy đã chuyển sang dùng pin — bỏ qua thay đổi nguồn AC.");
        }

        var active = power.GetActiveScheme();
        if (active is null)
        {
            return Result(TweakOutcome.Failed, "Không đọc được Power Plan đang dùng.");
        }

        var value = GetCapturedAcPowerValue(context, active.Value, _subgroup, _setting);
        if (value is null)
        {
            return Result(TweakOutcome.Skipped, $"Không có giá trị gốc cho {_label} trên Power Plan đang dùng.");
        }

        if (value == _desired)
        {
            return Result(TweakOutcome.AlreadyOptimal, "Đã ở trạng thái tối ưu.");
        }

        var change = new PlannedChange($"Power Plan › {_label} (AC)", Describe(value), Describe(_desired));
        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, "Sẽ thay đổi thiết lập nguồn.", change);
        }

        return power.WriteAcValueIndex(active.Value, _subgroup, _setting, _desired)
            ? Result(TweakOutcome.Applied, "Đã thay đổi thiết lập nguồn.", change)
            : Result(TweakOutcome.Failed, "powrprof từ chối ghi thiết lập.");
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot) =>
        RevertAcPowerValues(context, snapshot, _subgroup, (_setting, "AcValue"));

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;

    protected virtual string Describe(uint? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?";
}
