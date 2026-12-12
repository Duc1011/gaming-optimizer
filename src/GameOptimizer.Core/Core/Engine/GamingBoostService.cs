using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.Core.Engine;

/// <summary>
/// Adjusts scheduling for the foreground game and measured background CPU competitors during a game session.
/// </summary>
public sealed class GamingBoostService : IDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(3);
    private const double MinBackgroundCoreShare = 0.25;

    private readonly INativeSystem _native;
    private readonly ILogSink _log;
    private readonly IProcessBoostService? _processBoost;
    private readonly object _gate = new();

    private CancellationTokenSource? _cts;
    private int? _foregroundGamePid;
    private DateTime? _lastBackgroundSampleAt;
    private Dictionary<int, BackgroundCpuSample> _backgroundSamples = new();
    private ProcessAdjustment? _boostedGame;
    private readonly Dictionary<int, ProcessAdjustment> _throttledHogs = new();
    private HashSet<string> _customGameProcesses = new(StringComparer.OrdinalIgnoreCase);

    private sealed record ProcessAdjustment(int Pid, string Name, long Identity, uint? PriorityBefore, uint PriorityApplied,
        bool EcoQosChanged, bool? EcoQosBefore, bool EcoQosApplied);

    public GamingBoostService(
        INativeSystem native,
        ILogSink log,
        IProcessBoostService? processBoost = null)
    {
        _native = native;
        _log = log;
        _processBoost = processBoost;
    }

    public event EventHandler? StateChanged;

    public bool IsActive { get; private set; }

    public string? ForegroundGameName { get; private set; }

    public string? BoostedGameName => _boostedGame?.Name;

    public int? BoostedGamePid => _boostedGame?.Pid;

    public int ThrottledHogCount => _throttledHogs.Count;

    /// <summary>Raise a normal-priority foreground game to Above Normal on AC.</summary>
    public bool EnableProcessBoost { get; set; }

    /// <summary>Enable background hog throttling (BELOW_NORMAL + EcoQoS ON) while a game is foreground.</summary>
    public bool EnableBackgroundThrottle { get; set; } = true;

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
            IsActive = true;
            _log.Info("Gaming Boost bật. Đang chờ game ở cửa sổ trước.");
            _ = Task.Run(() => LoopAsync(token), token);
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!IsActive)
            {
                return;
            }

            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;

            RestoreAllProcessesLocked(logRestore: true);
            ClearForegroundGame();
            IsActive = false;
            _log.Info("Gaming Boost tắt.");
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>One sampling iteration, exposed for deterministic testing.</summary>
    public void CheckOnce(DateTime now) => CheckOnce(now, CancellationToken.None);

    private void CheckOnce(DateTime now, CancellationToken cancellationToken)
    {
        bool stateChanged;

        lock (_gate)
        {
            if (!IsActive || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            stateChanged = UpdateProcessBoostLocked(now);
        }

        if (stateChanged)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

    }

    private bool UpdateProcessBoostLocked(DateTime now)
    {
        if (_processBoost is null)
        {
            return false;
        }

        var fg = EnableProcessBoost || EnableBackgroundThrottle ? _processBoost.GetForegroundProcess() : null;
        if (fg is null || !ProcessBoostRules.IsLikelyGame(fg, _customGameProcesses))
        {
            if (_foregroundGamePid is not null)
            {
                RestoreAllProcessesLocked(logRestore: false);
                ClearForegroundGame();
                return true;
            }

            return false;
        }

        var changed = false;
        if (_foregroundGamePid != fg.ProcessId)
        {
            RestoreAllProcessesLocked(logRestore: false);
            ClearForegroundGame();
            _foregroundGamePid = fg.ProcessId;
            ForegroundGameName = fg.ProcessName;
            changed = true;
        }

        var canBoostGame = EnableProcessBoost && _native.GetCurrentPowerSource() == PowerSource.Ac;
        if (_boostedGame is { } prev && (!canBoostGame || _processBoost.GetProcessIdentity(prev.Pid) != prev.Identity))
        {
            RestoreBoostedGameLocked();
            changed = true;
        }

        if (canBoostGame && _boostedGame is null)
        {
            var adjustment = AdjustProcess(fg.ProcessId, fg.ProcessName, ProcessBoostRules.AboveNormalPriorityClass, ecoQos: false);
            if (adjustment is not null)
            {
                _boostedGame = adjustment;
                _log.Success($"Gaming Boost: đã điều chỉnh ưu tiên hoặc EcoQoS cho '{fg.ProcessName}'.");
                changed = true;
            }
        }

        if (EnableBackgroundThrottle)
        {
            changed |= ThrottleBackgroundHogsLocked(fg.ProcessId, now);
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

        return changed;
    }

    private bool ThrottleBackgroundHogsLocked(int activeGamePid, DateTime now)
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

            if (!ProcessBoostRules.IsBackgroundHog(proc.ProcessName) || proc.Identity is not { } identity || proc.CpuTicks is not { } cpuTicks)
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

            var adjustment = AdjustProcess(proc.ProcessId, proc.ProcessName, ProcessBoostRules.BelowNormalPriorityClass, ecoQos: true, identity);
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
            _log.Info($"Gaming Boost: phát hiện {newlyThrottled} tiến trình nền dùng CPU và giảm ưu tiên trong phiên chơi.");
        }

        return newlyThrottled > 0 || pruned;
    }

    private ProcessAdjustment? AdjustProcess(int pid, string name, uint priority, bool ecoQos, long? sampledIdentity = null)
    {
        if (_processBoost is null || _processBoost.GetProcessIdentity(pid) is not { } identity
            || (sampledIdentity is not null && sampledIdentity != identity))
        {
            return null;
        }

        var previousPriority = _processBoost.GetPriorityClass(pid);
        var priorityChanged = previousPriority == ProcessBoostRules.NormalPriorityClass
            && _processBoost.SetPriorityClass(pid, priority, identity);
        var ecoQosChanged = _processBoost.TryGetEcoQos(pid, out var previousEcoQos)
            && (ecoQos ? previousEcoQos is null : previousEcoQos == true)
            && _processBoost.SetEcoQos(pid, ecoQos, identity);
        return priorityChanged || ecoQosChanged
            ? new ProcessAdjustment(pid, name, identity, priorityChanged ? previousPriority : null, priority, ecoQosChanged, previousEcoQos, ecoQos)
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
        if (!priorityOk || !qosOk)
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
            _log.Info($"Gaming Boost: đã xử lý khôi phục ưu tiên/EcoQoS cho {count} tiến trình.");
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
