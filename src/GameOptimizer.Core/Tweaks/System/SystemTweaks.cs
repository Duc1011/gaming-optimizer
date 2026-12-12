using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;

// Namespace deliberately not "...Tweaks.System": a namespace named System under GameOptimizer
// would shadow the BCL System namespace for every file inside GameOptimizer.Tweaks.
namespace GameOptimizer.Tweaks.SystemOps;

/// <summary>
/// Disables Windows Acrylic/Mica transparency, window/taskbar animations and Aero Peek while preserving ClearType font
/// smoothing — the subset of WinUtil's "Visual Effects - Set to Best Performance" and Atlas OS' visual-effects tweak
/// that both tools agree on and that does not hurt readability.
/// </summary>
public sealed class VisualEffectsTweak : RegistryTweakBase
{
    public const string TweakId = "sys.visualfx";

    public VisualEffectsTweak()
        : base(TweakId, TweakCategory.System, RiskLevel.Safe, PresetLevel.Balanced, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.ThemesPersonalize, RegistryPaths.EnableTransparency, RegValue.DWord(0)),
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.ControlPanelDesktopWindowMetrics, RegistryPaths.MinAnimate, RegValue.Text("0")),
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.ExplorerAdvanced, RegistryPaths.TaskbarAnimations, RegValue.DWord(0)),
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.DwmUser, RegistryPaths.EnableAeroPeek, RegValue.DWord(0)),
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.ExplorerVisualEffects, RegistryPaths.VisualFxSetting, RegValue.DWord(VisualFxCustom)),
    };

    /// <summary>Performance Options "Custom" (3). "Adjust for best performance" (2) is accepted as already optimal.</summary>
    public const long VisualFxCustom = 3;

    protected override bool IsEquivalent(RegistryTarget target, RegValue? current)
    {
        if (string.Equals(target.ValueName, RegistryPaths.VisualFxSetting, StringComparison.OrdinalIgnoreCase))
        {
            return current?.AsNumber is 2 or VisualFxCustom;
        }

        return base.IsEquivalent(target, current);
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var result = base.Apply(context, dryRun);
        if (!dryRun && result.Outcome == TweakOutcome.Applied)
        {
            context.Services.Native.ApplyVisualEffects(disableAnimations: true, keepFontSmoothing: true);
            context.Services.Native.BroadcastSettingChange();
        }

        return result;
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var origMinAnimate = snapshot.Registry.FirstOrDefault(r =>
            string.Equals(r.ValueName, RegistryPaths.MinAnimate, StringComparison.OrdinalIgnoreCase));
        var animationsWereDisabled = origMinAnimate is { ValueExisted: true, Text: "0" };

        var result = base.Revert(context, snapshot);
        context.Services.Native.ApplyVisualEffects(disableAnimations: animationsWereDisabled, keepFontSmoothing: true);
        context.Services.Native.BroadcastSettingChange();
        return result;
    }
}

/// <summary>
/// Disables Background UWP Apps, Windows Widgets / News (WebView2), Dynamic Search Box, and Content Delivery
/// suggestions — freeing RAM and background CPU/disk spikes without removing Microsoft Store or Xbox services.
/// <para>
/// Both Widgets switches are <b>best-effort</b> and never decide <c>IsOptimal</c> / <c>Verify()</c>:
/// <list type="bullet">
/// <item><c>HKCU\...\Explorer\Advanced\TaskbarDa</c> is guarded by the UserChoice Protection Driver (UCPD) on current
/// Windows 11: third-party writes get "access denied" and only Settings can change it (Microsoft Q&amp;A, oofhours.com).</item>
/// <item><c>HKLM\SOFTWARE\Policies\Microsoft\Dsh\AllowNewsAndInterests</c> is the documented "Allow widgets" policy
/// (Policy CSP NewsAndInterests). When Windows refuses the direct write, it is set through the local Group Policy object
/// + gpupdate, exactly how Atlas OS applies it; Windows Home (no local GPO) just skips it.</item>
/// </list>
/// Keys denied by the OS are remembered in <see cref="TweakOptions"/> (persisted to state.json), so a fresh instance
/// after a reboot reports the same state.
/// </para>
/// </summary>
public sealed class BackgroundBloatTweak : RegistryTweakBase
{
    public const string TweakId = "sys.bgbloat";

    /// <summary>HKCU. Taskbar Widgets button (0 = hidden). UCPD-protected on current Windows 11 → best-effort only.</summary>
    public const string ExplorerAdvancedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    public const string TaskbarDaValue = "TaskbarDa";

    public BackgroundBloatTweak()
        : base(TweakId, TweakCategory.System, RiskLevel.Safe, PresetLevel.Balanced, requiresReboot: false)
    {
    }

    public static string DshDisplay => new RegistryTarget(RegHive.LocalMachine, RegistryPaths.DshPolicy, RegistryPaths.AllowNewsAndInterests, RegValue.DWord(0)).Display;

    public static string TaskbarDaDisplay => new RegistryTarget(RegHive.CurrentUser, ExplorerAdvancedKey, TaskbarDaValue, RegValue.DWord(0)).Display;

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.BackgroundAccessApplications, RegistryPaths.GlobalUserDisabled, RegValue.DWord(1)),
        new RegistryTarget(RegHive.CurrentUser, ExplorerAdvancedKey, TaskbarDaValue, RegValue.DWord(0), BestEffort: true),
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.DshPolicy, RegistryPaths.AllowNewsAndInterests, RegValue.DWord(0), BestEffort: true),
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.SearchSettings, RegistryPaths.IsDynamicSearchBoxEnabled, RegValue.DWord(0)),
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.ContentDeliveryManager, RegistryPaths.SystemPaneSuggestionsEnabled, RegValue.DWord(0)),
        new RegistryTarget(RegHive.CurrentUser, RegistryPaths.ContentDeliveryManager, RegistryPaths.SoftLandingEnabled, RegValue.DWord(0)),
    };

    private static bool TryKeyExists(IRegistryAccess registry, RegHive hive, string keyPath, out bool exists)
    {
        try
        {
            exists = registry.KeyExists(hive, keyPath);
            return true;
        }
        catch (Exception ex) when (RegistryAccessErrors.IsAccessError(ex))
        {
            exists = false;
            return false;
        }
    }

    private static bool TryReadRaw(IRegistryAccess registry, RegHive hive, string keyPath, string valueName, out RegValue? value)
    {
        try
        {
            value = registry.GetValue(hive, keyPath, valueName);
            return true;
        }
        catch (Exception ex) when (RegistryAccessErrors.IsAccessError(ex))
        {
            value = null;
            return false;
        }
    }

    /// <summary>Required (non best-effort) targets that are readable and not known to be OS-locked.</summary>
    private IEnumerable<RegistryTarget> CheckableRequired(TweakContext context, out int inaccessible)
    {
        var list = new List<RegistryTarget>();
        inaccessible = 0;
        foreach (var t in GetTargets(context).Where(t => !t.BestEffort))
        {
            if (context.Options.IsOsLocked(t.Display) || !TryRead(context, t, out _))
            {
                inaccessible++;
                continue;
            }

            list.Add(t);
        }

        return list;
    }

    public override TweakState GetCurrentState(TweakContext context)
    {
        var checkable = CheckableRequired(context, out var inaccessible).ToList();
        if (checkable.Count == 0)
        {
            return new TweakState(false, "Các khóa cấu hình nền đang bị giới hạn quyền truy cập bởi Windows");
        }

        var pending = checkable.Count(t => !TryRead(context, t, out var v) || !IsEquivalent(t, v));
        if (pending > 0)
        {
            return new TweakState(false, $"{pending}/{checkable.Count} giá trị chưa tối ưu");
        }

        var notes = new List<string>();
        if (inaccessible > 0)
        {
            notes.Add($"bỏ qua {inaccessible} khóa bị Windows khóa quyền");
        }

        var widgetsNote = DescribeWidgets(context);
        if (widgetsNote is not null)
        {
            notes.Add(widgetsNote);
        }

        return new TweakState(true, notes.Count == 0 ? "Đã tối ưu" : $"Đã tối ưu ({string.Join("; ", notes)})");
    }

    /// <summary>
    /// Human-readable Widgets status. Null when the policy is in force (fully off, including the taskbar button).
    /// </summary>
    public static string? DescribeWidgets(TweakContext context)
    {
        var registry = context.Services.Registry;
        var policyOff = TryReadRaw(registry, RegHive.LocalMachine, RegistryPaths.DshPolicy, RegistryPaths.AllowNewsAndInterests, out var dsh)
            && dsh?.AsNumber == 0;
        if (policyOff)
        {
            return null;
        }

        var buttonHidden = TryReadRaw(registry, RegHive.CurrentUser, ExplorerAdvancedKey, TaskbarDaValue, out var da) && da?.AsNumber == 0;
        var policyState = context.Options.IsOsLocked(DshDisplay)
            ? (context.Services.MachinePolicy.IsAvailable ? "bị Windows khóa quyền" : "bị khóa quyền, máy không có Local Group Policy")
            : "chưa đặt";
        if (buttonHidden)
        {
            return $"nút Widgets đã ẩn (TaskbarDa = 0); chính sách Dsh {policyState} (không bắt buộc)";
        }

        return context.Options.IsOsLocked(TaskbarDaDisplay)
            ? "Widgets còn bật: Windows (UCPD) chặn app ghi TaskbarDa — tắt tay ở Settings › Personalization › Taskbar (không bắt buộc)"
            : $"Widgets chưa tắt; chính sách Dsh {policyState} (không bắt buộc)";
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var registry = context.Services.Registry;

        foreach (var t in GetTargets(context))
        {
            try
            {
                snapshot.Registry.Add(RegistrySnapshotHelper.Capture(registry, t.Hive, t.KeyPath, t.ValueName));
            }
            catch (Exception ex) when (RegistryAccessErrors.IsAccessError(ex))
            {
                context.Log.Write(new LogEntry(
                    DateTime.Now,
                    LogLevel.Warning,
                    $"Không đọc được khóa để sao lưu (bị giới hạn quyền OS) — bỏ qua: {t.Display} ({ex.Message})",
                    Id));
            }
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var targets = GetTargets(context);
        var registry = context.Services.Registry;

        var pending = new List<(RegistryTarget Target, RegValue? Current)>();
        var denied = new List<string>();
        var requiredOk = 0;

        foreach (var t in targets)
        {
            if (context.Options.IsOsLocked(t.Display) && !(t.BestEffort && CanUseMachinePolicy(context, t)))
            {
                // Known OS-locked (remembered across reboots): skip quietly, it no longer blocks IsOptimal.
                denied.Add(t.Display);
                continue;
            }

            if (!TryRead(context, t, out var current))
            {
                denied.Add(t.Display);
                if (!dryRun)
                {
                    context.Options.MarkOsLocked(t.Display);
                }

                context.Log.Write(new LogEntry(DateTime.Now, LogLevel.Warning, $"Bỏ qua khóa bị giới hạn quyền đọc OS: {t.Display}", Id));
                continue;
            }

            if (IsEquivalent(t, current))
            {
                if (!t.BestEffort)
                {
                    requiredOk++;
                }

                continue;
            }

            if (!t.CreateKeyIfMissing && (!TryKeyExists(registry, t.Hive, t.KeyPath, out var exists) || !exists))
            {
                continue;
            }

            if (!HasCapturedRegistryTarget(context, t))
            {
                denied.Add(t.Display);
                context.Log.Write(new LogEntry(DateTime.Now, LogLevel.Warning, $"Bỏ qua khóa chưa sao lưu: {t.Display}", Id));
                continue;
            }

            pending.Add((t, current));
        }

        if (pending.Count == 0)
        {
            var suffix = denied.Count > 0 ? $" (bỏ qua {denied.Count} khóa bị giới hạn quyền OS: {string.Join(", ", denied)})" : string.Empty;
            return requiredOk > 0 || denied.Count == 0
                ? Result(TweakOutcome.AlreadyOptimal, "Đã ở trạng thái tối ưu." + suffix)
                : Result(TweakOutcome.Skipped, $"Tất cả khóa đều bị giới hạn quyền truy cập OS: {string.Join(", ", denied)}.");
        }

        if (dryRun)
        {
            var planned = pending.Select(p => new PlannedChange(p.Target.Display, RegistryValueComparer.Format(p.Current), RegistryValueComparer.Format(p.Target.Desired))).ToList();
            var note = denied.Count > 0 ? $" (bỏ qua {denied.Count} khóa bị khóa quyền)" : string.Empty;
            return Result(TweakOutcome.WouldApply, $"Sẽ thay đổi {pending.Count} giá trị{note}.", planned);
        }

        var appliedChanges = new List<PlannedChange>();
        var requiredFailed = 0;
        foreach (var (t, current) in pending)
        {
            try
            {
                registry.SetValue(t.Hive, t.KeyPath, t.ValueName, t.Desired);
                context.Options.ClearOsLocked(t.Display);
                appliedChanges.Add(new PlannedChange(t.Display, RegistryValueComparer.Format(current), RegistryValueComparer.Format(t.Desired)));
            }
            catch (Exception ex) when (RegistryAccessErrors.IsAccessError(ex))
            {
                if (t.BestEffort && TryApplyViaMachinePolicy(context, t, current))
                {
                    appliedChanges.Add(new PlannedChange(t.Display + " (qua Local Group Policy)", RegistryValueComparer.Format(current), RegistryValueComparer.Format(t.Desired)));
                    continue;
                }

                denied.Add(t.Display);
                context.Options.MarkOsLocked(t.Display);
                if (!t.BestEffort)
                {
                    requiredFailed++;
                }

                context.Log.Write(new LogEntry(
                    DateTime.Now,
                    LogLevel.Warning,
                    t.BestEffort
                        ? $"Khóa tùy chọn bị Windows khóa quyền ghi — bỏ qua, không ảnh hưởng các mục còn lại: {t.Display}"
                        : $"Bỏ qua khóa bị giới hạn quyền ghi OS: {t.Display} ({ex.Message})",
                    Id));
            }
        }

        var skippedNote = denied.Count > 0
            ? $" (bỏ qua {denied.Count} khóa bị giới hạn quyền OS: {string.Join(", ", denied)})"
            : string.Empty;

        if (appliedChanges.Count > 0)
        {
            return Result(TweakOutcome.Applied, $"Đã thay đổi {appliedChanges.Count} giá trị{skippedNote}.", appliedChanges);
        }

        // Only "already optimal" when every required key that could be checked is optimal and none failed to write.
        if (requiredOk > 0 && requiredFailed == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, $"Các khóa có quyền ghi đã tối ưu{skippedNote}.");
        }

        return Result(TweakOutcome.Skipped, $"Không thể ghi do hệ điều hành giới hạn quyền truy cập: {string.Join(", ", denied)}.");
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var registry = context.Services.Registry;
        var denied = new List<string>();

        for (var i = snapshot.Registry.Count - 1; i >= 0; i--)
        {
            var entry = snapshot.Registry[i];
            var display = $"{(entry.Hive == RegHive.LocalMachine ? "HKLM" : "HKCU")}\\{entry.KeyPath}\\{entry.ValueName}";

            // A value applied through the local GPO must be restored through it, or the next policy refresh
            // would write the optimized value back.
            if (WasAppliedViaPolicy(context, entry) && TryRestoreViaMachinePolicy(context, entry))
            {
                continue;
            }

            // Skip untouched targets (for example keys that were skipped during Apply due to OS ACLs)
            // so Revert never triggers unnecessary write/delete operations on locked keys.
            if (IsAlreadyAtSnapshotState(registry, entry))
            {
                continue;
            }

            try
            {
                RegistrySnapshotHelper.Restore(registry, entry);
            }
            catch (Exception ex) when (RegistryAccessErrors.IsAccessError(ex))
            {
                if (TryRestoreViaMachinePolicy(context, entry))
                {
                    continue;
                }

                denied.Add(display);
                context.Log.Write(new LogEntry(
                    DateTime.Now,
                    LogLevel.Warning,
                    $"Bỏ qua khôi phục khóa bị giới hạn quyền OS: {display} ({ex.Message})",
                    Id));
            }
        }

        // After a restore the system is back to its original state: forget the lock marks so a future
        // optimization re-checks them instead of silently skipping.
        foreach (var t in GetTargets(context))
        {
            ClearMarkers(context, t);
        }

        return denied.Count > 0
            ? Reverted($"Đã khôi phục các khóa khả dụng (bỏ qua {denied.Count} khóa bị giới hạn quyền OS: {string.Join(", ", denied)}).")
            : Reverted();
    }

    public override bool Verify(TweakContext context)
    {
        var checkable = CheckableRequired(context, out _).ToList();
        var registry = context.Services.Registry;
        var verified = 0;
        foreach (var t in checkable)
        {
            if (!t.CreateKeyIfMissing && (!TryKeyExists(registry, t.Hive, t.KeyPath, out var exists) || !exists))
            {
                continue;
            }

            verified++;
            if (!TryRead(context, t, out var current) || !IsEquivalent(t, current))
            {
                return false;
            }
        }

        return verified > 0;
    }

    private static bool IsAlreadyAtSnapshotState(IRegistryAccess registry, RegistryValueSnapshot entry)
    {
        var original = entry.ToRegValue();
        if (!TryKeyExists(registry, entry.Hive, entry.KeyPath, out var keyExists))
        {
            return false;
        }

        if (original is null)
        {
            if (!keyExists)
            {
                return true;
            }

            return entry.KeyExisted
                && TryReadRaw(registry, entry.Hive, entry.KeyPath, entry.ValueName, out var cur)
                && cur is null;
        }

        return keyExists
            && TryReadRaw(registry, entry.Hive, entry.KeyPath, entry.ValueName, out var current)
            && RegistryValueComparer.AreEqual(current, original);
    }
}

public sealed class TrimTweak : RegistryTweakBase
{
    public const string TweakId = "sys.trim";

    public TrimTweak()
        : base(TweakId, TweakCategory.System, RiskLevel.Safe, PresetLevel.Balanced, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        profile.HasSsd ? Ok() : No("Không phát hiện SSD/NVMe — TRIM không áp dụng cho HDD.");

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.FileSystem, RegistryPaths.DisableDeleteNotification, RegValue.DWord(0)),
    };

    // Missing value = default = TRIM enabled.
    protected override bool IsEquivalent(RegistryTarget target, RegValue? current) =>
        current is null || current.AsNumber == 0;
}

public sealed class TempCleanTweak : StatelessTweakBase
{
    public const string TweakId = "sys.temp";

    public TempCleanTweak()
        : base(TweakId, TweakCategory.System, RiskLevel.Safe, PresetLevel.Balanced)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    public static IReadOnlyList<string> DefaultRoots()
    {
        var roots = new List<string> { Path.GetTempPath() };
        var windir = Environment.GetEnvironmentVariable("SystemRoot");
        if (!string.IsNullOrEmpty(windir))
        {
            roots.Add(Path.Combine(windir, "Temp"));
        }

        return roots;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var simulate = dryRun || context.IsReadOnly;
        var report = SafeFileCleaner.Clean(context.Options.TempRootsOverride ?? DefaultRoots(), context.Options.TempMinAge, simulate);
        var summary = $"{report.Files} tệp, {report.Bytes / (1024.0 * 1024.0):0.#} MB";
        var change = new PlannedChange("File tạm (> 24 giờ)", summary, simulate ? "sẽ xóa" : "đã xóa");
        var skipped = report.Skipped > 0 ? $" Bỏ qua {report.Skipped} tệp đang bị khóa/không có quyền." : string.Empty;

        if (simulate)
        {
            return Result(TweakOutcome.WouldApply, $"Sẽ dọn {summary}.", change);
        }

        return Result(TweakOutcome.Executed, $"Đã dọn {summary}.{skipped}", change);
    }
}

public sealed class ShaderCacheTweak : StatelessTweakBase
{
    public const string TweakId = "sys.shader";

    public ShaderCacheTweak()
        : base(TweakId, TweakCategory.System, RiskLevel.Moderate, PresetLevel.CustomOnly)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    public static IReadOnlyList<string> DefaultRoots()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local))
        {
            return Array.Empty<string>();
        }

        return new[]
        {
            Path.Combine(local, "D3DSCache"),
            Path.Combine(local, "NVIDIA", "DXCache"),
            Path.Combine(local, "NVIDIA", "GLCache"),
            Path.Combine(local, "AMD", "DxCache"),
            Path.Combine(local, "AMD", "DxcCache"),
            Path.Combine(local, "AMD", "VkCache"),
            Path.Combine(local, "Intel", "ShaderCache"),
        };
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var simulate = dryRun || context.IsReadOnly;
        var report = SafeFileCleaner.Clean(context.Options.ShaderRootsOverride ?? DefaultRoots(), TimeSpan.Zero, simulate);
        var summary = $"{report.Files} tệp, {report.Bytes / (1024.0 * 1024.0):0.#} MB";
        var change = new PlannedChange("Shader cache", summary, simulate ? "sẽ xóa" : "đã xóa");
        return simulate
            ? Result(TweakOutcome.WouldApply, $"Sẽ xóa {summary} shader cache.", change)
            : Result(TweakOutcome.Executed, $"Đã xóa {summary} shader cache (bỏ qua {report.Skipped} tệp đang dùng).", change);
    }
}

public sealed record CleanReport(int Files, long Bytes, int Skipped);

/// <summary>
/// Conservative deleter: only inside roots whose path contains "temp" or "cache", never follows
/// junctions/symlinks, skips locked files, and keeps the root folders themselves.
/// </summary>
public static class SafeFileCleaner
{
    public static bool IsSafeRoot(string root)
    {
        try
        {
            var full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (full.Length < 8 || Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar) == full)
            {
                return false;
            }

            var leafPath = full.ToLowerInvariant();
            return leafPath.Contains("temp") || leafPath.Contains("cache");
        }
        catch
        {
            return false;
        }
    }

    public static CleanReport Clean(IEnumerable<string> roots, TimeSpan minAge, bool simulate)
    {
        int files = 0, skipped = 0;
        long bytes = 0;
        var cutoff = DateTime.UtcNow - minAge;

        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!IsSafeRoot(root) || !Directory.Exists(root))
            {
                continue;
            }

            Walk(new DirectoryInfo(root), isRoot: true);
        }

        return new CleanReport(files, bytes, skipped);

        void Walk(DirectoryInfo dir, bool isRoot)
        {
            if (!isRoot && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return; // Never follow junctions/symlinks out of the temp tree.
            }

            IEnumerable<FileInfo> fileList;
            IEnumerable<DirectoryInfo> dirList;
            try
            {
                fileList = dir.EnumerateFiles().ToList();
                dirList = dir.EnumerateDirectories().ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                skipped++;
                return;
            }

            foreach (var file in fileList)
            {
                try
                {
                    if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.LastWriteTimeUtc > cutoff)
                    {
                        continue;
                    }

                    var length = file.Length;
                    if (!simulate)
                    {
                        file.Delete();
                    }

                    files++;
                    bytes += length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped++; // Locked or protected: leave it.
                }
            }

            foreach (var sub in dirList)
            {
                Walk(sub, isRoot: false);
                if (simulate || sub.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                try
                {
                    sub.Refresh();
                    if (sub.LastWriteTimeUtc <= cutoff && !sub.EnumerateFileSystemInfos().Any())
                    {
                        sub.Delete();
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Folder in use; fine.
                }
            }
        }
    }
}
