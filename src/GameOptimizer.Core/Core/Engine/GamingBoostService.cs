using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.Core.Engine;

/// <summary>
/// Runtime-only "Gaming Boost" (100% anti-cheat safe, zero DLL injection):
///   1. Holds 0.5 ms timer resolution on AC power only (auto-skips/releases on laptop battery).
///   2. ISLC-style threshold-gated Standby List auto-cleaner.
///   3. Foreground game priority boost (HIGH_PRIORITY_CLASS + EcoQoS OFF) and background resource-hog
///      throttling (BELOW_NORMAL + EcoQoS ON), strictly never touching Windows system or anti-cheat processes.
/// Nothing is persisted — stopping (or closing the app) restores everything immediately.
/// </summary>
public sealed class GamingBoostService : IDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MinPurgeInterval = TimeSpan.FromSeconds(60);

    private readonly INativeSystem _native;
    private readonly ILogSink _log;
    private readonly IProcessBoostService? _processBoost;
    private readonly IRegistryAccess? _registry;
    private readonly object _gate = new();

    private CancellationTokenSource? _cts;
    private DateTime _lastPurge = DateTime.MinValue;
    private (int Pid, string Name, uint OriginalPriority)? _boostedGame;
    private readonly Dictionary<int, (string Name, uint OriginalPriority)> _throttledHogs = new();

    public GamingBoostService(
        INativeSystem native,
        ILogSink log,
        IProcessBoostService? processBoost = null,
        IRegistryAccess? registry = null)
    {
        _native = native;
        _log = log;
        _processBoost = processBoost;
        _registry = registry;
    }

    public event EventHandler? StateChanged;

    public bool IsActive { get; private set; }

    public bool IsTimerHeld { get; private set; }

    public bool IsTimerSkippedOnBattery { get; private set; }

    /// <summary>True when Win11 GlobalTimerResolutionRequests == 1 is configured in the registry.</summary>
    public bool IsGlobalTimerResolutionActive { get; private set; }

    public int PurgeCount { get; private set; }

    public string? BoostedGameName => _boostedGame?.Name;

    public int? BoostedGamePid => _boostedGame?.Pid;

    public int ThrottledHogCount => _throttledHogs.Count;

    /// <summary>Enable foreground game priority boost (HIGH + EcoQoS OFF).</summary>
    public bool EnableProcessBoost { get; set; } = true;

    /// <summary>Enable background hog throttling (BELOW_NORMAL + EcoQoS ON) while a game is foreground.</summary>
    public bool EnableBackgroundThrottle { get; set; } = true;

    /// <summary>Optional user-configured game executable names (without .exe) to always recognize as games.</summary>
    public HashSet<string> CustomGameProcesses { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Start()
    {
        lock (_gate)
        {
            if (IsActive)
            {
                return;
            }

            IsGlobalTimerResolutionActive = ReadGlobalTimerResolutionFlag();

            var power = _native.GetCurrentPowerSource();
            if (power == PowerSource.Battery)
            {
                IsTimerHeld = false;
                IsTimerSkippedOnBattery = true;
                _log.Warn("Gaming Boost BẬT (chế độ pin) — tạm bỏ qua 0.5 ms Timer Resolution để tiết kiệm pin; vẫn tự dọn Standby & tối ưu tiến trình game.");
            }
            else
            {
                IsTimerSkippedOnBattery = false;
                if (_native.SetTimerResolution(NativeConstants.TimerResolutionHalfMs, true, out var current))
                {
                    IsTimerHeld = true;
                    var globalHint = IsGlobalTimerResolutionActive ? " (toàn cục Win11 đang bật)" : string.Empty;
                    _log.Success($"Gaming Boost BẬT — timer resolution {current / 10000.0:0.###} ms{globalHint}, tự dọn Standby & tăng ưu tiên game đang chơi.");
                }
                else
                {
                    IsTimerHeld = false;
                    _log.Warn("Gaming Boost BẬT — không đặt được timer resolution, vẫn tự dọn Standby & tối ưu tiến trình game.");
                }
            }

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            IsActive = true;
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

            if (IsTimerHeld)
            {
                _native.SetTimerResolution(NativeConstants.TimerResolutionHalfMs, false, out _);
                IsTimerHeld = false;
            }

            IsTimerSkippedOnBattery = false;
            RestoreAllProcessesLocked(logRestore: true);
            IsActive = false;
            _log.Info("Gaming Boost TẮT — đã nhả timer resolution và khôi phục mức ưu tiên mọi tiến trình về mặc định.");
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// One check iteration (public for tests). Updates battery guard, foreground game boost / background
    /// hog throttling, and returns true if a Standby List purge was executed.
    /// </summary>
    public bool CheckOnce(DateTime now)
    {
        var stateChanged = false;
        var purged = false;

        lock (_gate)
        {
            if (IsActive)
            {
                stateChanged |= SyncTimerWithPowerSourceLocked();
                stateChanged |= UpdateProcessBoostLocked();
            }

            purged = CheckStandbyPurgeLocked(now);
        }

        if (stateChanged)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        return purged;
    }

    private bool SyncTimerWithPowerSourceLocked()
    {
        var power = _native.GetCurrentPowerSource();
        if (power == PowerSource.Battery && IsTimerHeld)
        {
            _native.SetTimerResolution(NativeConstants.TimerResolutionHalfMs, false, out _);
            IsTimerHeld = false;
            IsTimerSkippedOnBattery = true;
            _log.Warn("Gaming Boost: phát hiện rút sạc (dùng pin) → đã tự nhả 0.5 ms Timer Resolution.");
            return true;
        }

        if (power == PowerSource.Ac && IsTimerSkippedOnBattery && !IsTimerHeld)
        {
            IsTimerSkippedOnBattery = false;
            if (_native.SetTimerResolution(NativeConstants.TimerResolutionHalfMs, true, out var current))
            {
                IsTimerHeld = true;
                _log.Info($"Gaming Boost: đã cắm sạc AC → bật lại Timer Resolution {current / 10000.0:0.###} ms.");
            }

            return true;
        }

        return false;
    }

    private bool UpdateProcessBoostLocked()
    {
        if (_processBoost is null || !EnableProcessBoost)
        {
            return false;
        }

        var fg = _processBoost.GetForegroundProcess();
        var isGame = fg is not null && ProcessBoostRules.IsLikelyGame(fg, CustomGameProcesses);
        if (!isGame || fg is null)
        {
            if (_boostedGame is not null || _throttledHogs.Count > 0)
            {
                RestoreAllProcessesLocked(logRestore: false);
                return true;
            }

            return false;
        }

        var changed = false;
        if (_boostedGame is { } prev && prev.Pid != fg.ProcessId)
        {
            RestoreBoostedGameLocked();
            changed = true;
        }

        if (_boostedGame is null)
        {
            var originalPrio = _processBoost.GetPriorityClass(fg.ProcessId) ?? ProcessBoostRules.NormalPriorityClass;
            var prioOk = _processBoost.SetPriorityClass(fg.ProcessId, ProcessBoostRules.HighPriorityClass);
            var qosOk = _processBoost.SetEcoQos(fg.ProcessId, enabled: false);
            if (prioOk || qosOk)
            {
                _boostedGame = (fg.ProcessId, fg.ProcessName, originalPrio);
                _log.Success($"Gaming Boost: phát hiện game '{fg.ProcessName}' → đặt HIGH priority + tắt EcoQoS.");
                changed = true;
            }
        }

        if (EnableBackgroundThrottle)
        {
            changed |= ThrottleBackgroundHogsLocked(fg.ProcessId);
        }

        return changed;
    }

    private bool ThrottleBackgroundHogsLocked(int activeGamePid)
    {
        if (_processBoost is null)
        {
            return false;
        }

        var running = _processBoost.ListRunningProcesses();
        var alivePids = new HashSet<int>();
        var newlyThrottled = 0;

        foreach (var proc in running)
        {
            alivePids.Add(proc.ProcessId);
            if (proc.ProcessId == activeGamePid || _throttledHogs.ContainsKey(proc.ProcessId))
            {
                continue;
            }

            if (!ProcessBoostRules.IsBackgroundHog(proc.ProcessName))
            {
                continue;
            }

            var originalPrio = _processBoost.GetPriorityClass(proc.ProcessId) ?? ProcessBoostRules.NormalPriorityClass;
            var prioOk = _processBoost.SetPriorityClass(proc.ProcessId, ProcessBoostRules.BelowNormalPriorityClass);
            var qosOk = _processBoost.SetEcoQos(proc.ProcessId, enabled: true);
            if (prioOk || qosOk)
            {
                _throttledHogs[proc.ProcessId] = (proc.ProcessName, originalPrio);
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
            _log.Info($"Gaming Boost: đã hạ ưu tiên + bật EcoQoS cho {newlyThrottled} tiến trình nền nặng (tổng {_throttledHogs.Count}).");
        }

        return newlyThrottled > 0 || pruned;
    }

    private void RestoreBoostedGameLocked()
    {
        if (_boostedGame is not { } game || _processBoost is null)
        {
            _boostedGame = null;
            return;
        }

        _processBoost.SetPriorityClass(game.Pid, game.OriginalPriority);
        _processBoost.SetEcoQos(game.Pid, enabled: null);
        _boostedGame = null;
    }

    private void RestoreAllProcessesLocked(bool logRestore)
    {
        var count = (_boostedGame is not null ? 1 : 0) + _throttledHogs.Count;
        RestoreBoostedGameLocked();

        if (_processBoost is not null)
        {
            foreach (var (pid, info) in _throttledHogs)
            {
                _processBoost.SetPriorityClass(pid, info.OriginalPriority);
                _processBoost.SetEcoQos(pid, enabled: null);
            }
        }

        _throttledHogs.Clear();

        if (logRestore && count > 0)
        {
            _log.Info($"Gaming Boost: đã khôi phục ưu tiên/EcoQoS cho {count} tiến trình.");
        }
    }

    private bool CheckStandbyPurgeLocked(DateTime now)
    {
        var mem = _native.GetMemoryStatus();
        if (mem.FreeMb is null || mem.StandbyMb is null)
        {
            return false;
        }

        // Purge only when standby is big and truly-free memory is low (ISLC-style thresholds).
        var freeThreshold = Math.Max(1024, mem.TotalMb / 10);
        if (mem.StandbyMb < 1024 || mem.FreeMb >= freeThreshold || now - _lastPurge < MinPurgeInterval)
        {
            return false;
        }

        _lastPurge = now;
        if (_native.PurgeStandbyList(out var error))
        {
            PurgeCount++;
            _log.Info($"Gaming Boost: RAM trống còn {mem.FreeMb} MB → đã dọn {mem.StandbyMb} MB Standby.");
            return true;
        }

        _log.Warn($"Gaming Boost: không dọn được Standby ({error}).");
        return false;
    }

    private bool ReadGlobalTimerResolutionFlag() =>
        _registry?.GetValue(RegHive.LocalMachine, RegistryPaths.SessionManagerKernel, RegistryPaths.GlobalTimerResolutionRequests)?.AsNumber == 1;

    private async Task LoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(CheckInterval, token).ConfigureAwait(false);
                CheckOnce(DateTime.UtcNow);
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
