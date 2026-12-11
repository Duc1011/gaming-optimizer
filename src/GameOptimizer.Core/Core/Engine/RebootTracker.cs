using GameOptimizer.Core.Safety;

namespace GameOptimizer.Core.Engine;

public enum RebootStatus
{
    /// <summary>Nothing is waiting for a reboot.</summary>
    None,

    /// <summary>Changes are waiting for a reboot that has not happened yet.</summary>
    Pending,

    /// <summary>The PC rebooted after the changes: everything is now fully in effect (shown during this boot session).</summary>
    Completed,
}

/// <summary>
/// Detects whether the PC rebooted since changes that need a reboot were applied.
/// Boot time = UtcNow − TickCount64. Note: "Shut down" with Fast Startup does not reset the tick count, and it also
/// does not apply reboot-only settings — so only a real Restart clears the pending flag, which is the correct behavior.
/// </summary>
public static class RebootTracker
{
    /// <summary>Tolerance when comparing boot times computed in different app launches (clock sync drift).</summary>
    public static readonly TimeSpan SameBootTolerance = TimeSpan.FromMinutes(2);

    public static DateTime CurrentBootTimeUtc(DateTime? nowUtc = null, long? tickCount64Ms = null) =>
        (nowUtc ?? DateTime.UtcNow) - TimeSpan.FromMilliseconds(tickCount64Ms ?? Environment.TickCount64);

    public static bool HasRebootedSince(DateTime pendingSinceUtc, DateTime bootTimeUtc) => bootTimeUtc > pendingSinceUtc;

    /// <summary>
    /// Evaluates (and updates) the persisted reboot flags for the current boot session.
    /// Returns true in <paramref name="changed"/> when <paramref name="state"/> was modified and should be saved.
    /// </summary>
    public static RebootStatus Evaluate(AppState state, DateTime bootTimeUtc, out bool changed)
    {
        changed = false;
        if (state.PendingRebootSinceUtc is { } pendingSince)
        {
            if (!HasRebootedSince(pendingSince, bootTimeUtc))
            {
                return RebootStatus.Pending;
            }

            state.PendingRebootSinceUtc = null;
            state.PendingRebootTweakIds.Clear();
            state.RebootCompletedBootUtc = bootTimeUtc;
            changed = true;
            return RebootStatus.Completed;
        }

        if (state.RebootCompletedBootUtc is { } completedBoot)
        {
            if ((bootTimeUtc - completedBoot).Duration() <= SameBootTolerance)
            {
                return RebootStatus.Completed;
            }

            // A later boot: the "applied after reboot" notice is no longer news.
            state.RebootCompletedBootUtc = null;
            changed = true;
        }

        return RebootStatus.None;
    }

    /// <summary>Marks tweaks as waiting for a reboot (merges with anything already pending).</summary>
    public static void MarkPending(AppState state, IEnumerable<string> tweakIds, DateTime nowUtc)
    {
        var ids = tweakIds.ToList();
        if (ids.Count == 0)
        {
            return;
        }

        state.PendingRebootSinceUtc = nowUtc;
        state.RebootCompletedBootUtc = null;
        foreach (var id in ids.Where(id => !state.PendingRebootTweakIds.Contains(id, StringComparer.Ordinal)))
        {
            state.PendingRebootTweakIds.Add(id);
        }
    }
}
