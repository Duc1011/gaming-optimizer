using GameOptimizer.Core.Contracts;

namespace GameOptimizer.Core.Models;

/// <summary>One concrete change (shown in Dry-Run and written to the log).</summary>
public sealed record PlannedChange(string Target, string? OldValue, string? NewValue)
{
    public override string ToString() => $"{Target}: {OldValue ?? "∅"} → {NewValue ?? "∅"}";
}

/// <param name="IsOptimal">True when the system already matches the tweak target.</param>
/// <param name="Summary">Short human readable state.</param>
public sealed record TweakState(bool IsOptimal, string Summary, bool IsStateless = false);

public sealed class TweakResult
{
    public TweakResult(
        string tweakId,
        TweakOutcome outcome,
        string message,
        IReadOnlyList<PlannedChange>? changes = null,
        bool rebootRequired = false)
    {
        TweakId = tweakId;
        Outcome = outcome;
        Message = message;
        Changes = changes ?? Array.Empty<PlannedChange>();
        RebootRequired = rebootRequired;
    }

    public string TweakId { get; }

    public TweakOutcome Outcome { get; }

    public string Message { get; }

    public IReadOnlyList<PlannedChange> Changes { get; }

    public bool RebootRequired { get; }

    /// <summary>Result of <see cref="ITweak.Verify"/> after a real apply (null when not verified).</summary>
    public bool? Verified { get; set; }
}

/// <summary>A tweak as seen by the current preset + hardware.</summary>
public sealed record TweakPlanItem(
    ITweak Tweak,
    bool Supported,
    string Reason,
    bool InPreset,
    bool Selected);

public sealed record RunProgress(int Index, int Total, string Text);

public sealed class RunReport
{
    public bool DryRun { get; init; }

    public bool IsRestore { get; init; }

    public bool Cancelled { get; set; }

    public List<TweakResult> Results { get; } = new();

    public int Count(TweakOutcome outcome) => Results.Count(r => r.Outcome == outcome);

    public bool RebootRequired => Results.Any(r => r.RebootRequired);

    public int ChangeCount => Results.Sum(r => r.Changes.Count);
}
