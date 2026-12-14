using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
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

/// <summary>
/// Disables NVMe Non-Operational Power State Permissive Mode (NOPPME = 0) and sets Primary NVMe Idle
/// Timeout = 0 on AC power to eliminate 5–20 ms NVMe APST wake-up hitches during asset streaming.
/// </summary>
public sealed class NvmePowerTweak : TweakBase
{
    public const string TweakId = "sys.nvme";
    public const uint DesiredNoppme = 0;
    public const uint DesiredIdleTimeout = 0;

    public NvmePowerTweak()
        : base(TweakId, TweakCategory.System, RiskLevel.Safe, PresetLevel.CustomOnly, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (!profile.Disks.Any(d => d.MediaType == DiskMediaType.Nvme))
        {
            return No("Không phát hiện ổ đĩa NVMe — giữ nguyên thiết lập nguồn ổ cứng.");
        }

        if (profile.OnBattery)
        {
            return No("Đang chạy pin — giữ nguyên chế độ tiết kiệm điện NVMe.");
        }

        return Ok();
    }

    public override TweakState GetCurrentState(TweakContext context)
    {
        var power = context.Services.Power;
        var active = power.GetActiveScheme();
        if (active is null)
        {
            return new TweakState(false, "Không đọc được Power Plan");
        }

        var noppme = power.ReadAcValueIndex(active.Value, PowerGuids.SubDisk, PowerGuids.NvmeNoppme);
        var idle = power.ReadAcValueIndex(active.Value, PowerGuids.SubDisk, PowerGuids.NvmeIdleTimeout);
        if (noppme is null && idle is null)
        {
            return new TweakState(true, "Plan hiện tại không khai báo tham số nguồn NVMe");
        }

        var ok = (noppme is null || noppme == DesiredNoppme) && (idle is null || idle == DesiredIdleTimeout);
        return new TweakState(ok, $"NVMe NOPPME: {(noppme?.ToString(CultureInfo.InvariantCulture) ?? "—")} · Idle Timeout: {(idle is null ? "—" : $"{idle.Value} ms")}");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var power = context.Services.Power;
        var active = power.GetActiveScheme();
        if (active is not null)
        {
            CaptureAcPowerValue(context, snapshot, active.Value, PowerGuids.SubDisk, PowerGuids.NvmeNoppme);
            CaptureAcPowerValue(context, snapshot, active.Value, PowerGuids.SubDisk, PowerGuids.NvmeIdleTimeout);
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var power = context.Services.Power;
        var active = power.GetActiveScheme();
        if (active is null)
        {
            return Result(TweakOutcome.Failed, "Không đọc được Power Plan đang dùng.");
        }

        var noppme = GetCapturedAcPowerValue(context, active.Value, PowerGuids.SubDisk, PowerGuids.NvmeNoppme);
        var idle = GetCapturedAcPowerValue(context, active.Value, PowerGuids.SubDisk, PowerGuids.NvmeIdleTimeout);
        if (noppme is null && idle is null)
        {
            return Result(TweakOutcome.Skipped, "Plan hiện tại không hỗ trợ tham số NVMe NOPPME / Idle Timeout.");
        }

        var changes = new List<PlannedChange>();
        var needNoppme = noppme is not null && noppme != DesiredNoppme;
        var needIdle = idle is not null && idle != DesiredIdleTimeout;

        if (needNoppme)
        {
            changes.Add(new PlannedChange("Power Plan › NVMe NOPPME (AC)", noppme!.Value.ToString(CultureInfo.InvariantCulture), "0 (Tắt)"));
        }

        if (needIdle)
        {
            changes.Add(new PlannedChange("Power Plan › Primary NVMe Idle Timeout (AC)", $"{idle!.Value} ms", "0 ms"));
        }

        if (changes.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, "Thiết lập nguồn NVMe (AC) đã tối ưu.");
        }

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, "Sẽ tắt tiết kiệm điện NVMe trên chế độ AC.", changes);
        }

        var ok = true;
        if (needNoppme)
        {
            ok &= power.WriteAcValueIndex(active.Value, PowerGuids.SubDisk, PowerGuids.NvmeNoppme, DesiredNoppme);
        }

        if (needIdle)
        {
            ok &= power.WriteAcValueIndex(active.Value, PowerGuids.SubDisk, PowerGuids.NvmeIdleTimeout, DesiredIdleTimeout);
        }

        return ok
            ? Result(TweakOutcome.Applied, "Đã tối ưu độ trễ nguồn NVMe (AC).", changes)
            : Result(TweakOutcome.Failed, "powrprof không ghi được một phần thiết lập NVMe.", changes);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot) =>
        RevertAcPowerValues(
            context,
            snapshot,
            PowerGuids.SubDisk,
            (PowerGuids.NvmeNoppme, "Noppme"),
            (PowerGuids.NvmeIdleTimeout, "IdleTimeout"));

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

/// <summary>
/// Disables Windows telemetry/diagnostic Scheduled Tasks that randomly spike CPU and disk I/O mid-game
/// (Compatibility Appraiser, CEIP Consolidator, UsbCeip, DiskDiagnostic). Snapshots prior state per task.
/// </summary>
public sealed class ScheduledTasksTweak : TweakBase
{
    public const string TweakId = "sys.tasks";

    public static readonly IReadOnlyList<string> TargetTasks = new[]
    {
        @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
        @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
        @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
        @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
    };

    public ScheduledTasksTweak()
        : base(TweakId, TweakCategory.System, RiskLevel.Safe, PresetLevel.CustomOnly, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    public override TweakState GetCurrentState(TweakContext context)
    {
        var scheduler = context.Services.ScheduledTasks;
        var existing = 0;
        var enabled = 0;
        foreach (var task in TargetTasks)
        {
            var state = scheduler.IsEnabled(task);
            if (state is null)
            {
                continue;
            }

            existing++;
            if (state.Value)
            {
                enabled++;
            }
        }

        if (existing == 0)
        {
            return new TweakState(true, "Không có tác vụ telemetry nền nào cần tắt");
        }

        return enabled == 0
            ? new TweakState(true, $"Đã tắt {existing}/{existing} tác vụ nền telemetry")
            : new TweakState(false, $"{enabled}/{existing} tác vụ nền telemetry đang bật");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var scheduler = context.Services.ScheduledTasks;
        foreach (var task in TargetTasks)
        {
            var state = scheduler.IsEnabled(task);
            if (state is not null)
            {
                snapshot.Data[task] = state.Value ? "true" : "false";
            }
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var scheduler = context.Services.ScheduledTasks;
        var existing = 0;
        var pending = new List<string>();
        var changes = new List<PlannedChange>();

        foreach (var task in TargetTasks)
        {
            var state = scheduler.IsEnabled(task);
            if (state is null)
            {
                continue;
            }

            existing++;
            if (!state.Value)
            {
                continue;
            }

            pending.Add(task);
            changes.Add(new PlannedChange($"Scheduled Task › {Path.GetFileName(task)}", "Bật", "Tắt"));
        }

        if (existing == 0)
        {
            return Result(TweakOutcome.Skipped, "Không tìm thấy các tác vụ telemetry nền trên máy này.");
        }

        if (pending.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, "Tất cả tác vụ telemetry nền đã tắt sẵn.");
        }

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, $"Sẽ tắt {pending.Count} tác vụ nền telemetry.", changes);
        }

        var ok = true;
        foreach (var task in pending)
        {
            ok &= scheduler.SetEnabled(task, false);
        }

        return ok
            ? Result(TweakOutcome.Applied, $"Đã tắt {pending.Count} tác vụ nền telemetry.", changes)
            : Result(TweakOutcome.Failed, "Không tắt được một phần Scheduled Tasks.", changes);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var scheduler = context.Services.ScheduledTasks;
        var ok = true;
        foreach (var (task, value) in snapshot.Data)
        {
            if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
            {
                ok &= scheduler.SetEnabled(task, true);
            }
        }

        return ok
            ? Reverted("Đã bật lại các tác vụ nền gốc.")
            : Result(TweakOutcome.Failed, "Không bật lại được toàn bộ Scheduled Tasks gốc.");
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

/// <summary>
/// Adds Windows Defender real-time scan folder exclusions for user-configured game directories and
/// existing GPU shader cache folders (keeping Defender active globally). Revert removes only paths
/// newly added by this tweak.
/// </summary>
public sealed class DefenderGameExclusionTweak : TweakBase
{
    public const string TweakId = "sys.defender.exclusions";

    public DefenderGameExclusionTweak()
        : base(TweakId, TweakCategory.System, RiskLevel.Advanced, PresetLevel.CustomOnly, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    private static string? TryNormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(path.Trim().Trim('"')).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return null;
        }
    }

    private static readonly Guid FolderIdDownloads = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>
    /// Internal test hook overriding known-folder Downloads resolution without mutating OS settings.
    /// </summary>
    internal static Func<string?>? DownloadsFolderResolver { get; set; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    private static string? GetDownloadsFolderPath()
    {
        if (DownloadsFolderResolver is { } resolver)
        {
            return resolver();
        }

        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var pathPtr = IntPtr.Zero;
        try
        {
            var folderId = FolderIdDownloads;
            var hr = SHGetKnownFolderPath(ref folderId, 0, IntPtr.Zero, out pathPtr);
            return hr == 0 && pathPtr != IntPtr.Zero
                ? Marshal.PtrToStringUni(pathPtr)
                : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (pathPtr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(pathPtr);
            }
        }
    }

    private static IReadOnlyList<string> BuildBlockedExactRoots()
    {
        var roots = new List<string>();
        void Add(string? p)
        {
            var n = TryNormalizePath(p);
            if (!string.IsNullOrEmpty(n))
            {
                roots.Add(n);
            }
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Add(Path.GetTempPath());

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Add(userProfile);

        var downloads = GetDownloadsFolderPath();
        if (!string.IsNullOrWhiteSpace(downloads))
        {
            Add(downloads);
        }
        else if (!string.IsNullOrWhiteSpace(userProfile))
        {
            Add(Path.Combine(userProfile, "Downloads"));
        }

        return roots;
    }

    public static bool IsSafeExclusionFolder(string? folder)
    {
        var full = TryNormalizePath(folder);
        if (string.IsNullOrEmpty(full) || full.Length < 6)
        {
            return false;
        }

        var root = TryNormalizePath(Path.GetPathRoot(full));
        if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Block %SystemRoot% and EVERY subfolder inside it (including System32, SysWOW64, etc.).
        var winDir = TryNormalizePath(Environment.GetEnvironmentVariable("SystemRoot"));
        if (!string.IsNullOrEmpty(winDir)
            && (string.Equals(full, winDir, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(winDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // Block sensitive roots (%ProgramFiles%, %ProgramFiles(x86)%, %ProgramData%, %USERPROFILE%,
        // Desktop/Downloads/Documents, %TEMP%, %LOCALAPPDATA% root, %APPDATA% root).
        foreach (var blocked in BuildBlockedExactRoots())
        {
            if (string.Equals(full, blocked, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    internal static IReadOnlyList<string> ResolveTargetFolders(TweakContext context)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var exe in context.Options.GameExecutablePaths)
        {
            if (string.IsNullOrWhiteSpace(exe))
            {
                continue;
            }

            var cleaned = exe.Trim().Trim('"');
            var dir = Path.GetDirectoryName(cleaned);
            var normalizedDir = TryNormalizePath(dir);
            if (!string.IsNullOrEmpty(normalizedDir) && IsSafeExclusionFolder(normalizedDir) && seen.Add(normalizedDir))
            {
                list.Add(normalizedDir);
            }
        }

        var allowedShaderRoots = (context.Options.ShaderRootsOverride ?? ShaderCacheTweak.DefaultRoots())
            .Select(TryNormalizePath)
            .Where(p => !string.IsNullOrEmpty(p))
            .ToList();

        foreach (var root in allowedShaderRoots)
        {
            if (IsSafeExclusionFolder(root) && Directory.Exists(root!) && seen.Add(root!))
            {
                list.Add(root!);
            }
        }

        return list;
    }

    public override TweakState GetCurrentState(TweakContext context)
    {
        var folders = ResolveTargetFolders(context);
        if (folders.Count == 0)
        {
            return new TweakState(false, "Chưa có thư mục game hoặc shader cache để thêm ngoại lệ Defender");
        }

        var rawExclusions = context.Services.SystemCommands.GetDefenderExclusions();
        if (rawExclusions is null)
        {
            return new TweakState(false, "Không đọc được danh sách ngoại lệ Windows Defender (Get-MpPreference thất bại)");
        }

        var existing = new HashSet<string>(
            rawExclusions.Select(TryNormalizePath).Where(p => !string.IsNullOrEmpty(p))!,
            StringComparer.OrdinalIgnoreCase);
        var covered = folders.Count(existing.Contains);
        return covered == folders.Count
            ? new TweakState(true, $"Đã thêm ngoại lệ Defender cho {covered}/{folders.Count} thư mục")
            : new TweakState(false, $"{covered}/{folders.Count} thư mục đã có trong ngoại lệ Defender");
    }

    private static string NormalizeFolderKey(string folder) =>
        TryNormalizePath(folder) ?? folder.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var folders = ResolveTargetFolders(context);
        if (folders.Count == 0)
        {
            return NewSnapshot();
        }

        var rawExclusions = context.Services.SystemCommands.GetDefenderExclusions();
        if (rawExclusions is null)
        {
            // Never treat a Defender read failure as an empty list (would mis-record pre-existing user exclusions).
            return null;
        }

        var snapshot = NewSnapshot();
        var existing = new HashSet<string>(
            rawExclusions.Select(TryNormalizePath).Where(p => !string.IsNullOrEmpty(p))!,
            StringComparer.OrdinalIgnoreCase);
        foreach (var dir in folders)
        {
            var normalized = NormalizeFolderKey(dir);
            if (!existing.Contains(normalized))
            {
                snapshot.Data[$"Dir:{normalized}"] = "1";
            }
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var folders = ResolveTargetFolders(context);
        if (folders.Count == 0)
        {
            return Result(TweakOutcome.Skipped, "Chưa có thư mục game (.exe) hoặc shader cache hợp lệ nào để thêm ngoại lệ Defender.");
        }

        var cmd = context.Services.SystemCommands;
        var rawExclusions = cmd.GetDefenderExclusions();
        if (rawExclusions is null)
        {
            return Result(TweakOutcome.Failed, "Không đọc được danh sách ngoại lệ Windows Defender hiện tại — hủy để tránh ghi đè hoặc mất danh sách gốc.");
        }

        var existing = new HashSet<string>(
            rawExclusions.Select(TryNormalizePath).Where(p => !string.IsNullOrEmpty(p))!,
            StringComparer.OrdinalIgnoreCase);
        var pending = folders.Where(f => !existing.Contains(f)).ToList();
        if (pending.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, "Tất cả thư mục game và shader cache đã nằm trong ngoại lệ Defender.");
        }

        var changes = pending
            .Select(f => new PlannedChange($"Defender Exclusion › {f}", "(chưa loại trừ)", "Ngoại lệ quét"))
            .ToList();

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, $"Sẽ thêm {pending.Count} thư mục vào ngoại lệ Windows Defender.", changes);
        }

        var ok = true;
        foreach (var dir in pending)
        {
            ok &= cmd.AddDefenderExclusion(dir);
        }

        return ok
            ? Result(TweakOutcome.Applied, $"Đã thêm {pending.Count} thư mục vào ngoại lệ Windows Defender.", changes)
            : Result(TweakOutcome.Failed, "Không thêm được một phần ngoại lệ Windows Defender.", changes);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (key, value) in snapshot.Data)
        {
            if (key.StartsWith("Dir:", StringComparison.Ordinal) && value == "1")
            {
                var dir = key[4..];
                if (!string.IsNullOrWhiteSpace(dir) && seen.Add(dir))
                {
                    dirs.Add(dir);
                }
            }
        }

        // Backward-compatible support for legacy single-string "AddedDirs" snapshots.
        if (snapshot.Data.TryGetValue("AddedDirs", out var legacyRaw) && !string.IsNullOrWhiteSpace(legacyRaw))
        {
            foreach (var dir in legacyRaw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (seen.Add(dir))
                {
                    dirs.Add(dir);
                }
            }
        }

        if (dirs.Count == 0)
        {
            return Reverted("Không có ngoại lệ Defender do app thêm để gỡ bỏ.");
        }

        var cmd = context.Services.SystemCommands;
        var ok = true;
        foreach (var dir in dirs)
        {
            ok &= cmd.RemoveDefenderExclusion(dir);
        }

        return ok
            ? Reverted($"Đã gỡ {dirs.Count} ngoại lệ Windows Defender do app thêm (giữ nguyên ngoại lệ cũ của bạn).")
            : Result(TweakOutcome.Failed, "Không gỡ được toàn bộ ngoại lệ Windows Defender.");
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

/// <summary>
/// Disables non-essential telemetry/background services via Win32 SCM (DiagTrack, WerSvc, PcaSvc,
/// DusmSvc, MapsBroker, NvTelemetryContainer; plus SysMain strictly on SSD + >= 16 GB RAM).
/// Never touches anti-cheat, Windows Update, or Xbox services. Full StartType + running state revert.
/// </summary>
public sealed class BloatServicesTweak : TweakBase
{
    public const string TweakId = "sys.services";

    public static readonly IReadOnlyList<string> BaseTargetServices = new[]
    {
        "DiagTrack",
        "WerSvc",
        "PcaSvc",
        "MapsBroker",
        "NvTelemetryContainer",
    };

    public const string SysMainService = "SysMain";

    public BloatServicesTweak()
        : base(TweakId, TweakCategory.System, RiskLevel.Moderate, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    public static IReadOnlyList<string> GetTargetServices(HardwareProfile profile)
    {
        var list = new List<string>(BaseTargetServices);
        if (profile.HasSsd && profile.RamTotalMb >= 16384)
        {
            list.Add(SysMainService);
        }

        return list;
    }

    public override TweakState GetCurrentState(TweakContext context)
    {
        var scm = context.Services.ServiceController;
        var existing = 0;
        var disabled = 0;
        foreach (var name in GetTargetServices(context.Profile))
        {
            var startType = scm.GetStartType(name);
            if (startType is null)
            {
                continue;
            }

            existing++;
            if (startType == WindowsServiceStartType.Disabled)
            {
                disabled++;
            }
        }

        if (existing == 0)
        {
            return new TweakState(false, "Không phát hiện dịch vụ nền mục tiêu nào trên máy");
        }

        return disabled == existing
            ? new TweakState(true, $"Đã tắt {disabled}/{existing} dịch vụ nền không cần thiết")
            : new TweakState(false, $"{disabled}/{existing} dịch vụ nền đã ở trạng thái Disabled");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var scm = context.Services.ServiceController;
        foreach (var name in GetTargetServices(context.Profile))
        {
            var startType = scm.GetStartType(name);
            if (startType is null)
            {
                continue;
            }

            var running = scm.IsRunning(name);
            snapshot.Data[$"S:{name}"] = $"{(uint)startType.Value}|{(running ? "1" : "0")}";
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var scm = context.Services.ServiceController;
        var existing = 0;
        var pending = new List<(string Name, WindowsServiceStartType StartType, bool Running)>();
        var changes = new List<PlannedChange>();

        foreach (var name in GetTargetServices(context.Profile))
        {
            var startType = scm.GetStartType(name);
            if (startType is null)
            {
                continue;
            }

            existing++;
            var running = scm.IsRunning(name);
            if (startType == WindowsServiceStartType.Disabled && !running)
            {
                continue;
            }

            pending.Add((name, startType.Value, running));
            changes.Add(new PlannedChange(
                $"Service › {name}",
                $"{startType.Value}{(running ? " (Đang chạy)" : string.Empty)}",
                "Disabled (Dừng)"));
        }

        if (existing == 0)
        {
            return Result(TweakOutcome.Skipped, "Không tìm thấy dịch vụ nền mục tiêu nào trên máy này.");
        }

        if (pending.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, "Tất cả dịch vụ nền mục tiêu đã tắt sẵn.");
        }

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, $"Sẽ tắt {pending.Count} dịch vụ nền không cần thiết.", changes);
        }

        var ok = true;
        foreach (var (name, startType, running) in pending)
        {
            if (startType != WindowsServiceStartType.Disabled)
            {
                ok &= scm.SetStartType(name, WindowsServiceStartType.Disabled);
            }

            if (running)
            {
                scm.Stop(name);
            }
        }

        return ok
            ? Result(TweakOutcome.Applied, $"Đã chuyển {pending.Count} dịch vụ nền sang Disabled.", changes)
            : Result(TweakOutcome.Failed, "Không đổi được cấu hình một phần dịch vụ nền.", changes);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var scm = context.Services.ServiceController;
        var ok = true;
        foreach (var (key, raw) in snapshot.Data)
        {
            if (!key.StartsWith("S:", StringComparison.Ordinal))
            {
                continue;
            }

            var name = key[2..];
            var parts = raw.Split('|');
            if (parts.Length < 2
                || !uint.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var stValue)
                || !Enum.IsDefined(typeof(WindowsServiceStartType), stValue))
            {
                continue;
            }

            var origStart = (WindowsServiceStartType)stValue;
            var wasRunning = parts[1] == "1";

            ok &= scm.SetStartType(name, origStart);
            if (wasRunning && !scm.IsRunning(name))
            {
                scm.Start(name);
            }
        }

        return ok
            ? Reverted("Đã khôi phục cấu hình và trạng thái chạy gốc cho các dịch vụ nền.")
            : Result(TweakOutcome.Failed, "Không khôi phục được toàn bộ dịch vụ nền gốc.");
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

/// <summary>
/// Disables Control Flow Guard (CFG) per game executable via Windows Exploit Protection
/// (Set-ProcessMitigation -Disable CFG) to fix DX12/UE4/UE5 pipeline compilation stutters without
/// weakening system-wide CFG.
/// </summary>
public sealed class PerGameCfgTweak : TweakBase
{
    public const string TweakId = "sys.cfg.game";

    public PerGameCfgTweak()
        : base(TweakId, TweakCategory.System, RiskLevel.Moderate, PresetLevel.CustomOnly, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    private static IReadOnlyList<string> ResolveExeNames(TweakContext context, bool logSkipped = false)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in context.Options.GameExecutablePaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var name = GameExeFilter.ExtractFileName(raw);
            if (string.IsNullOrWhiteSpace(name) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (GameExeFilter.IsGenericOrNonGameExe(name))
            {
                if (logSkipped)
                {
                    context.Log.Write(new LogEntry(
                        DateTime.Now,
                        LogLevel.Warning,
                        $"Bỏ qua tiến trình không phải game (launcher/installer/app thường): {name}",
                        TweakId));
                }

                continue;
            }

            if (seen.Add(name))
            {
                list.Add(name);
            }
        }

        return list;
    }

    public override TweakState GetCurrentState(TweakContext context)
    {
        var exes = ResolveExeNames(context);
        if (exes.Count == 0)
        {
            return new TweakState(false, "Chưa chọn file game (.exe) hợp lệ nào trong danh sách Game");
        }

        var cmd = context.Services.SystemCommands;
        var disabled = exes.Count(exe => cmd.GetProcessCfgDisabled(exe) == true);
        return disabled == exes.Count
            ? new TweakState(true, $"Đã tắt CFG cho {disabled}/{exes.Count} game")
            : new TweakState(false, $"{disabled}/{exes.Count} game đã tắt CFG");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var cmd = context.Services.SystemCommands;
        foreach (var exe in ResolveExeNames(context))
        {
            var wasDisabled = cmd.GetProcessCfgDisabled(exe) == true;
            snapshot.Data[$"G:{exe}"] = wasDisabled ? "1" : "0";
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var exes = ResolveExeNames(context, logSkipped: true);
        if (exes.Count == 0)
        {
            return Result(TweakOutcome.Skipped, "Chưa chọn file game (.exe) hợp lệ nào trong danh sách Game — bỏ qua tắt CFG.");
        }

        var cmd = context.Services.SystemCommands;
        var pending = new List<string>();
        var changes = new List<PlannedChange>();

        foreach (var exe in exes)
        {
            if (cmd.GetProcessCfgDisabled(exe) == true)
            {
                continue;
            }

            pending.Add(exe);
            changes.Add(new PlannedChange(
                $"Exploit Protection CFG › áp dụng cho mọi tiến trình tên {exe}",
                "Mặc định (Bật)",
                "Tắt (Disable CFG)"));
        }

        if (pending.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, "Tất cả game đã chọn đã tắt CFG.");
        }

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, $"Sẽ tắt CFG riêng cho {pending.Count} file .exe game.", changes);
        }

        var ok = true;
        foreach (var exe in pending)
        {
            ok &= cmd.SetProcessCfgDisabled(exe, true);
        }

        return ok
            ? Result(TweakOutcome.Applied, $"Đã tắt CFG riêng cho {pending.Count} file .exe game.", changes)
            : Result(TweakOutcome.Failed, "Không đặt được ProcessMitigation CFG cho một phần game.", changes);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var cmd = context.Services.SystemCommands;
        var ok = true;
        foreach (var (key, val) in snapshot.Data)
        {
            if (!key.StartsWith("G:", StringComparison.Ordinal))
            {
                continue;
            }

            if (val == "0")
            {
                ok &= cmd.SetProcessCfgDisabled(key[2..], false);
            }
        }

        return ok
            ? Reverted("Đã khôi phục thiết lập Exploit Protection CFG gốc cho các game.")
            : Result(TweakOutcome.Failed, "Không khôi phục được toàn bộ cấu hình CFG theo game.");
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

/// <summary>
/// Opt-in Advanced toggle disabling VBS / Core Isolation (Memory Integrity / HVCI) via BCDEdit
/// vsmlaunchtype = off + DeviceGuard / HVCI registry DWORDs = 0. Carries explicit Anti-Cheat
/// (FACEIT AC / Riot Vanguard) and kernel security warnings; CustomOnly + Advanced.
/// </summary>
public sealed class VbsToggleTweak : TweakBase
{
    public const string TweakId = "sys.vbs.off";
    public const string BcdKey = "vsmlaunchtype";

    public VbsToggleTweak()
        : base(TweakId, TweakCategory.System, RiskLevel.Advanced, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    private static bool IsBcdOff(string? value) =>
        string.Equals(value?.Trim(), "off", StringComparison.OrdinalIgnoreCase);

    private static readonly string[] PolicyManagedValueNames =
    {
        "EnableVirtualizationBasedSecurity",
        "HVCIMATRequired",
        "HypervisorEnforcedCodeIntegrity",
    };

    private static bool IsPolicyManaged(IRegistryAccess reg)
    {
        if (!reg.KeyExists(RegHive.LocalMachine, RegistryPaths.DeviceGuardPolicy))
        {
            return false;
        }

        return PolicyManagedValueNames.Any(name => reg.GetValue(RegHive.LocalMachine, RegistryPaths.DeviceGuardPolicy, name) is not null);
    }

    public static IReadOnlyList<string> DetectBlockingAntiCheats(IWindowsServiceController scm)
    {
        var detected = new List<string>();
        if (scm.Exists("vgc") || scm.Exists("vgk"))
        {
            detected.Add("Riot Vanguard (vgc/vgk)");
        }

        if (scm.Exists("FACEIT"))
        {
            detected.Add("FACEIT AC");
        }

        return detected;
    }

    public override TweakState GetCurrentState(TweakContext context)
    {
        var reg = context.Services.Registry;
        if (IsPolicyManaged(reg))
        {
            return new TweakState(false, "VBS/HVCI đang do chính sách quản lý (Group Policy / MDM)");
        }

        var bcd = context.Services.SystemCommands.ReadBcdValue(BcdKey);
        var vbs = reg.GetValue(RegHive.LocalMachine, RegistryPaths.DeviceGuard, RegistryPaths.DeviceGuardVbsValue)?.AsNumber;
        var hvci = reg.GetValue(RegHive.LocalMachine, RegistryPaths.HvciScenario, RegistryPaths.HvciEnabledValue)?.AsNumber;

        var configuredOff = IsBcdOff(bcd) && vbs == 0 && hvci == 0;
        if (configuredOff)
        {
            if (context.Profile.VbsRunning || context.Profile.HvciRunning)
            {
                return new TweakState(false, "Đã cấu hình tắt VBS/HVCI — chờ khởi động lại hoặc bị khóa bởi chính sách/EFI");
            }

            return new TweakState(true, "VBS/HVCI đã tắt hoàn toàn");
        }

        var parts = new List<string>();
        if (!IsBcdOff(bcd))
        {
            parts.Add($"BCD={bcd ?? "auto"}");
        }

        if (vbs != 0)
        {
            parts.Add($"VBS={vbs?.ToString(CultureInfo.InvariantCulture) ?? "mặc định"}");
        }

        if (hvci != 0)
        {
            parts.Add($"HVCI={hvci?.ToString(CultureInfo.InvariantCulture) ?? "mặc định"}");
        }

        return new TweakState(false, "Chưa tắt hoàn toàn: " + string.Join(", ", parts));
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var bcd = BcdValueHelper.NormalizeYesNo(context.Services.SystemCommands.ReadBcdValue(BcdKey));
        if (!string.IsNullOrWhiteSpace(bcd))
        {
            snapshot.Data["BcdVsmLaunchType"] = bcd;
        }

        var reg = context.Services.Registry;
        snapshot.Registry.Add(RegistrySnapshotHelper.Capture(reg, RegHive.LocalMachine, RegistryPaths.DeviceGuard, RegistryPaths.DeviceGuardVbsValue));
        snapshot.Registry.Add(RegistrySnapshotHelper.Capture(reg, RegHive.LocalMachine, RegistryPaths.HvciScenario, RegistryPaths.HvciEnabledValue));
        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var reg = context.Services.Registry;
        if (IsPolicyManaged(reg))
        {
            return Result(TweakOutcome.Skipped, "VBS/HVCI đang do chính sách quản lý (Group Policy / MDM) — bỏ qua không ghi.");
        }

        var antiCheats = DetectBlockingAntiCheats(context.Services.ServiceController);
        if (antiCheats.Count > 0 && !context.Options.ForceVbsWithAntiCheat)
        {
            return Result(
                TweakOutcome.Skipped,
                $"Phát hiện {string.Join(", ", antiCheats)} — tắt VBS/HVCI có thể chặn game hoặc báo VAN: RESTRICTION. Cần xác nhận bổ sung trước khi áp dụng.");
        }

        var cmd = context.Services.SystemCommands;
        var bcd = cmd.ReadBcdValue(BcdKey);
        var vbs = reg.GetValue(RegHive.LocalMachine, RegistryPaths.DeviceGuard, RegistryPaths.DeviceGuardVbsValue);
        var hvci = reg.GetValue(RegHive.LocalMachine, RegistryPaths.HvciScenario, RegistryPaths.HvciEnabledValue);

        var needBcd = !IsBcdOff(bcd);
        var needVbs = vbs?.AsNumber != 0;
        var needHvci = hvci?.AsNumber != 0;

        var changes = new List<PlannedChange>();
        if (needBcd)
        {
            changes.Add(new PlannedChange($"BCDEdit › {BcdKey}", bcd ?? "(mặc định / auto)", "off"));
        }

        if (needVbs)
        {
            changes.Add(new PlannedChange($@"HKLM\{RegistryPaths.DeviceGuard}\{RegistryPaths.DeviceGuardVbsValue}", RegistryValueComparer.Format(vbs), "0"));
        }

        if (needHvci)
        {
            changes.Add(new PlannedChange($@"HKLM\{RegistryPaths.HvciScenario}\{RegistryPaths.HvciEnabledValue}", RegistryValueComparer.Format(hvci), "0"));
        }

        if (changes.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, "VBS / HVCI đã được cấu hình tắt sẵn.");
        }

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, $"Sẽ cấu hình tắt VBS / Core Isolation ({changes.Count} mục, cần khởi động lại).", changes);
        }

        if (needBcd)
        {
            if (!TrySuspendBitLockerIfNeeded(context, out var bitLockerError))
            {
                return Result(TweakOutcome.Failed, bitLockerError!, changes);
            }

            if (!cmd.SetBcdValue(BcdKey, "off"))
            {
                return Result(TweakOutcome.Failed, "Không đặt được BCDEdit vsmlaunchtype = off — chưa thay đổi Registry.", changes);
            }
        }

        try
        {
            if (needVbs)
            {
                reg.SetValue(RegHive.LocalMachine, RegistryPaths.DeviceGuard, RegistryPaths.DeviceGuardVbsValue, RegValue.DWord(0));
            }

            if (needHvci)
            {
                reg.SetValue(RegHive.LocalMachine, RegistryPaths.HvciScenario, RegistryPaths.HvciEnabledValue, RegValue.DWord(0));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            return Result(TweakOutcome.Failed, $"Không ghi được Registry DeviceGuard/HVCI: {ex.Message}", changes);
        }

        var vbsReadBack = reg.GetValue(RegHive.LocalMachine, RegistryPaths.DeviceGuard, RegistryPaths.DeviceGuardVbsValue)?.AsNumber;
        var hvciReadBack = reg.GetValue(RegHive.LocalMachine, RegistryPaths.HvciScenario, RegistryPaths.HvciEnabledValue)?.AsNumber;
        if (vbsReadBack != 0 || hvciReadBack != 0)
        {
            return Result(TweakOutcome.Failed, "Ghi Registry DeviceGuard/HVCI chưa xác nhận được giá trị 0.", changes);
        }

        return Result(TweakOutcome.Applied, "Đã cấu hình tắt VBS / HVCI (cần khởi động lại; nếu máy khóa EFI hãy tắt thêm trong Windows Security).", changes);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        if (!TrySuspendBitLockerIfNeeded(context, out var bitLockerError))
        {
            return Result(TweakOutcome.Failed, bitLockerError!);
        }

        var reg = context.Services.Registry;
        for (var i = snapshot.Registry.Count - 1; i >= 0; i--)
        {
            RegistrySnapshotHelper.Restore(reg, snapshot.Registry[i]);
        }

        var cmd = context.Services.SystemCommands;
        var normalizedPrev = snapshot.Data.TryGetValue("BcdVsmLaunchType", out var prev)
            ? BcdValueHelper.NormalizeYesNo(prev)
            : null;
        bool bcdOk;
        if (!string.IsNullOrWhiteSpace(normalizedPrev))
        {
            bcdOk = cmd.SetBcdValue(BcdKey, normalizedPrev);
        }
        else
        {
            bcdOk = cmd.DeleteBcdValue(BcdKey) || cmd.SetBcdValue(BcdKey, "auto");
        }

        return bcdOk
            ? Reverted("Đã khôi phục cấu hình VBS / HVCI gốc (cần khởi động lại).")
            : Result(TweakOutcome.Failed, "Đã khôi phục Registry nhưng không đặt lại được BCDEdit vsmlaunchtype.");
    }

    public override bool Verify(TweakContext context)
    {
        var reg = context.Services.Registry;
        if (IsPolicyManaged(reg))
        {
            return false;
        }

        var bcd = context.Services.SystemCommands.ReadBcdValue(BcdKey);
        var vbs = reg.GetValue(RegHive.LocalMachine, RegistryPaths.DeviceGuard, RegistryPaths.DeviceGuardVbsValue)?.AsNumber;
        var hvci = reg.GetValue(RegHive.LocalMachine, RegistryPaths.HvciScenario, RegistryPaths.HvciEnabledValue)?.AsNumber;
        return IsBcdOff(bcd) && vbs == 0 && hvci == 0;
    }

    private bool TrySuspendBitLockerIfNeeded(TweakContext context, out string? error)
    {
        error = null;
        var cmd = context.Services.SystemCommands;
        var status = cmd.IsSystemDriveBitLockerProtected();
        if (status == false)
        {
            return true;
        }

        if (status is null)
        {
            context.Log.Write(new LogEntry(
                DateTime.Now,
                LogLevel.Warning,
                "Không xác định được trạng thái BitLocker — thử tạm dừng BitLocker cho 1 lần khởi động lại trước khi ghi BCD...",
                Id));
            if (!cmd.SuspendSystemDriveBitLocker(1))
            {
                error = "Không xác định được trạng thái BitLocker — hủy ghi BCD";
                return false;
            }

            return true;
        }

        context.Log.Write(new LogEntry(
            DateTime.Now,
            LogLevel.Info,
            "Đang tạm dừng BitLocker trên ổ hệ điều hành cho 1 lần khởi động lại trước khi ghi BCD...",
            Id));
        if (!cmd.SuspendSystemDriveBitLocker(1))
        {
            error = "Ổ hệ điều hành đang bật BitLocker nhưng không tạm dừng được cho 1 lần khởi động lại — hủy ghi BCD để tránh yêu cầu Recovery Key.";
            return false;
        }

        return true;
    }
}

/// <summary>
/// OS-agnostic executable filename helper &amp; filter skipping generic launchers, installers,
/// and non-game applications for per-exe tweaks (H3: sys.cfg.game &amp; gpu.nvdrs.rbar).
/// </summary>
internal static class GameExeFilter
{
    public static string ExtractFileName(string path)
    {
        var trimmed = path.Trim().Trim('"');
        var lastSep = trimmed.LastIndexOfAny(new[] { '\\', '/' });
        return lastSep >= 0 ? trimmed[(lastSep + 1)..] : trimmed;
    }

    public static bool IsGenericOrNonGameExe(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return true;
        }

        var name = ExtractFileName(fileName);
        if (string.Equals(name, "launcher.exe", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("setup", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("update", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("unins", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ProcessBoostRules.IsKnownNonGameApp(name) || ProcessBoostRules.IsProtectedProcess(name);
    }
}

/// <summary>
/// Platform-neutral localized BCD Yes/No normalizer matching <c>WindowsSystemCommandService.NormalizeBcdYesNo</c>
/// so tweak classes stay CA1416-clean on platform-neutral <c>net8.0</c>.
/// </summary>
internal static class BcdValueHelper
{
    private static readonly HashSet<string> Affirmative = new(StringComparer.OrdinalIgnoreCase)
    {
        "yes", "true", "1", "có", "ja", "oui", "sí", "si", "sim", "да", "はい", "是",
    };

    private static readonly HashSet<string> Negative = new(StringComparer.OrdinalIgnoreCase)
    {
        "no", "false", "0", "không", "nein", "non", "não", "nao", "нет", "いいえ", "否",
    };

    public static string? NormalizeYesNo(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (Affirmative.Contains(trimmed))
        {
            return "yes";
        }

        if (Negative.Contains(trimmed))
        {
            return "no";
        }

        return trimmed.ToLowerInvariant();
    }

    public static bool IsAffirmative(string? raw) => NormalizeYesNo(raw) == "yes";
}
