using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Contracts;

/// <summary>
/// Mandatory contract for every optimization (AI.md §3.3).
/// Tweaks are stateless objects: everything they need (system services, hardware profile, preset,
/// options, log) arrives through <see cref="TweakContext"/>. That keeps them unit-testable with fakes
/// and lets the orchestrator hand them read-only services during a Dry-Run.
/// </summary>
public interface ITweak
{
    string Id { get; }

    string Name { get; }

    string Description { get; }

    string TechnicalDetail { get; }

    TweakCategory Category { get; }

    RiskLevel RiskLevel { get; }

    /// <summary>Static minimum preset. See <see cref="GetMinPreset"/> for the hardware-aware value.</summary>
    PresetLevel MinPreset { get; }

    bool RequiresReboot { get; }

    /// <summary>One-shot actions (flush/purge/clean) that have nothing to revert (AI.md §2.2).</summary>
    bool IsStateless { get; }

    /// <summary>Hardware-aware minimum preset (e.g. laptops get some tweaks only in Esports).</summary>
    PresetLevel GetMinPreset(HardwareProfile profile);

    (bool Supported, string Reason) IsSupported(HardwareProfile profile);

    TweakState GetCurrentState(TweakContext context);

    /// <summary>Captures the exact original state. Returns null for stateless tweaks.</summary>
    TweakSnapshot? CaptureSnapshot(TweakContext context);

    TweakResult Apply(TweakContext context, bool dryRun);

    TweakResult Revert(TweakContext context, TweakSnapshot snapshot);

    bool Verify(TweakContext context);
}
