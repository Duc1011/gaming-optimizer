using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Localization;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;
using GameOptimizer.Diagnostics;
using GameOptimizer.Hardware;
using GameOptimizer.Tweaks.Memory;
using GameOptimizer.Tweaks.Network;
using Microsoft.Win32;

namespace GameOptimizer.UI.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private const int MaxLogLines = 3000;
    private const string GameGpuPrefTweakId = "gpu.gamepref";

    private readonly Dispatcher _dispatcher;
    private readonly AppServices _app;
    private readonly TweakOptions _options = new();

    private HardwareProfile? _profile;
    private DiagnosticSnapshot? _baselineSnapshot;
    private DiagnosticSnapshot? _latestSnapshot;
    private UserPreset _preset = UserPreset.Balanced;
    private HashSet<string> _customSelection = new(StringComparer.Ordinal);
    private bool _isBusy = true;
    private string _busyText = "Đang quét phần cứng…";
    private double _progress;
    private string _statusText = "Đang khởi động…";
    private string _statusKind = "idle";
    private bool _createRestorePoint = true;
    private bool _isBoostOn;
    private bool _enableProcessBoost;
    private bool _enableBackgroundThrottle;
    private bool _isLogExpanded = true;
    private bool _rebootRequired;
    private bool _hasBackup;
    private string _selectionSummary = string.Empty;
    private string _presetDescription = string.Empty;
    private string _lastRunText = string.Empty;
    private bool _suppressBoostSetter;

    // Persistent state (state.json) + preset progress / reboot tracking
    private readonly AppState _state;
    private readonly Dictionary<string, bool> _currentStates = new(StringComparer.Ordinal);
    private DiagnosticSnapshot? _afterSnapshot;
    private PresetProgress _presetProgress = PresetProgress.Empty;
    private bool _statesLoaded;
    private bool _isFullyOptimized;
    private string _heroDoneDetail = string.Empty;
    private bool _rebootCompleted;
    private string _rebootBannerText = string.Empty;
    private string _rebootCompletedText = string.Empty;
    private bool _autoStartGamingBoost;

    // FPS Health Advisory Banner state
    private bool _hasVbsWarning;
    private string _vbsStateKind = "idle";
    private string _vbsHeadline = "Đang kiểm tra VBS / Memory Integrity…";
    private string _vbsDetail = string.Empty;
    private string _vbsToolTip = string.Empty;
    private string _hagsStateKind = "idle";
    private string _hagsHeadline = "Đang kiểm tra HAGS & VRAM GPU…";
    private string _hagsDetail = string.Empty;
    private string _bgHogsStateKind = "idle";
    private string _bgHogsHeadline = "Đang quét ứng dụng nền…";
    private string _bgHogsDetail = string.Empty;
    private string _bgHogsToolTip = string.Empty;

    // Runtime Gaming Boost live status
    private string _boostTimerStatusText = "Timer 0.5 ms: Đang tắt";
    private string _boostTimerStatusKind = "idle";
    private string _boostProcessStatusText = "Game đang boost: — · Hạ ưu tiên nền: 0";
    private string _boostProcessStatusKind = "idle";
    private bool _showWin11TimerHint;
    private string _boostWin11TimerHint = string.Empty;

    public MainViewModel(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _app = ServiceFactory.CreateWindows(new CallbackLogSink(OnLog));
        _state = _app.StateStore.Load();
        _autoStartGamingBoost = _state.AutoStartGamingBoost;
        _closeToTray = _state.CloseToTray;
        _enableProcessBoost = _app.Boost.EnableProcessBoost;
        _enableBackgroundThrottle = _app.Boost.EnableBackgroundThrottle;

        _app.Boost.StateChanged += (_, _) => _dispatcher.InvokeAsync(() =>
        {
            _suppressBoostSetter = true;
            IsBoostOn = _app.Boost.IsActive;
            _suppressBoostSetter = false;
            RefreshBoostStatus();
        });

        Hardware = new ObservableCollection<HardwareChip>
        {
            new(Res("Str.Hw.Cpu")), new(Res("Str.Hw.Gpu")), new(Res("Str.Hw.Ram")), new(Res("Str.Hw.Storage")),
            new(Res("Str.Hw.Network")), new(Res("Str.Hw.Power")), new(Res("Str.Hw.Os")),
        };

        Metrics = new ObservableCollection<MetricRow>();

        for (var i = 0; i < _app.Catalog.Count; i++)
        {
            var tweak = _app.Catalog[i];
            var item = new TweakItemViewModel(tweak, i);
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TweakItemViewModel.IsSelected) && _preset == UserPreset.Custom)
                {
                    if (item.IsSelected)
                    {
                        _customSelection.Add(item.Id);
                    }
                    else
                    {
                        _customSelection.Remove(item.Id);
                    }

                    UpdateSelectionSummary();
                }
            };
            Tweaks.Add(item);
        }

        OptimizeCommand = new AsyncRelayCommand(_ => RunAsync(dryRun: false), OnError, _ => CanRun);
        DryRunCommand = new AsyncRelayCommand(_ => RunAsync(dryRun: true), OnError, _ => CanRun);
        RestoreCommand = new AsyncRelayCommand(_ => RestoreAsync(), OnError, _ => !IsBusy && _profile is not null);
        RefreshMetricsCommand = new AsyncRelayCommand(_ => CaptureAfterAsync(includeNetworkPing: false), OnError, _ => !IsBusy && _profile is not null);
        MeasurePingCommand = new AsyncRelayCommand(_ => CaptureAfterAsync(includeNetworkPing: true), OnError, _ => !IsBusy && _profile is not null);
        PurgeCommand = new AsyncRelayCommand(_ => QuickAsync(StandbyPurgeTweak.TweakId), OnError, _ => !IsBusy && _profile is not null);
        FlushCommand = new AsyncRelayCommand(_ => QuickAsync(NetFlushTweak.TweakId), OnError, _ => !IsBusy && _profile is not null);
        DnsCommand = new AsyncRelayCommand(p => SetDnsAsync(p as string), OnError, _ => !IsBusy && _profile?.ActiveNetwork is not null);
        AddGameExeCommand = new AsyncRelayCommand(_ => AddGameExecutablesAsync(), OnError, _ => !IsBusy && _profile is not null);
        RemoveGameExeCommand = new AsyncRelayCommand(p => RemoveGameExecutableAsync(p as string), OnError, _ => !IsBusy);
        ApplyGameGpuPrefCommand = new AsyncRelayCommand(
            _ => QuickAsync(GameGpuPrefTweakId),
            OnError,
            _ => !IsBusy && _profile is not null && GameExecutables.Count > 0 && _app.Catalog.Any(t => t.Id == GameGpuPrefTweakId));
        OpenLogFolderCommand = new RelayCommand(_ => OpenFolder(_app.LogDirectory));
        ClearLogCommand = new RelayCommand(_ => Logs.Clear());
        ToggleLogCommand = new RelayCommand(_ => IsLogExpanded = !IsLogExpanded);

        RefreshBoostStatus();
    }

    // ---------------------------------------------------------------- collections

    public ObservableCollection<HardwareChip> Hardware { get; }

    public ObservableCollection<TweakItemViewModel> Tweaks { get; } = new();

    public ObservableCollection<MetricRow> Metrics { get; }

    public ObservableCollection<GameExecutableItem> GameExecutables { get; } = new();

    public ObservableCollection<LogLineViewModel> Logs { get; } = new();

    // ---------------------------------------------------------------- commands

    public ICommand OptimizeCommand { get; }

    public ICommand DryRunCommand { get; }

    public ICommand RestoreCommand { get; }

    public ICommand RefreshMetricsCommand { get; }

    public ICommand MeasurePingCommand { get; }

    public ICommand PurgeCommand { get; }

    public ICommand FlushCommand { get; }

    public ICommand DnsCommand { get; }

    public ICommand AddGameExeCommand { get; }

    public ICommand RemoveGameExeCommand { get; }

    public ICommand ApplyGameGpuPrefCommand { get; }

    public ICommand OpenLogFolderCommand { get; }

    public ICommand ClearLogCommand { get; }

    public ICommand ToggleLogCommand { get; }

    // ---------------------------------------------------------------- FPS Health Advisory Banner

    public bool HasVbsWarning
    {
        get => _hasVbsWarning;
        private set => Set(ref _hasVbsWarning, value);
    }

    /// <summary>"idle" | "ok" | "warn"</summary>
    public string VbsStateKind
    {
        get => _vbsStateKind;
        private set => Set(ref _vbsStateKind, value);
    }

    public string VbsHeadline
    {
        get => _vbsHeadline;
        private set => Set(ref _vbsHeadline, value);
    }

    public string VbsDetail
    {
        get => _vbsDetail;
        private set => Set(ref _vbsDetail, value);
    }

    public string VbsToolTip
    {
        get => _vbsToolTip;
        private set => Set(ref _vbsToolTip, value);
    }

    /// <summary>"idle" | "ok" | "warn" | "info"</summary>
    public string HagsStateKind
    {
        get => _hagsStateKind;
        private set => Set(ref _hagsStateKind, value);
    }

    public string HagsHeadline
    {
        get => _hagsHeadline;
        private set => Set(ref _hagsHeadline, value);
    }

    public string HagsDetail
    {
        get => _hagsDetail;
        private set => Set(ref _hagsDetail, value);
    }

    /// <summary>"idle" | "ok" | "warn"</summary>
    public string BgHogsStateKind
    {
        get => _bgHogsStateKind;
        private set => Set(ref _bgHogsStateKind, value);
    }

    public string BgHogsHeadline
    {
        get => _bgHogsHeadline;
        private set => Set(ref _bgHogsHeadline, value);
    }

    public string BgHogsDetail
    {
        get => _bgHogsDetail;
        private set => Set(ref _bgHogsDetail, value);
    }

    public string BgHogsToolTip
    {
        get => _bgHogsToolTip;
        private set => Set(ref _bgHogsToolTip, value);
    }

    // ---------------------------------------------------------------- Gaming Boost runtime state

    public bool IsBoostOn
    {
        get => _isBoostOn;
        set
        {
            if (!Set(ref _isBoostOn, value) || _suppressBoostSetter)
            {
                return;
            }

            if (value)
            {
                _app.Boost.Start();
            }
            else
            {
                _app.Boost.Stop();
            }

            RefreshBoostStatus();

            // Re-measure so the "Timer Resolution" row immediately reads "0.5 ms (Gaming Boost ĐANG BẬT)"
            // or "… (chưa bật Gaming Boost)" instead of a stale value.
            _dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    if (!IsBusy && _profile is not null)
                    {
                        await CaptureAfterAsync(includeNetworkPing: false);
                    }
                }
                catch (Exception ex)
                {
                    _app.Log.Warn($"Không đo lại được chỉ số sau khi đổi Gaming Boost: {ex.Message}");
                }
            });
        }
    }

    public bool EnableProcessBoost
    {
        get => _enableProcessBoost;
        set
        {
            if (Set(ref _enableProcessBoost, value))
            {
                _app.Boost.EnableProcessBoost = value;
                RefreshBoostStatus();
            }
        }
    }

    public bool EnableBackgroundThrottle
    {
        get => _enableBackgroundThrottle;
        set
        {
            if (Set(ref _enableBackgroundThrottle, value))
            {
                _app.Boost.EnableBackgroundThrottle = value;
                RefreshBoostStatus();
            }
        }
    }

    public string BoostTimerStatusText
    {
        get => _boostTimerStatusText;
        private set => Set(ref _boostTimerStatusText, value);
    }

    /// <summary>"idle" | "ok" | "warn"</summary>
    public string BoostTimerStatusKind
    {
        get => _boostTimerStatusKind;
        private set => Set(ref _boostTimerStatusKind, value);
    }

    public string BoostProcessStatusText
    {
        get => _boostProcessStatusText;
        private set => Set(ref _boostProcessStatusText, value);
    }

    /// <summary>"idle" | "ok"</summary>
    public string BoostProcessStatusKind
    {
        get => _boostProcessStatusKind;
        private set => Set(ref _boostProcessStatusKind, value);
    }

    public bool ShowWin11TimerHint
    {
        get => _showWin11TimerHint;
        private set => Set(ref _showWin11TimerHint, value);
    }

    public string BoostWin11TimerHint
    {
        get => _boostWin11TimerHint;
        private set => Set(ref _boostWin11TimerHint, value);
    }

    // ---------------------------------------------------------------- Per-Game GPU Picker state

    public bool HasGameExecutables => GameExecutables.Count > 0;

    public bool HasNoGameExecutables => GameExecutables.Count == 0;

    public bool IsDualGpu => _profile?.IsDualGpu ?? false;

    public string GamePrefBadgeText => IsDualGpu ? "Khuyên dùng · Optimus / 2 GPU" : "DirectX High Performance";

    // ---------------------------------------------------------------- optimized / reboot status

    /// <summary>Every configuration item of the selected preset is already optimal (survives restarts and reboots).</summary>
    public bool IsFullyOptimized
    {
        get => _isFullyOptimized;
        private set
        {
            if (Set(ref _isFullyOptimized, value))
            {
                OnPropertyChanged(nameof(IsNotFullyOptimized));
            }
        }
    }

    public bool IsNotFullyOptimized => !IsFullyOptimized;

    /// <summary>"Preset: Esports · Tối ưu lúc 16:49 · 10/12/2026" under the optimized hero button.</summary>
    public string HeroDoneDetail
    {
        get => _heroDoneDetail;
        private set => Set(ref _heroDoneDetail, value);
    }

    public bool RebootCompleted
    {
        get => _rebootCompleted;
        private set => Set(ref _rebootCompleted, value);
    }

    public string RebootBannerText
    {
        get => _rebootBannerText;
        private set => Set(ref _rebootBannerText, value);
    }

    public string RebootCompletedText
    {
        get => _rebootCompletedText;
        private set => Set(ref _rebootCompletedText, value);
    }

    /// <summary>Automatically turn Gaming Boost on when the app opens (persisted in state.json).</summary>
    public bool AutoStartGamingBoost
    {
        get => _autoStartGamingBoost;
        set
        {
            if (Set(ref _autoStartGamingBoost, value))
            {
                _state.AutoStartGamingBoost = value;
                SaveState();
                _app.Log.Info(value ? "Đã bật: tự động bật Gaming Boost mỗi khi mở app." : "Đã tắt tự động bật Gaming Boost khi mở app.");
            }
        }
    }

    // ---------------------------------------------------------------- general state

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsIdle));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public bool IsIdle => !IsBusy;

    public string BusyText
    {
        get => _busyText;
        private set => Set(ref _busyText, value);
    }

    public double Progress
    {
        get => _progress;
        private set => Set(ref _progress, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    /// <summary>"idle" | "ok" | "warn" — drives the status pill color.</summary>
    public string StatusKind
    {
        get => _statusKind;
        private set => Set(ref _statusKind, value);
    }

    public string SelectionSummary
    {
        get => _selectionSummary;
        private set => Set(ref _selectionSummary, value);
    }

    public string PresetDescription
    {
        get => _presetDescription;
        private set => Set(ref _presetDescription, value);
    }

    public string LastRunText
    {
        get => _lastRunText;
        private set => Set(ref _lastRunText, value);
    }

    public bool CreateRestorePoint
    {
        get => _createRestorePoint;
        set => Set(ref _createRestorePoint, value);
    }

    public bool RebootRequired
    {
        get => _rebootRequired;
        private set => Set(ref _rebootRequired, value);
    }

    public bool HasBackup
    {
        get => _hasBackup;
        private set => Set(ref _hasBackup, value);
    }

    public bool IsLogExpanded
    {
        get => _isLogExpanded;
        set => Set(ref _isLogExpanded, value);
    }

    public bool IsCool
    {
        get => _preset == UserPreset.Cool;
        set
        {
            if (value)
            {
                SetPreset(UserPreset.Cool);
            }
        }
    }

    /// <summary>Hero button wording follows the preset: Siêu mát is about temperature, not FPS.</summary>
    public string HeroTopText => _preset == UserPreset.Cool ? "CHẠY MÁT" : "TỐI ƯU FPS";

    public string HeroDoneTopText => _preset == UserPreset.Cool ? "ĐÃ CHẠY MÁT" : "ĐÃ TỐI ƯU FPS";

    public bool IsBalanced
    {
        get => _preset == UserPreset.Balanced;
        set
        {
            if (value)
            {
                SetPreset(UserPreset.Balanced);
            }
        }
    }

    public bool IsCompetitive
    {
        get => _preset == UserPreset.Competitive;
        set
        {
            if (value)
            {
                SetPreset(UserPreset.Competitive);
            }
        }
    }

    public bool IsCustom
    {
        get => _preset == UserPreset.Custom;
        set
        {
            if (value)
            {
                SetPreset(UserPreset.Custom);
            }
        }
    }

    private bool CanRun => !IsBusy && _profile is not null;

    // ---------------------------------------------------------------- lifecycle

    public async Task InitializeAsync()
    {
        try
        {
            _app.Log.Info("Đang nhận diện phần cứng…");
            _profile = await _app.Hardware.DetectAsync();
            FillHardware(_profile);
            OnPropertyChanged(nameof(IsDualGpu));
            OnPropertyChanged(nameof(GamePrefBadgeText));
            HasBackup = _app.Orchestrator.Backup.HasBackup;
            CreateRestorePoint = !HasBackup;
            await LoadPersistedStateAsync();
            await InitializeAfterburnerAsync();
            await LoadAutoStartAsync();

            // Re-open on the preset that was last applied so the X/Y counter matches what was optimized.
            var startPreset = HasBackup ? _state.LastAppliedPreset ?? UserPreset.Balanced : UserPreset.Balanced;
            SetPreset(startPreset);
            if (startPreset == UserPreset.Custom && _state.LastCustomSelection.Count > 0)
            {
                _customSelection = new HashSet<string>(_state.LastCustomSelection, StringComparer.Ordinal);
                ApplyPlanToItems();
            }

            var vramInfo = _profile.PrimaryGpuVramMb > 0
                ? $" ({Math.Round(_profile.PrimaryGpuVramMb / 1024.0, MidpointRounding.AwayFromZero):0} GB VRAM)"
                : string.Empty;
            _app.Log.Success($"Đã nhận diện: {_profile.Cpu.Name} · {_profile.PrimaryGpu?.Name ?? "GPU ?"}{vramInfo} · {_profile.RamTotalMb / 1024.0:0} GB RAM.");

            if (_profile.IsLaptop && _profile.OnBattery)
            {
                _app.Log.Warn("Laptop đang chạy pin: các tweak nguồn/CPU sẽ được bỏ qua. Cắm sạc để tối ưu đầy đủ.");
            }

            if (_profile.VbsRunning || _profile.HvciRunning)
            {
                _app.Log.Warn("Phát hiện VBS / Memory Integrity đang BẬT (đo thực tế thường giảm 0–10% FPS, trung bình ~5%, tùy game). Xem thẻ chẩn đoán phía trên — chỉ tắt thủ công nếu không chơi FACEIT AC / Valorant.");
            }

            // Auto-start Gaming Boost BEFORE the baseline measurement: the "Trước" column then shows the real timer
            // resolution, without an extra 30-tweak scan and without pre-filling the "Sau" column.
            if (_state.AutoStartGamingBoost && !IsBoostOn)
            {
                _app.Log.Info("Tự động bật Gaming Boost (theo cài đặt đã lưu).");
                StartBoostWithoutRemeasure();
            }

            BusyText = "Đang đo chỉ số FPS & hệ thống…";
            var before = await CaptureAsync(includeNetworkPing: false);
            _baselineSnapshot = before;
            _latestSnapshot = before;
            UpdateMetricsTable(before, after: null);
            UpdateFpsHealthBanner(before);
            RefreshBoostStatus();

            await RefreshStatesAsync();

            if (IsFullyOptimized && HasBackup)
            {
                _app.Log.Success($"Trạng thái: {_presetProgress.StatusText} — {TweakTexts.PresetName(_preset)} vẫn đang có hiệu lực.");
            }
        }
        catch (Exception ex)
        {
            OnError(ex);
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    /// <summary>Turns Gaming Boost on without the re-measure the IsBoostOn setter schedules (start-up path).</summary>
    private void StartBoostWithoutRemeasure()
    {
        if (_isBoostOn)
        {
            return;
        }

        _isBoostOn = true;
        _app.Boost.Start();
        OnPropertyChanged(nameof(IsBoostOn));
        RefreshBoostStatus();
    }

    /// <summary>
    /// Loads state.json into the session: game lists, OS-locked keys, reboot status. The registry read and the
    /// <c>File.Exists</c> checks run on a background thread (a path on a sleeping external drive can block for seconds).
    /// </summary>
    private async Task LoadPersistedStateAsync()
    {
        _options.LoadOsLockedKeys(_state.OsLockedRegistryKeys);
        var state = _state;
        var registry = _app.System.Registry;
        var games = await Task.Run(() => AppStateRecorder.LoadGameLists(state, registry));
        AppStateRecorder.ApplyGameLists(_state, _options, games);

        GameExecutables.Clear();
        foreach (var path in games.All)
        {
            GameExecutables.Add(new GameExecutableItem(path));
        }

        SyncBoostGameProcesses();
        OnPropertyChanged(nameof(HasGameExecutables));
        OnPropertyChanged(nameof(HasNoGameExecutables));
        if (games.UserGames.Count > 0)
        {
            _app.Log.Info($"Đã nạp lại {games.UserGames.Count} game bạn đã thêm: {string.Join(", ", games.UserGames.Select(Path.GetFileName))}.");
        }

        if (games.WindowsGames.Count > 0)
        {
            _app.Log.Info($"{games.WindowsGames.Count} ứng dụng đã được đặt GPU Hiệu năng cao trong Windows (chỉ hiển thị, không được Gaming Boost ưu tiên): {string.Join(", ", games.WindowsGames.Select(Path.GetFileName))}. Bấm × để ẩn.");
        }

        var lockedKeys = _options.OsLockedRegistryKeys.Count(k => !k.Contains('#'));
        if (lockedKeys > 0)
        {
            _app.Log.Info($"Nhớ {lockedKeys} khóa registry bị Windows khóa quyền ghi — bỏ qua khi kiểm tra trạng thái.");
        }

        var status = RebootTracker.Evaluate(_state, RebootTracker.CurrentBootTimeUtc(), out var changed);
        ApplyRebootStatus(status);
        if (status == RebootStatus.Completed && changed)
        {
            _app.Log.Success("Máy đã khởi động lại sau lần tối ưu: các thay đổi cần khởi động lại đã có hiệu lực đầy đủ.");
        }
        else if (status == RebootStatus.Pending)
        {
            _app.Log.Warn($"Vẫn còn {_state.PendingRebootTweakIds.Count} mục chờ khởi động lại máy để có hiệu lực.");
        }

        AppStateRecorder.CaptureOptions(_state, _options);
        SaveState();
    }

    /// <summary>Gaming Boost may only raise user-added games — never apps found in UserGpuPreferences.</summary>
    private void SyncBoostGameProcesses()
    {
        var names = AppStateRecorder.BoostProcessNames(_options.UserGameExecutablePaths);
        var set = _app.Boost.CustomGameProcesses;
        set.RemoveWhere(n => !names.Contains(n, StringComparer.OrdinalIgnoreCase));
        foreach (var name in names)
        {
            set.Add(name);
        }
    }

    private void ApplyRebootStatus(RebootStatus status)
    {
        RebootRequired = status == RebootStatus.Pending;
        RebootCompleted = status == RebootStatus.Completed;

        var names = _state.PendingRebootTweakIds
            .Select(id => _app.Catalog.FirstOrDefault(t => t.Id == id)?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();
        RebootBannerText = names.Count > 0
            ? $"Cần khởi động lại máy để {names.Count} mục có hiệu lực đầy đủ: {string.Join(", ", names)}."
            : Res("Str.Reboot.Banner");

        var when = _state.LastAppliedUtc is { } t ? $" · tối ưu lúc {t.ToLocalTime():HH:mm dd/MM/yyyy}" : string.Empty;
        RebootCompletedText = $"✓ Đã áp dụng đầy đủ sau khi khởi động lại{when}.";
    }

    private void SaveState()
    {
        try
        {
            _app.StateStore.Save(_state);
        }
        catch (Exception ex)
        {
            _app.Log.Warn($"Không lưu được cấu hình (state.json): {ex.Message}");
        }
    }

    public void Dispose()
    {
        StopAfterburnerPolling();
        AppStateRecorder.CaptureOptions(_state, _options);
        SaveState();
        _app.Dispose();
    }

    // ---------------------------------------------------------------- actions

    private async Task RunAsync(bool dryRun)
    {
        if (_profile is null)
        {
            return;
        }

        var plan = CurrentPlan();
        var selected = plan.Where(p => p.Selected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show("Chưa có hạng mục nào được chọn.", Res("Str.AppTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!dryRun && selected.Any(p => p.Tweak.RiskLevel == RiskLevel.Advanced))
        {
            var names = string.Join("\n• ", selected.Where(p => p.Tweak.RiskLevel == RiskLevel.Advanced).Select(p => p.Tweak.Name));
            var answer = MessageBox.Show(
                $"Bạn đã chọn hạng mục NÂNG CAO:\n• {names}\n\nCác mục này đã có bản sao lưu và có thể khôi phục, nhưng cần khởi động lại để có hiệu lực. Tiếp tục?",
                Res("Str.AppTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }

        IsBusy = true;
        Progress = 0;
        IsLogExpanded = true;
        try
        {
            if (!dryRun)
            {
                NoteWiFiFixSession(
                    selected.Select(p => p.Tweak.Id).Concat(PresetRules.PendingUndo(_preset, BackedUpTweakIds())),
                    restoring: false);
            }

            var progress = new Progress<RunProgress>(p =>
            {
                Progress = p.Total == 0 ? 0 : p.Index * 100.0 / p.Total;
                BusyText = $"{p.Index}/{p.Total} · {p.Text}";
            });

            var report = await _app.Orchestrator.ApplyAsync(
                _profile,
                _preset,
                plan,
                new ApplyOptions { DryRun = dryRun, CreateRestorePoint = CreateRestorePoint && !dryRun, TweakOptions = _options },
                progress);

            if (dryRun)
            {
                LastRunText = $"Xem trước: {report.Count(TweakOutcome.WouldApply)} hạng mục sẽ thay đổi · {report.Count(TweakOutcome.AlreadyOptimal)} đã tối ưu · chưa ghi gì vào máy.";
                return;
            }

            CreateRestorePoint = false;
            HasBackup = _app.Orchestrator.Backup.HasBackup;
            AppStateRecorder.RecordApply(_state, report, _preset, _customSelection, _options, DateTime.UtcNow);
            RecordPowerFingerprint(selected.Select(p => p.Tweak.Id));
            SaveState();
            ApplyRebootStatus(RebootTracker.Evaluate(_state, RebootTracker.CurrentBootTimeUtc(), out _));
            LastRunText = $"Đã áp dụng {report.Count(TweakOutcome.Applied)} · dọn dẹp {report.Count(TweakOutcome.Executed)} · sẵn tối ưu {report.Count(TweakOutcome.AlreadyOptimal)} · lỗi {report.Count(TweakOutcome.Failed)}";
            await CaptureAfterAsync(includeNetworkPing: false);
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
            Progress = 0;
        }
    }

    private async Task RestoreAsync()
    {
        if (_profile is null)
        {
            return;
        }

        if (!_app.Orchestrator.Backup.HasBackup)
        {
            MessageBox.Show("Chưa có bản sao lưu nào — máy đang ở nguyên trạng.", Res("Str.AppTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var answer = MessageBox.Show(
            "Khôi phục TẤT CẢ thay đổi về đúng giá trị gốc trước khi tối ưu?",
            Res("Str.AppTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        if (IsBoostOn)
        {
            IsBoostOn = false;
        }

        IsBusy = true;
        IsLogExpanded = true;
        try
        {
            NoteWiFiFixSession(BackedUpTweakIds(), restoring: true);
            var progress = new Progress<RunProgress>(p =>
            {
                Progress = p.Total == 0 ? 0 : p.Index * 100.0 / p.Total;
                BusyText = $"Khôi phục {p.Index}/{p.Total} · {p.Text}";
            });
            var report = await _app.Orchestrator.RestoreAsync(_profile, progress, _options);
            HasBackup = _app.Orchestrator.Backup.HasBackup;
            AppStateRecorder.RecordRestore(_state, report, HasBackup, _app.Catalog, _options, DateTime.UtcNow);
            PowerDriftText = string.Empty;
            SaveState();
            ApplyRebootStatus(RebootTracker.Evaluate(_state, RebootTracker.CurrentBootTimeUtc(), out _));
            LastRunText = $"Đã khôi phục {report.Count(TweakOutcome.Reverted)} hạng mục · lỗi {report.Count(TweakOutcome.Failed)}";
            await CaptureAfterAsync(includeNetworkPing: false);
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
            Progress = 0;
        }
    }

    private async Task QuickAsync(string tweakId)
    {
        if (_profile is null)
        {
            return;
        }

        var tweak = _app.Catalog.FirstOrDefault(t => t.Id == tweakId);
        if (tweak is null)
        {
            _app.Log.Warn($"Không tìm thấy hạng mục '{tweakId}' trong danh mục.");
            return;
        }

        IsBusy = true;
        BusyText = tweak.Name + "…";
        try
        {
            NoteWiFiFixSession(new[] { tweakId }, restoring: false);
            await _app.Orchestrator.ApplySingleAsync(tweakId, _profile, _preset, _options);
            HasBackup = _app.Orchestrator.Backup.HasBackup;
            RecordPowerFingerprint(new[] { tweakId });
            AppStateRecorder.CaptureOptions(_state, _options);
            SaveState();
            if (tweakId == StandbyPurgeTweak.TweakId)
            {
                // Skip network ping so RAM/FPS refresh after Standby Purge is instant.
                var snap = await CaptureAsync(includeNetworkPing: false);
                _latestSnapshot = snap;
                _afterSnapshot = snap;
                _baselineSnapshot ??= snap;
                UpdateMetricsTable(_baselineSnapshot, snap);
                UpdateFpsHealthBanner(snap);
            }

            // e.g. "Áp dụng GPU": the chip will say "Đã tối ưu (X/X)"; with no "Sau" column yet, measure once so the
            // Trước / Sau table agrees with it (CaptureAfterAsync also refreshes the tweak states — one scan, not two).
            if (_afterSnapshot is null && tweakId != StandbyPurgeTweak.TweakId)
            {
                await CaptureAfterAsync(includeNetworkPing: false);
            }
            else
            {
                await RefreshStatesAsync();
            }
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }
    }

    private Task SetDnsAsync(string? provider)
    {
        _options.Dns = provider switch
        {
            "Google" => DnsProvider.Google,
            "Automatic" => DnsProvider.Automatic,
            _ => DnsProvider.Cloudflare,
        };
        return QuickAsync(DnsTweak.TweakId);
    }

    private async Task AddGameExecutablesAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Chọn file .exe của game cần ép chạy GPU rời Hiệu năng cao",
            Filter = "File thực thi game (*.exe)|*.exe",
            Multiselect = true,
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() != true || dialog.FileNames.Length == 0)
        {
            return;
        }

        var added = 0;
        foreach (var path in dialog.FileNames)
        {
            if (string.IsNullOrWhiteSpace(path) ||
                GameExecutables.Any(g => string.Equals(g.FullPath, path, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var item = new GameExecutableItem(path);
            GameExecutables.Add(item);
            AppStateRecorder.AddUserGame(_options, item.FullPath);
            added++;
        }

        if (added > 0)
        {
            SyncBoostGameProcesses();
            OnPropertyChanged(nameof(HasGameExecutables));
            OnPropertyChanged(nameof(HasNoGameExecutables));
            CommandManager.InvalidateRequerySuggested();
            _app.Log.Info($"Đã thêm {added} game vào danh sách ép GPU rời Hiệu năng cao (tổng {GameExecutables.Count}).");
            AppStateRecorder.CaptureOptions(_state, _options);
            SaveState();
            ApplyPlanToItems();
            await RefreshStatesAsync();
        }
    }

    private async Task RemoveGameExecutableAsync(string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return;
        }

        var existing = GameExecutables.FirstOrDefault(g => string.Equals(g.FullPath, fullPath, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            return;
        }

        GameExecutables.Remove(existing);

        // Remembered as excluded in state.json, so it does not come back from UserGpuPreferences on next start.
        AppStateRecorder.RemoveGame(_options, existing.FullPath);
        SyncBoostGameProcesses();
        _app.Log.Info($"Đã bỏ {existing.FileName} khỏi danh sách (giá trị GPU trong Windows giữ nguyên; Khôi phục mặc định vẫn hoàn tác nếu app đã đặt).");

        OnPropertyChanged(nameof(HasGameExecutables));
        OnPropertyChanged(nameof(HasNoGameExecutables));
        CommandManager.InvalidateRequerySuggested();
        AppStateRecorder.CaptureOptions(_state, _options);
        SaveState();
        ApplyPlanToItems();
        await RefreshStatesAsync();
    }

    // ---------------------------------------------------------------- presets & plan

    private void SetPreset(UserPreset preset)
    {
        if (preset == UserPreset.Custom && _preset != UserPreset.Custom)
        {
            // Start Custom from the current preset's selection.
            _customSelection = Tweaks.Where(t => t.IsSelected).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        }

        _preset = preset;
        OnPropertyChanged(nameof(IsCool));
        OnPropertyChanged(nameof(IsBalanced));
        OnPropertyChanged(nameof(IsCompetitive));
        OnPropertyChanged(nameof(IsCustom));
        OnPropertyChanged(nameof(HeroTopText));
        OnPropertyChanged(nameof(HeroDoneTopText));

        PresetDescription = preset switch
        {
            UserPreset.Cool => "Siêu mát: máy mát & êm nhất — giữ các mục an toàn của Cân bằng, tắt Turbo Boost CPU khi cắm sạc (laptop), và tự hoàn tác các mục làm nóng máy nếu đã áp dụng trước đó (High Performance, Core Unparking, Timer 0.5 ms, GPU Max Perf, PCIe ASPM Off). FPS có thể giảm ở game nặng CPU.",
            UserPreset.Balanced => "Cân bằng (Balanced FPS): Tối ưu FPS & 1% Low an toàn (Windowed Opt, GameDVR Off, VisualFX/DWM Off, Background Bloat Off, Shader Cache, Power Plan chuẩn kiến trúc CPU). Nếu đang dùng Siêu mát, Turbo Boost CPU được bật lại.",
            UserPreset.Competitive => "Esports (Max FPS): Tối ưu triệt để FPS & 1% Low (thêm Core Unparking cho desktop phù hợp, Win11 Global Timer, GPU Power Max Perf / AMD ULPS Off, tự tắt HAGS nếu GPU ≤8 GB không có DLSS FG). Một số mục cần khởi động lại. Nếu đang dùng Siêu mát, Turbo Boost CPU được bật lại.",
            _ => "Tùy chỉnh (Custom): Bật/tắt chi tiết từng mục, bao gồm HAGS (kèm cảnh báo VRAM/OBS), MPO, và nhóm Mạng / Ping (không tăng FPS) tách biệt rõ ràng.",
        };

        ApplyPlanToItems();
    }

    /// <summary>Tweak ids that currently have a backup snapshot (= applied by the app and not restored yet).</summary>
    private IReadOnlyCollection<string> BackedUpTweakIds()
    {
        try
        {
            return _app.Orchestrator.Backup.Load()?.Snapshots.Keys.ToList() ?? (IReadOnlyCollection<string>)Array.Empty<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private IReadOnlyList<TweakPlanItem> CurrentPlan() =>
        _profile is null
            ? Array.Empty<TweakPlanItem>()
            : _app.Orchestrator.BuildPlan(_profile, _preset, _preset == UserPreset.Custom ? _customSelection : null);

    private void ApplyPlanToItems()
    {
        var plan = CurrentPlan();
        foreach (var item in Tweaks)
        {
            var p = plan.FirstOrDefault(x => x.Tweak.Id == item.Id);
            if (p is null)
            {
                continue;
            }

            item.IsSupported = p.Supported;
            item.Reason = p.Reason;
            item.IsEditable = _preset == UserPreset.Custom && p.Supported;
            item.IsSelected = p.Selected;
        }

        UpdateSelectionSummary();
    }

    private void UpdateSelectionSummary() => UpdateProgressUi();

    /// <summary>
    /// Recomputes everything that depends on "X/Y optimized" for the selected preset from ONE source
    /// (<see cref="PresetProgress"/>): status chip, tweak list header, hero button, per-item badges and the
    /// "Hạng mục đã tối ưu" row of the Before/After table.
    /// </summary>
    private void UpdateProgressUi()
    {
        var plan = CurrentPlan();
        var awaiting = RebootRequired
            ? new HashSet<string>(_state.PendingRebootTweakIds, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        _presetProgress = PresetProgress.Compute(
            plan,
            id => _currentStates.TryGetValue(id, out var ok) && ok,
            id => awaiting.Contains(id),
            PresetRules.PendingUndo(_preset, BackedUpTweakIds()).Count);

        foreach (var item in Tweaks)
        {
            item.IsAwaitingReboot = awaiting.Contains(item.Id);
        }

        if (!_statesLoaded)
        {
            SelectionSummary = "Đang kiểm tra trạng thái…";
            return;
        }

        SelectionSummary = _presetProgress.Summary;
        StatusText = _presetProgress.StatusText;
        StatusKind = _presetProgress.StatusKind;
        IsFullyOptimized = _presetProgress.IsComplete;
        HeroDoneDetail = BuildHeroDoneDetail();

        if (_baselineSnapshot is not null)
        {
            var before = DiagnosticComparer.Recount(_baselineSnapshot, plan);
            DiagnosticSnapshot? after = null;
            if (_afterSnapshot is not null)
            {
                // "Sau" always reflects the latest known state, identical to the status chip.
                _afterSnapshot = _afterSnapshot with { TweakOptimal = new Dictionary<string, bool>(_currentStates, StringComparer.Ordinal) };
                after = DiagnosticComparer.Recount(_afterSnapshot, plan);
            }

            UpdateMetricsTable(before, after);
        }
    }

    private string BuildHeroDoneDetail()
    {
        var presetLine = $"Preset đang áp dụng: {TweakTexts.PresetName(_preset)}";
        var timeLine = _state.LastAppliedUtc is { } t && HasBackup
            ? $"Tối ưu gần nhất: {t.ToLocalTime():HH:mm · dd/MM/yyyy}"
            : "Máy đã ở trạng thái tối ưu sẵn";
        return $"{presetLine}\n{timeLine}";
    }

    private async Task RefreshStatesAsync()
    {
        if (_profile is null)
        {
            return;
        }

        var profile = _profile;
        var preset = _preset;
        var context = new TweakContext(profile, _app.System.AsReadOnly(), preset, _options, NullLogSink.Instance);
        var items = Tweaks.ToList();
        var states = await Task.Run(() => items.Select(t =>
        {
            try
            {
                return (t, t.Tweak.GetCurrentState(context));
            }
            catch (Exception ex)
            {
                return (t, new TweakState(false, "Không đọc được: " + ex.Message));
            }
        }).ToList());

        _currentStates.Clear();
        foreach (var (item, state) in states)
        {
            item.StateText = state.Summary;
            item.IsOptimal = state.IsOptimal && !state.IsStateless;
            if (item.IsSupported && !item.IsStateless)
            {
                _currentStates[item.Id] = item.IsOptimal;
            }
        }

        _statesLoaded = true;
        UpdateProgressUi();
        await CheckPowerDriftAsync();
    }

    // ---------------------------------------------------------------- diagnostics & health banners

    private Task<DiagnosticSnapshot> CaptureAsync(bool includeNetworkPing = false) =>
        _app.Diagnostics.CaptureAsync(_profile!, CurrentPlan(), _preset, _options, includeNetworkPing);

    private async Task CaptureAfterAsync(bool includeNetworkPing = false)
    {
        if (_profile is null)
        {
            return;
        }

        var wasBusy = IsBusy;
        IsBusy = true;
        BusyText = includeNetworkPing ? "Đang đo chỉ số & Ping 1.1.1.1…" : "Đang đo lại chỉ số FPS & hệ thống…";
        try
        {
            var after = await CaptureAsync(includeNetworkPing);
            _latestSnapshot = after;
            _afterSnapshot = after;
            _baselineSnapshot ??= after;
            UpdateMetricsTable(_baselineSnapshot, after);
            UpdateFpsHealthBanner(after);
            RefreshBoostStatus();
            await RefreshStatesAsync();
        }
        finally
        {
            IsBusy = wasBusy;
            if (!wasBusy)
            {
                BusyText = string.Empty;
            }
        }
    }

    private void UpdateMetricsTable(DiagnosticSnapshot before, DiagnosticSnapshot? after)
    {
        var compared = DiagnosticComparer.Compare(before, after);
        if (Metrics.Count == compared.Count && Metrics.Select((m, i) => m.Key == compared[i].Key).All(match => match))
        {
            for (var i = 0; i < compared.Count; i++)
            {
                Metrics[i].ApplyFrom(compared[i]);
            }

            return;
        }

        Metrics.Clear();
        foreach (var row in compared)
        {
            Metrics.Add(new MetricRow(row));
        }
    }

    private void UpdateFpsHealthBanner(DiagnosticSnapshot snap)
    {
        // 1. VBS / Memory Integrity (Read-Only Advisory)
        HasVbsWarning = snap.VbsRunning || snap.HvciRunning;
        VbsStateKind = HasVbsWarning ? "warn" : "ok";
        VbsHeadline = snap.VbsStatusText;
        VbsToolTip = snap.VbsAdvisoryText;
        VbsDetail = HasVbsWarning
            ? "Benchmark công khai: thường giảm 0–10% FPS (trung bình ~5%, Tom's Hardware), nhiều game gần như không đổi. Cảnh báo: FACEIT AC có thể yêu cầu Memory Integrity, Riot Vanguard báo VAN: RESTRICTION 5 khi HVCI tắt — chỉ tắt thủ công trong Windows Security nếu không chơi các game này."
            : "Không hao hụt FPS từ VBS / Memory Integrity. Nếu chơi FACEIT AC hoặc Valorant gặp yêu cầu bảo mật, hãy bật lại Core Isolation trong Windows Security.";

        // 2. HAGS + VRAM Smart Verdict
        HagsHeadline = snap.HagsVerdictText;
        var gpu = _profile?.PrimaryGpu;
        var lowVram = gpu is not null && HardwareRules.HagsRiskLowVram(gpu);
        var dlssFg = gpu is not null && HardwareRules.SupportsDlssFrameGen(gpu);
        var supportsHags = gpu is not null && HardwareRules.SupportsHags(gpu);
        var vramText = snap.PrimaryGpuVramMb > 0
            ? $"{Math.Round(snap.PrimaryGpuVramMb / 1024.0, MidpointRounding.AwayFromZero):0} GB VRAM"
            : "VRAM chưa rõ";

        if (snap.HagsEnabled == true)
        {
            if (lowVram)
            {
                HagsStateKind = "warn";
                HagsDetail = $"GPU {vramText} (≤8 GB): HAGS gần như không tăng FPS, có báo cáo làm tăng VRAM và OBS khuyên tắt khi lỗi quay/stream. Chỉ bắt buộc cho DLSS Frame Generation (RTX 40/50).";
            }
            else if (!supportsHags)
            {
                HagsStateKind = "warn";
                HagsDetail = $"GPU hiện tại ({vramText}) không khuyến nghị HAGS — dễ gây stutter hoặc lag OBS. Nên tắt nếu không dùng DLSS Frame Gen.";
            }
            else if (dlssFg)
            {
                HagsStateKind = "ok";
                HagsDetail = $"Phù hợp cho DLSS 3/4 Frame Gen ({vramText}, RTX 40/50). Không tăng FPS thô; cân nhắc tắt nếu stream/quay OBS bị rớt khung hình.";
            }
            else
            {
                HagsStateKind = "info";
                HagsDetail = $"HAGS (~0% FPS thô, {vramText}) chỉ bắt buộc cho DLSS 3/4 Frame Gen (RTX 40/50). Tắt nếu thấy tụt 1% Low hoặc lag OBS.";
            }
        }
        else if (snap.HagsEnabled == false)
        {
            HagsStateKind = "ok";
            HagsDetail = dlssFg && !lowVram
                ? $"Đang TẮT ({vramText}) — ổn định 1% Low & OBS. Chỉ cần bật lại trong mục Tùy chỉnh nếu bạn dùng DLSS 3/4 Frame Gen."
                : $"Đang TẮT ({vramText}) — tối ưu cho 1% Low FPS & stream OBS (đặc biệt trên GPU ≤8 GB VRAM).";
        }
        else
        {
            HagsStateKind = "info";
            HagsDetail = $"Mặc định Windows ({vramText}). HAGS có thể hại 1% Low trên GPU ≤8 GB / OBS và chỉ cần cho DLSS 3/4 Frame Gen (RTX 40/50).";
        }

        // 3. Active Background GPU/RAM Hogs
        if (snap.BackgroundHogCount > 0)
        {
            BgHogsStateKind = "warn";
            BgHogsHeadline = $"{snap.BackgroundHogCount} ứng dụng nền nặng · {snap.BackgroundHogRamMb / 1024.0:0.00} GB RAM";
            var preview = snap.ActiveHogNames.Take(5).ToList();
            var more = snap.ActiveHogNames.Count > preview.Count ? $" (+{snap.ActiveHogNames.Count - preview.Count})" : string.Empty;
            BgHogsDetail = preview.Count > 0
                ? $"Đang chạy: {string.Join(", ", preview)}{more}. Đóng bớt trước khi vào trận hoặc bật Gaming Boost để tự hạ ưu tiên."
                : "Đang có ứng dụng nền chiếm nhiều RAM/GPU. Đóng bớt hoặc bật Gaming Boost.";
            BgHogsToolTip = snap.ActiveHogNames.Count > 0
                ? "Các ứng dụng nền nặng đang chạy:\n• " + string.Join("\n• ", snap.ActiveHogNames)
                : BgHogsDetail;
        }
        else
        {
            BgHogsStateKind = "ok";
            BgHogsHeadline = "Sạch · Không có ứng dụng nền nặng";
            BgHogsDetail = "Không phát hiện trình duyệt / overlay / ứng dụng nền ngốn GPU hoặc RAM bất thường.";
            BgHogsToolTip = BgHogsDetail;
        }
    }

    private void RefreshBoostStatus()
    {
        var isWin11 = _profile?.Os.IsWindows11 == true;
        var globalTimerOn = _app.Boost.IsActive
            ? _app.Boost.IsGlobalTimerResolutionActive
            : (_latestSnapshot?.GlobalTimerResolutionEnabled ?? _profile?.GlobalTimerResolutionEnabled ?? false);

        if (!_app.Boost.IsActive)
        {
            BoostTimerStatusKind = "idle";
            BoostTimerStatusText = "Timer 0.5 ms: Đang tắt (tự kích hoạt khi bật Gaming Boost & cắm sạc)";
            BoostProcessStatusKind = "idle";
            BoostProcessStatusText = "Game đang boost: — · Hạ ưu tiên nền: 0";
        }
        else
        {
            if (_app.Boost.IsTimerSkippedOnBattery)
            {
                BoostTimerStatusKind = "warn";
                BoostTimerStatusText = "⚠ Timer 0.5 ms: Tạm bỏ qua do đang dùng pin (cắm sạc AC để tự bật lại)";
            }
            else if (_app.Boost.IsTimerHeld)
            {
                BoostTimerStatusKind = "ok";
                BoostTimerStatusText = globalTimerOn
                    ? "✓ Timer 0.5 ms: Đang giữ (Win11 GlobalTimerResolutionRequests: Bật)"
                    : "✓ Timer 0.5 ms: Đang giữ (AC)";
            }
            else
            {
                BoostTimerStatusKind = "warn";
                BoostTimerStatusText = "Timer 0.5 ms: Không đặt được — vẫn chạy dọn Standby & ưu tiên game";
            }

            var purgeSuffix = _app.Boost.PurgeCount > 0 ? $" · Đã dọn Standby: {_app.Boost.PurgeCount} lần" : string.Empty;
            if (!EnableProcessBoost)
            {
                BoostProcessStatusKind = "idle";
                BoostProcessStatusText = $"Ưu tiên CPU game: Đang tắt{purgeSuffix}";
            }
            else if (!string.IsNullOrWhiteSpace(_app.Boost.BoostedGameName))
            {
                BoostProcessStatusKind = "ok";
                BoostProcessStatusText = $"Đang boost: {_app.Boost.BoostedGameName} · Hạ ưu tiên: {_app.Boost.ThrottledHogCount} app nền{purgeSuffix}";
            }
            else
            {
                BoostProcessStatusKind = "idle";
                BoostProcessStatusText = $"Đang chờ game toàn màn hình… · Hạ ưu tiên nền: {_app.Boost.ThrottledHogCount}{purgeSuffix}";
            }
        }

        ShowWin11TimerHint = isWin11 && !globalTimerOn;
        BoostWin11TimerHint = ShowWin11TimerHint
            ? "Gợi ý Windows 11: bật mục 'Timer Resolution toàn cục' (GlobalTimerResolutionRequests) + khởi động lại để 0.5 ms có hiệu lực cho game."
            : string.Empty;
    }

    // ---------------------------------------------------------------- helpers

    private void FillHardware(HardwareProfile p)
    {
        string Short(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

        var cpuTags = new List<string>();
        if (p.Cpu.IsHybrid)
        {
            cpuTags.Add("Hybrid P/E");
        }

        if (p.Cpu.IsX3D)
        {
            cpuTags.Add(p.Cpu.IsDualCcdX3D ? "X3D 2-CCD" : "X3D");
        }

        Hardware[0].Value = Short(p.Cpu.Name.Replace("(R)", string.Empty).Replace("(TM)", string.Empty), 34)
            + (cpuTags.Count > 0 ? $" · {string.Join(", ", cpuTags)}" : string.Empty);

        var gpuName = p.PrimaryGpu?.Name ?? "Không xác định";
        var vramTag = p.PrimaryGpuVramMb > 0
            ? $" · {Math.Round(p.PrimaryGpuVramMb / 1024.0, MidpointRounding.AwayFromZero):0} GB"
            : string.Empty;
        Hardware[1].Value = Short(gpuName, 26) + vramTag;

        Hardware[2].Value = $"{p.RamTotalMb / 1024.0:0} GB";
        Hardware[3].Value = p.Disks.Count == 0
            ? "Không xác định"
            : string.Join(" + ", p.Disks.Select(d => d.MediaType switch
            {
                DiskMediaType.Nvme => "NVMe",
                DiskMediaType.Ssd => "SSD",
                DiskMediaType.Hdd => "HDD",
                _ => "?",
            }).GroupBy(x => x).Select(g => g.Count() > 1 ? $"{g.Count()}×{g.Key}" : g.Key));
        Hardware[4].Value = p.ActiveNetwork is null
            ? "Không có kết nối"
            : $"{(p.ActiveNetwork.Type == NicType.Wifi ? "Wi-Fi" : p.ActiveNetwork.Type == NicType.Ethernet ? "Ethernet" : "Khác")} · {(p.ActiveNetwork.SpeedMbps > 0 ? p.ActiveNetwork.SpeedMbps + " Mbps" : Short(p.ActiveNetwork.Description, 22))}";
        Hardware[5].Value = p.IsLaptop ? (p.OnBattery ? "Laptop · đang dùng pin" : "Laptop · cắm sạc") : "Desktop · AC";
        Hardware[6].Value = $"{(p.Os.IsWindows11 ? "11" : "10")} {p.Os.DisplayVersion} ({p.Os.Build})".Trim();
    }

    private void OnLog(LogEntry entry)
    {
        if (entry.Level == LogLevel.Debug)
        {
            return;
        }

        _dispatcher.InvokeAsync(() =>
        {
            Logs.Add(new LogLineViewModel(entry));
            while (Logs.Count > MaxLogLines)
            {
                Logs.RemoveAt(0);
            }
        });
    }

    private void OnError(Exception ex)
    {
        _app.Log.Error("Lỗi: " + ex.Message);
        IsBusy = false;
        BusyText = string.Empty;
        MessageBox.Show(ex.Message, Res("Str.AppTitle"), MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch
        {
            // Explorer unavailable: ignore.
        }
    }

    private static string Res(string key) => Application.Current?.TryFindResource(key) as string ?? key;
}
