using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.Core.Engine;

/// <summary>
/// Runtime Gaming Boost session controller (100% anti-cheat safe, zero DLL injection):
///   - Foreground game priority + EcoQoS + CPU Sets (P-Core / V-Cache CCD pinning) + I/O &amp; Page priority.
///   - Measured background resource-hog throttling (BELOW_NORMAL + EcoQoS + E-Core/secondary CCD + VeryLow I/O &amp; Page priority).
///   - 8-second alt-tab / multi-monitor grace period while the game process stays alive.
///   - Opt-in AC-only 0.5 ms Timer Resolution, threshold-gated Standby List auto-cleaner, and WSearch session pauser.
/// Every change is restored immediately on game exit, grace expiry, toggle off, or <see cref="Stop"/>.
/// </summary>
public sealed class GamingBoostService : IDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MinPurgeInterval = TimeSpan.FromSeconds(30);
    private const double MinBackgroundCoreShare = 0.25;
    private const string SearchServiceName = "WSearch";

    private readonly INativeSystem _native;
    private readonly ILogSink _log;
    private readonly IProcessBoostService? _processBoost;
    private readonly IWindowsServiceController? _serviceController;
    private readonly IAfterburnerController? _afterburner;
    private readonly object _gate = new();

    private CancellationTokenSource? _cts;
    private int? _foregroundGamePid;
    private long? _foregroundGameIdentity;
    private DateTime? _focusLostSinceUtc;
    private DateTime? _lastBackgroundSampleAt;
    private DateTime _lastPurgeUtc = DateTime.MinValue;
    private bool _enableTimerResolution;
    private bool _serviceTransitionInFlight;
    private bool _wSearchStopFailed;
    private bool _afterburnerApplyFailed;
    private bool _enableAfterburnerAutoProfile;
    private string? _afterburnerExePath;
    private int _afterburnerGameProfile = 1;
    private int _afterburnerIdleProfile;
    private Dictionary<int, BackgroundCpuSample> _backgroundSamples = new();
    private ProcessAdjustment? _boostedGame;
    private readonly Dictionary<int, ProcessAdjustment> _throttledHogs = new();
    private HashSet<string> _customGameProcesses = new(StringComparer.OrdinalIgnoreCase);

    private enum ServiceAction { None, Pause, Resume }

    private enum ProfileAction { None, ApplyGame, RestoreIdle }

    private sealed record ProcessAdjustment(
        int Pid,
        string Name,
        long Identity,
        uint? PriorityBefore,
        uint PriorityApplied,
        bool EcoQosChanged,
        bool? EcoQosBefore,
        bool EcoQosApplied,
        bool CpuSetsPinned,
        int? IoPriorityBefore,
        int? IoPriorityApplied,
        int? PagePriorityBefore,
        int? PagePriorityApplied);

    public GamingBoostService(
        INativeSystem native,
        ILogSink log,
        IProcessBoostService? processBoost = null,
        IWindowsServiceController? serviceController = null,
        IAfterburnerController? afterburner = null)
    {
        _native = native;
        _log = log;
        _processBoost = processBoost;
        _serviceController = serviceController;
        _afterburner = afterburner;
    }

    public event EventHandler? StateChanged;

    public bool IsActive { get; private set; }

    public string? ForegroundGameName { get; private set; }

    public string? BoostedGameName => _boostedGame?.Name;

    public int? BoostedGamePid => _boostedGame?.Pid;

    public int ThrottledHogCount => _throttledHogs.Count;

    public bool IsTimerHeld { get; private set; }

    public int PurgeCount { get; private set; }

    public bool IsSearchServicePaused { get; private set; }

    public bool IsGameCpuSetPinned => _boostedGame?.CpuSetsPinned == true;

    /// <summary>Alt-tab / multi-monitor grace period before dropping boost when focus briefly leaves a running game.</summary>
    public TimeSpan FocusLossGracePeriod { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>Raise a normal-priority foreground game to Above Normal on AC.</summary>
    public bool EnableProcessBoost { get; set; }

    /// <summary>Enable background hog throttling (BELOW_NORMAL + EcoQoS ON + VeryLow I/O/Page) while a game is active.</summary>
    public bool EnableBackgroundThrottle { get; set; } = true;

    /// <summary>Pin foreground game to P-Cores / V-Cache CCD and background hogs to E-Cores / secondary CCD when asymmetric CPU detected.</summary>
    public bool EnableCpuSetPinning { get; set; } = true;

    /// <summary>Opt-in AC-only 0.5 ms Timer Resolution while Gaming Boost is active (auto-released on battery &amp; Stop).</summary>
    public bool EnableTimerResolution
    {
        get => _enableTimerResolution;
        set
        {
            var changed = false;
            lock (_gate)
            {
                if (_enableTimerResolution == value)
                {
                    return;
                }

                _enableTimerResolution = value;
                if (IsActive)
                {
                    changed = SyncTimerResolutionLocked();
                }
            }

            if (changed)
            {
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Immediately synchronizes runtime timer resolution state without waiting for the background poll interval.</summary>
    public void RequestImmediateSync()
    {
        var changed = false;
        lock (_gate)
        {
            if (IsActive)
            {
                changed = SyncTimerResolutionLocked();
            }
        }

        if (changed)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Opt-in threshold-gated Standby List auto-cleaner (Free &lt; 1024 MB &amp;&amp; Standby &gt;= 1024 MB, max once / 30s).</summary>
    public bool EnableAutoStandbyPurge { get; set; }

    /// <summary>Opt-in pause of Windows Search (WSearch) during active gameplay, auto-resumed on game exit / Stop.</summary>
    public bool EnableServicePause { get; set; }

    /// <summary>Automatically switch MSI Afterburner profile on foreground game entry and restore on exit / Stop.</summary>
    public bool EnableAfterburnerAutoProfile
    {
        get => _enableAfterburnerAutoProfile;
        set
        {
            lock (_gate)
            {
                _enableAfterburnerAutoProfile = value;
                _afterburnerApplyFailed = false;
            }
        }
    }

    public string? AfterburnerExePath
    {
        get => _afterburnerExePath;
        set
        {
            lock (_gate)
            {
                _afterburnerExePath = value;
                _afterburnerApplyFailed = false;
            }
        }
    }

    public int AfterburnerGameProfile
    {
        get => _afterburnerGameProfile;
        set
        {
            lock (_gate)
            {
                _afterburnerGameProfile = Math.Clamp(value, 1, 5);
                _afterburnerApplyFailed = false;
            }
        }
    }

    public int AfterburnerIdleProfile
    {
        get => _afterburnerIdleProfile;
        set
        {
            lock (_gate)
            {
                _afterburnerIdleProfile = value is >= 1 and <= 5 ? value : 0;
            }
        }
    }

    public int? ActiveAfterburnerProfile { get; private set; }

    /// <summary>Replaces the executable names recognized as games without racing the worker.</summary>
    public void SetCustomGameProcesses(IEnumerable<string> names)
    {
        var replacement = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            _customGameProcesses = replacement;
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (IsActive)
            {
                return;
            }

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _wSearchStopFailed = false;
            _afterburnerApplyFailed = false;
            IsActive = true;
            SyncTimerResolutionLocked();
            _log.Info("Gaming Boost bật. Đang chờ game ở cửa sổ trước.");
            _ = Task.Run(() => LoopAsync(token), token);
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        var resumeSearch = false;
        string? restoreAfterburnerExe = null;
        var restoreAfterburnerProfile = 0;

        lock (_gate)
        {
            if (!IsActive)
            {
                return;
            }

            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;

            ReleaseTimerResolutionLocked();
            RestoreAllProcessesLocked(logRestore: true);
            resumeSearch = IsSearchServicePaused;
            IsSearchServicePaused = false;
            _wSearchStopFailed = false;
            _afterburnerApplyFailed = false;
            if (ActiveAfterburnerProfile is not null)
            {
                ActiveAfterburnerProfile = null;
                if (_afterburnerIdleProfile is >= 1 and <= 5 && !string.IsNullOrWhiteSpace(_afterburnerExePath))
                {
                    restoreAfterburnerExe = _afterburnerExePath;
                    restoreAfterburnerProfile = _afterburnerIdleProfile;
                }
            }

            ClearForegroundGame();
            IsActive = false;
            _log.Info("Gaming Boost tắt.");
        }

        // Run SCM service resume & Afterburner profile restore OUTSIDE _gate so callers never deadlock or stall.
        if (resumeSearch && _serviceController is not null)
        {
            if (_serviceController.Start(SearchServiceName, TimeSpan.FromSeconds(5)))
            {
                _log.Info("Gaming Boost: đã khởi động lại Windows Search (WSearch).");
            }
        }

        if (restoreAfterburnerProfile is >= 1 and <= 5 && !string.IsNullOrWhiteSpace(restoreAfterburnerExe) && _afterburner is not null)
        {
            if (_afterburner.ApplyProfile(restoreAfterburnerExe, restoreAfterburnerProfile, out var abError))
            {
                _log.Info($"Gaming Boost: đã trả MSI Afterburner về Profile {restoreAfterburnerProfile}.");
            }
            else if (!string.IsNullOrWhiteSpace(abError))
            {
                _log.Warn($"Gaming Boost: không trả được MSI Afterburner về Profile {restoreAfterburnerProfile}: {abError}");
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>One sampling iteration, exposed for deterministic testing.</summary>
    public void CheckOnce(DateTime now) => CheckOnce(now, CancellationToken.None);

    private void CheckOnce(DateTime now, CancellationToken cancellationToken)
    {
        var stateChanged = false;
        var serviceAction = ServiceAction.None;
        var profileAction = ProfileAction.None;
        var profileNumber = 0;
        string? profileExe = null;

        lock (_gate)
        {
            if (!IsActive || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            stateChanged |= SyncTimerResolutionLocked();
            stateChanged |= UpdateProcessBoostLocked(now, out serviceAction, out profileAction, out profileNumber, out profileExe);
            stateChanged |= CheckAutoStandbyPurgeLocked(now);
            if (serviceAction != ServiceAction.None)
            {
                _serviceTransitionInFlight = true;
            }
        }

        // Execute WSearch SCM Stop/Start and Afterburner CLI outside _gate so Stop() / UI property toggles never stall.
        if (serviceAction != ServiceAction.None)
        {
            stateChanged |= ExecuteServiceActionOutsideLock(serviceAction);
        }

        if (profileAction != ProfileAction.None)
        {
            stateChanged |= ExecuteProfileActionOutsideLock(profileAction, profileNumber, profileExe);
        }

        if (stateChanged)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool ExecuteServiceActionOutsideLock(ServiceAction action)
    {
        if (_serviceController is null)
        {
            lock (_gate)
            {
                _serviceTransitionInFlight = false;
            }

            return false;
        }

        if (action == ServiceAction.Pause)
        {
            var wasRunning = _serviceController.IsRunning(SearchServiceName);
            var paused = wasRunning && _serviceController.Stop(SearchServiceName, TimeSpan.FromSeconds(5));
            var mustUndo = false;
            lock (_gate)
            {
                _serviceTransitionInFlight = false;
                if (paused)
                {
                    if (!IsActive || !EnableServicePause || _foregroundGamePid is null)
                    {
                        mustUndo = true;
                    }
                    else
                    {
                        IsSearchServicePaused = true;
                        _log.Info("Gaming Boost: đã tạm dừng Windows Search (WSearch) trong phiên chơi.");
                        return true;
                    }
                }
                else if (wasRunning)
                {
                    _wSearchStopFailed = true;
                    _log.Warn("Gaming Boost: không dừng được Windows Search (WSearch) — tạm bỏ qua cho phiên này.");
                }
            }

            if (mustUndo)
            {
                _serviceController.Start(SearchServiceName, TimeSpan.FromSeconds(5));
            }

            return false;
        }

        if (action == ServiceAction.Resume)
        {
            var started = _serviceController.Start(SearchServiceName, TimeSpan.FromSeconds(5));
            lock (_gate)
            {
                _serviceTransitionInFlight = false;
                IsSearchServicePaused = false;
            }

            if (started)
            {
                _log.Info("Gaming Boost: đã khởi động lại Windows Search (WSearch).");
            }

            return true;
        }

        lock (_gate)
        {
            _serviceTransitionInFlight = false;
        }

        return false;
    }

    private bool SyncTimerResolutionLocked()
    {
        var shouldHold = EnableTimerResolution && _native.GetCurrentPowerSource() != PowerSource.Battery;
        if (shouldHold && !IsTimerHeld)
        {
            if (_native.SetTimerResolution(NativeConstants.TimerResolutionHalfMs, true, out var current))
            {
                IsTimerHeld = true;
                _log.Info($"Gaming Boost: đã bật Timer Resolution {current / 10000.0:0.###} ms (AC).");
                return true;
            }

            return false;
        }

        if (!shouldHold && IsTimerHeld)
        {
            ReleaseTimerResolutionLocked();
            return true;
        }

        return false;
    }

    private void ReleaseTimerResolutionLocked()
    {
        if (!IsTimerHeld)
        {
            return;
        }

        _native.SetTimerResolution(NativeConstants.TimerResolutionHalfMs, false, out _);
        IsTimerHeld = false;
    }

    private bool CheckAutoStandbyPurgeLocked(DateTime now)
    {
        // Only purge Standby cache during an active game session (never during normal desktop/browser work).
        if (!EnableAutoStandbyPurge || _foregroundGamePid is null || now - _lastPurgeUtc < MinPurgeInterval)
        {
            return false;
        }

        var mem = _native.GetMemoryStatus();
        if (mem.FreeMb is null || mem.StandbyMb is null || mem.FreeMb >= 1024 || mem.StandbyMb < 1024)
        {
            return false;
        }

        _lastPurgeUtc = now;
        if (_native.PurgeStandbyList(out var error))
        {
            PurgeCount++;
            _log.Info($"Gaming Boost: RAM trống còn {mem.FreeMb} MB → đã tự dọn {mem.StandbyMb} MB Standby.");
            return true;
        }

        _log.Warn($"Gaming Boost: không dọn được Standby ({error}).");
        return false;
    }

    private bool ExecuteProfileActionOutsideLock(ProfileAction action, int profileNumber, string? exe)
    {
        if (action == ProfileAction.None || _afterburner is null || string.IsNullOrWhiteSpace(exe))
        {
            return false;
        }

        if (!_afterburner.ApplyProfile(exe, profileNumber, out var error))
        {
            lock (_gate)
            {
                if (action == ProfileAction.ApplyGame)
                {
                    _afterburnerApplyFailed = true;
                }
            }

            _log.Warn($"Gaming Boost: không đổi được MSI Afterburner Profile {profileNumber}: {error}");
            return false;
        }

        if (action == ProfileAction.ApplyGame)
        {
            string? undoExe = null;
            var undoProfile = 0;
            lock (_gate)
            {
                if (!IsActive || !_enableAfterburnerAutoProfile || _foregroundGamePid is null)
                {
                    if (_afterburnerIdleProfile is >= 1 and <= 5 && !string.IsNullOrWhiteSpace(_afterburnerExePath))
                    {
                        undoExe = _afterburnerExePath;
                        undoProfile = _afterburnerIdleProfile;
                    }
                }
                else
                {
                    ActiveAfterburnerProfile = profileNumber;
                    _log.Info($"Gaming Boost: đã chuyển MSI Afterburner sang Profile {profileNumber}.");
                    return true;
                }
            }

            if (undoProfile is >= 1 and <= 5 && !string.IsNullOrWhiteSpace(undoExe))
            {
                _afterburner.ApplyProfile(undoExe, undoProfile, out _);
            }

            return false;
        }

        _log.Info($"Gaming Boost: đã trả MSI Afterburner về Profile {profileNumber}.");
        return true;
    }

    private bool UpdateProcessBoostLocked(
        DateTime now,
        out ServiceAction serviceAction,
        out ProfileAction profileAction,
        out int profileNumber,
        out string? profileExe)
    {
        serviceAction = ServiceAction.None;
        profileAction = ProfileAction.None;
        profileNumber = 0;
        profileExe = null;
        if (_processBoost is null)
        {
            return false;
        }

        var wantsAnyGameFeature = EnableProcessBoost
            || EnableBackgroundThrottle
            || EnableCpuSetPinning
            || EnableServicePause
            || EnableAutoStandbyPurge
            || _enableAfterburnerAutoProfile;
        var fg = wantsAnyGameFeature ? _processBoost.GetForegroundProcess() : null;
        var fgIsGame = fg is not null && ProcessBoostRules.IsLikelyGame(fg, _customGameProcesses);

        if (!fgIsGame || fg is null)
        {
            if (_foregroundGamePid is null)
            {
                var changedWhileIdle = false;
                if (IsSearchServicePaused && !_serviceTransitionInFlight && _serviceController is not null)
                {
                    serviceAction = ServiceAction.Resume;
                }

                if (ActiveAfterburnerProfile is not null)
                {
                    ActiveAfterburnerProfile = null;
                    changedWhileIdle = true;
                    if (_afterburnerIdleProfile is >= 1 and <= 5 && !string.IsNullOrWhiteSpace(_afterburnerExePath) && _afterburner is not null)
                    {
                        profileAction = ProfileAction.RestoreIdle;
                        profileNumber = _afterburnerIdleProfile;
                        profileExe = _afterburnerExePath;
                    }
                }

                return changedWhileIdle;
            }

            // Keep boost alive briefly during alt-tab / multi-monitor clicks if the game process is still running.
            var gameStillAlive = _foregroundGameIdentity is { } id
                && _processBoost.GetProcessIdentity(_foregroundGamePid.Value) == id;
            if (gameStillAlive && FocusLossGracePeriod > TimeSpan.Zero)
            {
                _focusLostSinceUtc ??= now;
                if (now - _focusLostSinceUtc.Value < FocusLossGracePeriod)
                {
                    return false;
                }
            }

            RestoreAllProcessesLocked(logRestore: false);
            if (IsSearchServicePaused && !_serviceTransitionInFlight && _serviceController is not null)
            {
                serviceAction = ServiceAction.Resume;
            }

            if (ActiveAfterburnerProfile is not null)
            {
                ActiveAfterburnerProfile = null;
                if (_afterburnerIdleProfile is >= 1 and <= 5 && !string.IsNullOrWhiteSpace(_afterburnerExePath) && _afterburner is not null)
                {
                    profileAction = ProfileAction.RestoreIdle;
                    profileNumber = _afterburnerIdleProfile;
                    profileExe = _afterburnerExePath;
                }
            }

            _afterburnerApplyFailed = false;
            ClearForegroundGame();
            return true;
        }

        _focusLostSinceUtc = null;
        var changed = false;
        if (_foregroundGamePid != fg.ProcessId)
        {
            RestoreAllProcessesLocked(logRestore: false);
            ClearForegroundGame();
            _afterburnerApplyFailed = false;
            _foregroundGamePid = fg.ProcessId;
            _foregroundGameIdentity = _processBoost.GetProcessIdentity(fg.ProcessId);
            ForegroundGameName = fg.ProcessName;
            changed = true;
        }

        var onAc = _native.GetCurrentPowerSource() == PowerSource.Ac;
        var topology = EnableCpuSetPinning ? _processBoost.GetCpuSetTopology() : null;
        var useCpuSets = topology is { HasAsymmetry: true };
        var wantsGameAdjustment = (EnableProcessBoost && onAc) || useCpuSets;

        if (_boostedGame is { } prev)
        {
            var identityLost = _processBoost.GetProcessIdentity(prev.Pid) != prev.Identity;
            var priorityTurnedOff = prev.PriorityBefore is not null && !(EnableProcessBoost && onAc);
            var ecoQosTurnedOff = prev.EcoQosChanged && !(EnableProcessBoost && onAc);
            var cpuSetTurnedOff = prev.CpuSetsPinned && !useCpuSets;
            if (identityLost || !wantsGameAdjustment || priorityTurnedOff || ecoQosTurnedOff || cpuSetTurnedOff)
            {
                RestoreBoostedGameLocked();
                changed = true;
            }
        }

        if (wantsGameAdjustment && _boostedGame is null)
        {
            var adjustment = AdjustGameProcess(
                fg.ProcessId,
                fg.ProcessName,
                applyPriorityAndQos: EnableProcessBoost && onAc,
                primaryCpuSets: useCpuSets ? topology!.PrimaryGameCpuSetIds : null);
            if (adjustment is not null)
            {
                _boostedGame = adjustment;
                var detail = adjustment.CpuSetsPinned ? $" + CPU Sets ({topology!.Description})" : string.Empty;
                _log.Success($"Gaming Boost: đã tối ưu tiến trình '{fg.ProcessName}'{detail}.");
                changed = true;
            }
        }

        if (EnableBackgroundThrottle)
        {
            changed |= ThrottleBackgroundHogsLocked(fg.ProcessId, now, useCpuSets ? topology!.SecondaryBackgroundCpuSetIds : null);
        }
        else if (_throttledHogs.Count > 0)
        {
            RestoreBackgroundHogsLocked();
            changed = true;
        }

        if (!EnableBackgroundThrottle)
        {
            _lastBackgroundSampleAt = null;
            _backgroundSamples.Clear();
        }

        if (!_serviceTransitionInFlight && _serviceController is not null)
        {
            if (EnableServicePause && !IsSearchServicePaused && !_wSearchStopFailed)
            {
                serviceAction = ServiceAction.Pause;
            }
            else if (!EnableServicePause && IsSearchServicePaused)
            {
                serviceAction = ServiceAction.Resume;
            }
        }

        var wantAutoProfile = _enableAfterburnerAutoProfile
            && !string.IsNullOrWhiteSpace(_afterburnerExePath)
            && _afterburnerGameProfile is >= 1 and <= 5
            && _afterburner is not null;
        if (wantAutoProfile)
        {
            if (ActiveAfterburnerProfile != _afterburnerGameProfile && !_afterburnerApplyFailed)
            {
                profileAction = ProfileAction.ApplyGame;
                profileNumber = _afterburnerGameProfile;
                profileExe = _afterburnerExePath;
            }
        }
        else if (ActiveAfterburnerProfile is not null)
        {
            ActiveAfterburnerProfile = null;
            changed = true;
            if (_afterburnerIdleProfile is >= 1 and <= 5 && !string.IsNullOrWhiteSpace(_afterburnerExePath) && _afterburner is not null)
            {
                profileAction = ProfileAction.RestoreIdle;
                profileNumber = _afterburnerIdleProfile;
                profileExe = _afterburnerExePath;
            }
        }

        return changed;
    }

    private bool ThrottleBackgroundHogsLocked(int activeGamePid, DateTime now, uint[]? secondaryCpuSets)
    {
        if (_processBoost is null)
        {
            return false;
        }

        var running = _processBoost.SampleBackgroundCpu();
        var elapsed = _lastBackgroundSampleAt is { } last ? now - last : TimeSpan.Zero;
        _lastBackgroundSampleAt = now;
        var previousSamples = _backgroundSamples;
        _backgroundSamples = new Dictionary<int, BackgroundCpuSample>();
        var alivePids = new HashSet<int>();
        var newlyThrottled = 0;

        foreach (var proc in running)
        {
            alivePids.Add(proc.ProcessId);
            if (proc.ProcessId == activeGamePid)
            {
                continue;
            }

            if (_throttledHogs.TryGetValue(proc.ProcessId, out var previous))
            {
                if (_processBoost.GetProcessIdentity(proc.ProcessId) == previous.Identity)
                {
                    continue;
                }

                _throttledHogs.Remove(proc.ProcessId);
            }

            if (!ProcessBoostRules.IsThrottleCandidate(proc.ProcessName) || proc.Identity is not { } identity || proc.CpuTicks is not { } cpuTicks)
            {
                continue;
            }

            _backgroundSamples[proc.ProcessId] = proc;
            if (elapsed < TimeSpan.FromSeconds(1) || elapsed > TimeSpan.FromSeconds(10)
                || !previousSamples.TryGetValue(proc.ProcessId, out var prior) || prior.Identity != identity
                || prior.CpuTicks is not { } priorCpuTicks || cpuTicks - priorCpuTicks < elapsed.Ticks * MinBackgroundCoreShare)
            {
                continue;
            }

            var adjustment = AdjustBackgroundHog(proc.ProcessId, proc.ProcessName, identity, secondaryCpuSets);
            if (adjustment is not null)
            {
                _throttledHogs[proc.ProcessId] = adjustment;
                newlyThrottled++;
            }
        }

        var pruned = false;
        foreach (var pid in _throttledHogs.Keys.Where(pid => !alivePids.Contains(pid)).ToList())
        {
            _throttledHogs.Remove(pid);
            pruned = true;
        }

        if (newlyThrottled > 0)
        {
            _log.Info($"Gaming Boost: phát hiện {newlyThrottled} tiến trình nền dùng CPU và giảm ưu tiên/I/O trong phiên chơi.");
        }

        return newlyThrottled > 0 || pruned;
    }

    private ProcessAdjustment? AdjustGameProcess(int pid, string name, bool applyPriorityAndQos, uint[]? primaryCpuSets)
    {
        if (_processBoost is null || _processBoost.GetProcessIdentity(pid) is not { } identity)
        {
            return null;
        }

        uint? previousPriority = null;
        var priorityChanged = false;
        var ecoQosChanged = false;
        bool? previousEcoQos = null;
        int? ioBefore = null;
        int? ioApplied = null;
        int? pageBefore = null;
        int? pageApplied = null;

        if (applyPriorityAndQos)
        {
            previousPriority = _processBoost.GetPriorityClass(pid);
            priorityChanged = previousPriority == ProcessBoostRules.NormalPriorityClass
                && _processBoost.SetPriorityClass(pid, ProcessBoostRules.AboveNormalPriorityClass, identity);
            ecoQosChanged = _processBoost.TryGetEcoQos(pid, out previousEcoQos)
                && previousEcoQos == true
                && _processBoost.SetEcoQos(pid, false, identity);

            var curIo = _processBoost.GetIoPriority(pid);
            if (curIo is not null && curIo < ProcessBoostRules.IoPriorityNormal
                && _processBoost.SetIoPriority(pid, ProcessBoostRules.IoPriorityNormal, identity))
            {
                ioBefore = curIo;
                ioApplied = ProcessBoostRules.IoPriorityNormal;
            }

            var curPage = _processBoost.GetPagePriority(pid);
            if (curPage is not null && curPage < ProcessBoostRules.PagePriorityNormal
                && _processBoost.SetPagePriority(pid, ProcessBoostRules.PagePriorityNormal, identity))
            {
                pageBefore = curPage;
                pageApplied = ProcessBoostRules.PagePriorityNormal;
            }
        }

        var cpuSetsPinned = primaryCpuSets is { Length: > 0 }
            && _processBoost.SetProcessDefaultCpuSets(pid, primaryCpuSets, identity);

        return priorityChanged || ecoQosChanged || cpuSetsPinned || ioApplied is not null || pageApplied is not null
            ? new ProcessAdjustment(
                pid,
                name,
                identity,
                priorityChanged ? previousPriority : null,
                ProcessBoostRules.AboveNormalPriorityClass,
                ecoQosChanged,
                previousEcoQos,
                false,
                cpuSetsPinned,
                ioBefore,
                ioApplied,
                pageBefore,
                pageApplied)
            : null;
    }

    private ProcessAdjustment? AdjustBackgroundHog(int pid, string name, long sampledIdentity, uint[]? secondaryCpuSets)
    {
        if (_processBoost is null || _processBoost.GetProcessIdentity(pid) is not { } identity || sampledIdentity != identity)
        {
            return null;
        }

        var previousPriority = _processBoost.GetPriorityClass(pid);
        var priorityChanged = previousPriority == ProcessBoostRules.NormalPriorityClass
            && _processBoost.SetPriorityClass(pid, ProcessBoostRules.BelowNormalPriorityClass, identity);

        // Voice apps (Discord, Telegram, Slack) get ONLY BELOW_NORMAL — never EcoQoS, CPU Sets, or low I/O/Page priority.
        if (ProcessBoostRules.IsVoiceApp(name))
        {
            return priorityChanged
                ? new ProcessAdjustment(
                    pid,
                    name,
                    identity,
                    previousPriority,
                    ProcessBoostRules.BelowNormalPriorityClass,
                    EcoQosChanged: false,
                    EcoQosBefore: null,
                    EcoQosApplied: false,
                    CpuSetsPinned: false,
                    IoPriorityBefore: null,
                    IoPriorityApplied: null,
                    PagePriorityBefore: null,
                    PagePriorityApplied: null)
                : null;
        }

        var ecoQosChanged = _processBoost.TryGetEcoQos(pid, out var previousEcoQos)
            && previousEcoQos is null
            && _processBoost.SetEcoQos(pid, true, identity);

        var cpuSetsPinned = secondaryCpuSets is { Length: > 0 }
            && _processBoost.SetProcessDefaultCpuSets(pid, secondaryCpuSets, identity);

        int? ioBefore = null;
        int? ioApplied = null;
        var curIo = _processBoost.GetIoPriority(pid);
        if (curIo is not null && curIo > ProcessBoostRules.IoPriorityVeryLow
            && _processBoost.SetIoPriority(pid, ProcessBoostRules.IoPriorityVeryLow, identity))
        {
            ioBefore = curIo;
            ioApplied = ProcessBoostRules.IoPriorityVeryLow;
        }

        int? pageBefore = null;
        int? pageApplied = null;
        var curPage = _processBoost.GetPagePriority(pid);
        if (curPage is not null && curPage > ProcessBoostRules.PagePriorityVeryLow
            && _processBoost.SetPagePriority(pid, ProcessBoostRules.PagePriorityVeryLow, identity))
        {
            pageBefore = curPage;
            pageApplied = ProcessBoostRules.PagePriorityVeryLow;
        }

        return priorityChanged || ecoQosChanged || cpuSetsPinned || ioApplied is not null || pageApplied is not null
            ? new ProcessAdjustment(
                pid,
                name,
                identity,
                priorityChanged ? previousPriority : null,
                ProcessBoostRules.BelowNormalPriorityClass,
                ecoQosChanged,
                previousEcoQos,
                true,
                cpuSetsPinned,
                ioBefore,
                ioApplied,
                pageBefore,
                pageApplied)
            : null;
    }

    private void RestoreProcess(ProcessAdjustment adjustment)
    {
        if (_processBoost is null || _processBoost.GetProcessIdentity(adjustment.Pid) != adjustment.Identity)
        {
            return;
        }

        var priorityOk = adjustment.PriorityBefore is not { } priority
            || (_processBoost.GetPriorityClass(adjustment.Pid) is { } currentPriority
                && (currentPriority != adjustment.PriorityApplied || _processBoost.SetPriorityClass(adjustment.Pid, priority, adjustment.Identity)));
        var qosOk = !adjustment.EcoQosChanged
            || (_processBoost.TryGetEcoQos(adjustment.Pid, out var current)
                && (current != adjustment.EcoQosApplied || _processBoost.SetEcoQos(adjustment.Pid, adjustment.EcoQosBefore, adjustment.Identity)));
        var cpuSetOk = !adjustment.CpuSetsPinned
            || _processBoost.SetProcessDefaultCpuSets(adjustment.Pid, null, adjustment.Identity);
        var ioOk = adjustment.IoPriorityBefore is not { } ioBefore
            || (_processBoost.GetIoPriority(adjustment.Pid) is { } curIo
                && (curIo != adjustment.IoPriorityApplied || _processBoost.SetIoPriority(adjustment.Pid, ioBefore, adjustment.Identity)));
        var pageOk = adjustment.PagePriorityBefore is not { } pageBefore
            || (_processBoost.GetPagePriority(adjustment.Pid) is { } curPage
                && (curPage != adjustment.PagePriorityApplied || _processBoost.SetPagePriority(adjustment.Pid, pageBefore, adjustment.Identity)));

        if (!priorityOk || !qosOk || !cpuSetOk || !ioOk || !pageOk)
        {
            _log.Warn($"Gaming Boost: chưa ghi lại được toàn bộ thiết lập tiến trình '{adjustment.Name}'.");
        }
    }

    private void RestoreBoostedGameLocked()
    {
        if (_boostedGame is { } game)
        {
            RestoreProcess(game);
        }

        _boostedGame = null;
    }

    private void RestoreAllProcessesLocked(bool logRestore)
    {
        var count = (_boostedGame is not null ? 1 : 0) + _throttledHogs.Count;
        RestoreBoostedGameLocked();
        RestoreBackgroundHogsLocked();

        if (logRestore && count > 0)
        {
            _log.Info($"Gaming Boost: đã xử lý khôi phục ưu tiên/EcoQoS/CPU Sets cho {count} tiến trình.");
        }
    }

    private void RestoreBackgroundHogsLocked()
    {
        foreach (var adjustment in _throttledHogs.Values)
        {
            RestoreProcess(adjustment);
        }

        _throttledHogs.Clear();
    }

    private void ClearForegroundGame()
    {
        _foregroundGamePid = null;
        _foregroundGameIdentity = null;
        _focusLostSinceUtc = null;
        ForegroundGameName = null;
        _lastBackgroundSampleAt = null;
        _backgroundSamples.Clear();
    }

    private async Task LoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(CheckInterval, token).ConfigureAwait(false);
                CheckOnce(DateTime.UtcNow, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.Warn($"Gaming Boost: {ex.Message}");
            }
        }
    }

    public void Dispose() => Stop();
}
