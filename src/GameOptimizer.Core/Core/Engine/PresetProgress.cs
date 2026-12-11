using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Engine;

/// <summary>
/// Single source of truth for "X/Y optimized" of the preset currently selected, used by the status chip,
/// the Before/After table and the tweak list header, so they can never disagree.
/// <list type="bullet">
/// <item><c>Total</c> = configuration items of the preset (selected + supported, stateless cleanup tasks excluded).</item>
/// <item><c>Optimized</c> = items whose current state already matches the target.</item>
/// <item><c>Pending</c> = items that still need to run (Total − Optimized).</item>
/// <item><c>PendingNeedingReboot</c> = pending items that will need a reboot once applied.</item>
/// <item><c>AwaitingReboot</c> = applied items still waiting for a reboot to take full effect.</item>
/// </list>
/// </summary>
/// <param name="PendingUndo">Tweaks of another preset still applied that this preset must revert (e.g. High Performance
/// plan while "Siêu mát" is selected).</param>
public sealed record PresetProgress(int Total, int Optimized, int PendingNeedingReboot, int AwaitingReboot, int CleanupTasks, int PendingUndo = 0)
{
    public static readonly PresetProgress Empty = new(0, 0, 0, 0, 0);

    public int Pending => Math.Max(0, Total - Optimized);

    public bool IsComplete => Total > 0 && Pending == 0 && PendingUndo == 0;

    public static PresetProgress Compute(
        IEnumerable<TweakPlanItem> plan,
        Func<string, bool> isOptimal,
        Func<string, bool>? isAwaitingReboot = null,
        int pendingUndo = 0)
    {
        int total = 0, optimized = 0, pendingReboot = 0, awaiting = 0, cleanup = 0;
        foreach (var item in plan.Where(p => p.Selected && p.Supported))
        {
            if (item.Tweak.IsStateless)
            {
                cleanup++;
                continue;
            }

            total++;
            if (isOptimal(item.Tweak.Id))
            {
                optimized++;
                if (item.Tweak.RequiresReboot && isAwaitingReboot?.Invoke(item.Tweak.Id) == true)
                {
                    awaiting++;
                }
            }
            else if (item.Tweak.RequiresReboot)
            {
                pendingReboot++;
            }
        }

        return new PresetProgress(total, optimized, pendingReboot, awaiting, cleanup, pendingUndo);
    }

    /// <summary>Counts against a diagnostic snapshot's per-tweak states (works for any preset's plan).</summary>
    public static PresetProgress FromSnapshot(DiagnosticSnapshot snapshot, IEnumerable<TweakPlanItem> plan, Func<string, bool>? isAwaitingReboot = null) =>
        Compute(plan, id => snapshot.TweakOptimal.TryGetValue(id, out var ok) && ok, isAwaitingReboot);

    /// <summary>Status chip text, e.g. "Đã tối ưu (14/14)" / "Chưa tối ưu (9/10)".</summary>
    public string StatusText => Total == 0
        ? "Sẵn sàng"
        : IsComplete ? $"Đã tối ưu ({Optimized}/{Total})"
        : Pending == 0 && PendingUndo > 0 ? $"Cần hoàn tác {PendingUndo} mục"
        : $"Chưa tối ưu ({Optimized}/{Total})";

    /// <summary>"ok" | "warn" | "idle" for the status pill color.</summary>
    public string StatusKind => Total == 0 ? "idle" : IsComplete ? "ok" : "warn";

    /// <summary>Tweak list header, e.g. "Tất cả 14 mục đã tối ưu · 0 mục cần chạy".</summary>
    public string Summary
    {
        get
        {
            if (Total == 0)
            {
                return CleanupTasks > 0 ? $"{CleanupTasks} tác vụ dọn dẹp" : "Không có mục nào trong preset này";
            }

            var text = IsComplete
                ? $"Tất cả {Total} mục đã tối ưu · 0 mục cần chạy"
                : $"{Optimized}/{Total} đã tối ưu · {Pending} mục cần chạy";

            if (PendingUndo > 0)
            {
                text += $" · {PendingUndo} mục của chế độ khác cần hoàn tác";
            }

            if (!IsComplete && PendingNeedingReboot > 0)
            {
                text += $" ({PendingNeedingReboot} cần khởi động lại sau khi áp dụng)";
            }

            if (AwaitingReboot > 0)
            {
                text += $" · {AwaitingReboot} chờ khởi động lại";
            }

            return text;
        }
    }
}
