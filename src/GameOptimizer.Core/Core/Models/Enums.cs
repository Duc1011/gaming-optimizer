namespace GameOptimizer.Core.Models;

/// <summary>Functional group a tweak belongs to (drives UI grouping).</summary>
public enum TweakCategory
{
    Cpu,
    Gpu,
    Memory,
    Network,
    System,
}

/// <summary>How invasive a tweak is. Advanced tweaks are never part of the 1-click presets.</summary>
public enum RiskLevel
{
    Safe,
    Moderate,
    Advanced,
}

/// <summary>Lowest preset that includes a tweak by default (AI.md §3.3 "MinPreset").</summary>
public enum PresetLevel
{
    Balanced = 0,
    Competitive = 1,
    CustomOnly = 2,
}

/// <summary>Preset the user picked in the UI.</summary>
public enum UserPreset
{
    Balanced,
    Competitive,
    Custom,

    /// <summary>"Siêu mát": coolest/quietest — safe Balanced items, CPU boost off, heat-adding tweaks undone.</summary>
    Cool,
}

public enum TweakOutcome
{
    /// <summary>System was changed.</summary>
    Applied,
    /// <summary>Nothing to do, the system already matches the target.</summary>
    AlreadyOptimal,
    /// <summary>Dry-run: the change would be made.</summary>
    WouldApply,
    /// <summary>Not applicable on this machine / configuration.</summary>
    Skipped,
    Failed,
    Reverted,
    /// <summary>A stateless one-shot action (flush, purge, clean) ran.</summary>
    Executed,
}

public enum DnsProvider
{
    Cloudflare,
    Google,
    Automatic,
}

public enum LogLevel
{
    Debug,
    Info,
    Success,
    Warning,
    Error,
}
