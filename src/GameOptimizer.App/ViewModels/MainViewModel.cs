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
using GameOptimizer.Tweaks.Cpu;
using GameOptimizer.Tweaks.Gpu;
using GameOptimizer.Tweaks.Memory;
using GameOptimizer.Tweaks.Network;
using Microsoft.Win32;

namespace GameOptimizer.UI.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private const int MaxLogLines = 3000;
    private const string GameGpuPrefTweakId = "gpu.gamepref";
    private const string VbsToggleTweakId = "sys.vbs.off";
    private const string SearchServiceName = "WSearch";

    private readonly Dispatcher _dispatcher;
    private readonly AppServices _app;
    private readonly TweakOptions _options = new();

    private HardwareProfile? _profile;
    private DiagnosticSnapshot? _baselineSnapshot;
    private DiagnosticSnapshot? _latestSnapshot;
    private UserPreset _preset = UserPreset.Balanced;
    private HashSet<string> _customSelection = new(StringComparer.Ordinal);
    private bool _applyingPlanToItems;
    private bool _isBusy = true;
    private string _busyText = "Đang quét phần cứng…";
    private double _progress;
    private string _statusText = "Đang khởi động…";
    private string _statusKind = "idle";
    private bool _createRestorePoint = true;
    private bool _isBoostOn;
    private bool _enableProcessBoost;
    private bool _enableBackgroundThrottle;
    private bool _enableCpuSetPinning;
    private bool _enableTimerResolution;
    private bool _enableAutoStandbyPurge;
    private bool _enableServicePause;
    private bool _isHardwareAdvisoriesExpanded = true;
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
    private IReadOnlyCollection<string> _cachedBackedUpIds = Array.Empty<string>();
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
    private string _thermalStateKind = "idle";
    private string _thermalHeadline = "Đang đo nhiệt độ CPU & GPU…";
    private string _thermalDetail = string.Empty;
    private string _thermalToolTip = string.Empty;
    private bool _isThermalThrottling;
    private string _thermalAlertBannerText = string.Empty;
    private bool _enableThermalAlerts = true;

    // Runtime Gaming Boost live status
    private string _boostProcessStatusText = "Gaming Boost đang tắt.";
    private string _boostProcessStatusKind = "idle";
    private string _boostRuntimeDetailsText = string.Empty;

    public MainViewModel(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _app = ServiceFactory.CreateWindows(new CallbackLogSink(OnLog));
        _state = _app.StateStore.Load();
        _autoStartGamingBoost = _state.AutoStartGamingBoost;
        _closeToTray = _state.CloseToTray;
        _app.Boost.EnableProcessBoost = _enableProcessBoost = _state.EnableGameProcessPriority;
        _app.Boost.EnableBackgroundThrottle = _enableBackgroundThrottle = _state.EnableMeasuredBackgroundThrottle;
        _app.Boost.EnableCpuSetPinning = _enableCpuSetPinning = _state.EnableCpuSetPinning;
        _app.Boost.EnableTimerResolution = _enableTimerResolution = _state.EnableTimerResolution;
        _app.Boost.EnableAutoStandbyPurge = _enableAutoStandbyPurge = _state.EnableAutoStandbyPurge;
        _app.Boost.EnableServicePause = _enableServicePause = _state.EnableServicePause;
        _app.Boost.EnableAfterburnerAutoProfile = _enableAfterburnerAutoProfile = _state.EnableAfterburnerAutoProfile;
        _app.Boost.AfterburnerGameProfile = _afterburnerGameProfile = Math.Clamp(_state.AfterburnerGameProfile, 1, 5);
        _app.Boost.AfterburnerIdleProfile = _afterburnerIdleProfile = _state.AfterburnerIdleProfile is >= 1 and <= 5 ? _state.AfterburnerIdleProfile : 0;
        _app.ThermalMonitor.Enabled = _enableThermalAlerts = _state.EnableThermalAlerts;

        _app.ThermalMonitor.SnapshotUpdated += (_, snap) => _dispatcher.InvokeAsync(() => ApplyThermalSnapshot(snap));
        _app.ThermalMonitor.ThrottleAlertRaised += (_, snap) => _dispatcher.InvokeAsync(() =>
        {
            if (_enableThermalAlerts)
            {
                ThermalAlertRaised?.Invoke(this, ("Cảnh báo quá nhiệt / bóp xung!", $"{snap.Headline}\n{snap.Advisory}"));
            }
        });

        _app.Boost.StateChanged += (_, _) => _dispatcher.InvokeAsync(() =>
        {
            _suppressBoostSetter = true;
            IsBoostOn = _app.Boost.IsActive;
            _suppressBoostSetter = false;

            if (_state.WSearchPausedByApp != _app.Boost.IsSearchServicePaused)
            {
                _state.WSearchPausedByApp = _app.Boost.IsSearchServicePaused;
                SaveState();
            }

            RefreshBoostStatus();
            if (_statesLoaded)
            {
                RefreshBoostMetricsInTable();
            }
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
                if (!_applyingPlanToItems && e.PropertyName == nameof(TweakItemViewModel.IsSelected) && _preset == UserPreset.Custom)
                {
                    if (item.IsSelected)
                    {
                        _customSelection.Add(item.Id);

                        // Mutual exclusion: enabling one HAGS direction automatically unchecks the opposite one.
                        if (item.Id is HagsTweak.TweakId or HagsOffTweak.TweakId)
                        {
                            var oppositeId = item.Id == HagsTweak.TweakId ? HagsOffTweak.TweakId : HagsTweak.TweakId;
                            var opposite = Tweaks.FirstOrDefault(t => t.Id == oppositeId);
                            if (opposite is { IsSelected: true })
                            {
                                _applyingPlanToItems = true;
                                try
                                {
                                    opposite.IsSelected = false;
                                    _customSelection.Remove(oppositeId);
                                }
                                finally
                                {
                                    _applyingPlanToItems = false;
                                }
                            }
                        }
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
        RestoreCommand = new AsyncRelayCommand(_ => RestoreAsync(), OnError, _ => !IsBusy && _profile is not null && CanRestore);
        RefreshMetricsCommand = new AsyncRelayCommand(_ => CaptureAfterAsync(includeNetworkPing: false), OnError, _ => !IsBusy && _profile is not null);
        MeasurePingCommand = new AsyncRelayCommand(_ => CaptureAfterAsync(includeNetworkPing: true), OnError, _ => !IsBusy && _profile is not null);
        PurgeCommand = new AsyncRelayCommand(_ => QuickAsync(StandbyPurgeTweak.TweakId), OnError, _ => !IsBusy && _profile is not null);
        FlushCommand = new AsyncRelayCommand(_ => QuickAsync(NetFlushTweak.TweakId), OnError, _ => !IsBusy && _profile is not null);
        DnsCommand = new AsyncRelayCommand(p => SetDnsAsync(p as string), OnError, _ => !IsBusy && _profile is not null);
        AddGameExeCommand = new AsyncRelayCommand(_ => AddGameExecutablesAsync(), OnError, _ => !IsBusy && _profile is not null);
        RemoveGameExeCommand = new AsyncRelayCommand(p => RemoveGameExecutableAsync(p as string), OnError, _ => !IsBusy);
        ApplyGameGpuPrefCommand = new AsyncRelayCommand(
            _ => QuickAsync(GameGpuPrefTweakId),
            OnError,
            _ => !IsBusy && _profile is not null && GameExecutables.Count > 0 && _app.Catalog.Any(t => t.Id == GameGpuPrefTweakId));
        OpenLogFolderCommand = new RelayCommand(_ => OpenFolder(_app.LogDirectory));
        ClearLogCommand = new RelayCommand(_ => Logs.Clear());
        ToggleLogCommand = new RelayCommand(_ => IsLogExpanded = !IsLogExpanded);
        ToggleHardwareAdvisoriesCommand = new RelayCommand(_ => IsHardwareAdvisoriesExpanded = !IsHardwareAdvisoriesExpanded);

        RefreshBoostStatus();
    }

    // ---------------------------------------------------------------- collections

    public ObservableCollection<HardwareChip> Hardware { get; }

    public ObservableCollection<TweakItemViewModel> Tweaks { get; } = new();

    public ObservableCollection<MetricRow> Metrics { get; }

    public ObservableCollection<GameExecutableItem> GameExecutables { get; } = new();

    public ObservableCollection<string> HardwareAdvisories { get; } = new();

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

    public ICommand ToggleHardwareAdvisoriesCommand { get; }

    // ---------------------------------------------------------------- BIOS / Hardware Bottleneck Advisories

    public bool HasHardwareAdvisories => HardwareAdvisories.Count > 0;

    public string HardwareAdvisoriesHeader =>
        $"⚠ Cảnh báo cấu hình phần cứng / BIOS ảnh hưởng FPS ({HardwareAdvisories.Count})";

    public bool IsHardwareAdvisoriesExpanded
    {
        get => _isHardwareAdvisoriesExpanded;
        set => Set(ref _isHardwareAdvisoriesExpanded, value);
    }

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

    public event EventHandler<(string Title, string Message)>? ThermalAlertRaised;

    /// <summary>"idle" | "ok" | "warn" | "danger"</summary>
    public string ThermalStateKind
    {
        get => _thermalStateKind;
        private set => Set(ref _thermalStateKind, value);
    }

    public string ThermalHeadline
    {
        get => _thermalHeadline;
        private set => Set(ref _thermalHeadline, value);
    }

    public string ThermalDetail
    {
        get => _thermalDetail;
        private set => Set(ref _thermalDetail, value);
    }

    public string ThermalToolTip
    {
        get => _thermalToolTip;
        private set => Set(ref _thermalToolTip, value);
    }

    public bool IsThermalThrottling
    {
        get => _isThermalThrottling;
        private set => Set(ref _isThermalThrottling, value);
    }

    public string ThermalAlertBannerText
    {
        get => _thermalAlertBannerText;
        private set => Set(ref _thermalAlertBannerText, value);
    }

    public bool EnableThermalAlerts
    {
        get => _enableThermalAlerts;
        set
        {
            if (Set(ref _enableThermalAlerts, value))
            {
                _app.ThermalMonitor.Enabled = value;
                _state.EnableThermalAlerts = value;
                SaveState();
            }
        }
    }

    public ICommand ResetThermalPeaksCommand => _resetThermalPeaksCommand ??= new RelayCommand(_ => _app.ThermalMonitor.ResetPeaks());

    private ICommand? _resetThermalPeaksCommand;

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
            RefreshBoostMetricsInTable();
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
                _state.EnableGameProcessPriority = value;
                SaveState();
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
                _state.EnableMeasuredBackgroundThrottle = value;
                SaveState();
                RefreshBoostStatus();
            }
        }
    }

    public bool EnableCpuSetPinning
    {
        get => _enableCpuSetPinning;
        set
        {
            if (Set(ref _enableCpuSetPinning, value))
            {
                _app.Boost.EnableCpuSetPinning = value;
                _state.EnableCpuSetPinning = value;
                SaveState();
                RefreshBoostStatus();
            }
        }
    }

    public bool IsTimerResolutionToggleEnabled =>
        !(_profile is { Os.Build: >= 22000 } && !(_latestSnapshot?.GlobalTimerResolutionEnabled ?? _profile.GlobalTimerResolutionEnabled));

    public string TimerToggleLabel =>
        IsTimerResolutionToggleEnabled ? Res("Str.Tools.TimerRes") : Res("Str.Tools.TimerResNeedGlobal");

    public bool EnableTimerResolution
    {
        get => _enableTimerResolution;
        set
        {
            if (Set(ref _enableTimerResolution, value))
            {
                _app.Boost.EnableTimerResolution = value;
                _state.EnableTimerResolution = value;
                SaveState();
                RefreshBoostStatus();
                if (IsBoostOn)
                {
                    RefreshBoostMetricsInTable();
                }
            }
        }
    }

    public bool EnableAutoStandbyPurge
    {
        get => _enableAutoStandbyPurge;
        set
        {
            if (Set(ref _enableAutoStandbyPurge, value))
            {
                _app.Boost.EnableAutoStandbyPurge = value;
                _state.EnableAutoStandbyPurge = value;
                SaveState();
                RefreshBoostStatus();
            }
        }
    }

    public bool EnableServicePause
    {
        get => _enableServicePause;
        set
        {
            if (Set(ref _enableServicePause, value))
            {
                _app.Boost.EnableServicePause = value;
                _state.EnableServicePause = value;
                SaveState();
                RefreshBoostStatus();
            }
        }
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

    public string BoostRuntimeDetailsText
    {
        get => _boostRuntimeDetailsText;
        private set
        {
            if (Set(ref _boostRuntimeDetailsText, value))
            {
                OnPropertyChanged(nameof(HasBoostRuntimeDetails));
            }
        }
    }

    public bool HasBoostRuntimeDetails => !string.IsNullOrEmpty(_boostRuntimeDetailsText);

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
        private set
        {
            if (Set(ref _hasBackup, value))
            {
                OnPropertyChanged(nameof(CanRestore));
            }
        }
    }

    public bool CanRestore => HasBackup || _state.DeferredRevertTweakIds.Count > 0;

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
            NotifyTimerToggleAvailability();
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
                _app.Log.Info("Phát hiện VBS hoặc Memory Integrity đang chạy. Xem trạng thái bảo mật trong phần chẩn đoán.");
            }

            _app.ThermalMonitor.IsLaptop = _profile.IsLaptop;
            _app.ThermalMonitor.HasNvidiaGpu = _profile.Gpus.Any(g => g.Vendor == GpuVendor.Nvidia);
            _app.ThermalMonitor.TurboDisabledByCoolPreset = startPreset == UserPreset.Cool;
            _app.ThermalMonitor.Start();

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
            NotifyTimerToggleAvailability();
            UpdateMetricsTable(before, after: null);
            UpdateFpsHealthBanner(before);
            if (before.HardwareAdvisories.Count > 0)
            {
                _app.Log.Warn($"Phát hiện {before.HardwareAdvisories.Count} cảnh báo phần cứng / BIOS — xem chi tiết ở thanh cảnh báo phía trên.");
            }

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

        var boot = RebootTracker.CurrentBootTimeUtc();
        var loadedBackupIds = await RefreshBackedUpTweakIdsCacheAsync();
        if (_state.SchemaVersion < AppState.CurrentSchemaVersion && loadedBackupIds is not null
            && AppStateRecorder.HealPresetSwitchRebootFlags(_state, loadedBackupIds, boot))
        {
            _app.Log.Info("Hạ chế độ (Esports → Cân bằng / Siêu mát) không cần khởi động lại: mục đã gỡ sẽ tự hết hiệu lực ở lần khởi động lại máy tới.");
        }

        if (_state.WSearchPausedByApp)
        {
            var sc = _app.System.ServiceController;
            var recovered = await Task.Run(() =>
            {
                try
                {
                    return sc.Start(SearchServiceName, TimeSpan.FromSeconds(5));
                }
                catch
                {
                    return false;
                }
            });
            _state.WSearchPausedByApp = false;
            _app.Log.Info(recovered
                ? "Phục hồi sau phiên tắt đột ngột: đã khởi động lại dịch vụ Windows Search (WSearch)."
                : "Phát hiện cờ tạm dừng WSearch từ phiên trước (đã xóa cờ; WSearch đã chạy hoặc bị tắt bởi người dùng).");
        }

        var status = RebootTracker.Evaluate(_state, boot, out var changed);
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
        _app.Boost.SetCustomGameProcesses(names);
    }

    private void ApplyRebootStatus(RebootStatus status)
    {
        RebootRequired = status == RebootStatus.Pending;
        RebootCompleted = status == RebootStatus.Completed;
        OnPropertyChanged(nameof(CanRestore));
        CommandManager.InvalidateRequerySuggested();

        var names = _state.PendingRebootTweakIds
            .Select(id => _app.Catalog.FirstOrDefault(t => t.Id == id)?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();
        RebootBannerText = names.Count > 0
            ? $"Cần khởi động lại máy để hoàn tất thay đổi cho {names.Count} mục: {string.Join(", ", names)}."
            : Res("Str.Reboot.Banner");

        var when = _state.LastAppliedUtc is { } t ? $" · tối ưu lúc {t.ToLocalTime():HH:mm dd/MM/yyyy}" : string.Empty;
        RebootCompletedText = $"✓ Đã hoàn tất thay đổi sau khi khởi động lại{when}.";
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
        _app.Dispose();
        _state.WSearchPausedByApp = _app.Boost.IsSearchServicePaused;
        AppStateRecorder.CaptureOptions(_state, _options);
        SaveState();
    }

    // ---------------------------------------------------------------- actions

    private async Task RunAsync(bool dryRun)
    {
        if (_profile is null)
        {
            return;
        }

        IsBusy = true;
        Progress = 0;
        IsLogExpanded = true;
        try
        {
            var profile = await RefreshRuntimeProfileAsync(_profile);
            var preset = _preset;
            var plan = CurrentPlan();
            var selected = plan.Where(p => p.Selected).ToList();
            var pendingUndo = PendingUndoIds();
            if (selected.Count == 0 && pendingUndo.Count == 0)
            {
                MessageBox.Show("Chưa có hạng mục nào được chọn.", Res("Str.AppTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!dryRun && selected.Any(p => p.Tweak.RiskLevel == RiskLevel.Advanced))
            {
                var names = string.Join("\n• ", selected.Where(p => p.Tweak.RiskLevel == RiskLevel.Advanced).Select(p => p.Tweak.Name));
                var answer = MessageBox.Show(
                    $"Bạn đã chọn hạng mục CHUYÊN SÂU:\n• {names}\n\nLưu ý: Một số mục có đánh đổi về Anti-Cheat (Vanguard / FACEIT AC), bảo mật hoặc độ ổn định và cần khởi động lại để có hiệu lực. Mọi thay đổi đều được sao lưu và có thể khôi phục 100%. Bạn chắc chắn muốn tiếp tục?",
                    Res("Str.AppTitle"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            _options.ForceVbsWithAntiCheat = false;
            if (!dryRun && selected.Any(p => p.Tweak.Id == VbsToggleTweakId))
            {
                var detectedAntiCheats = await Task.Run(() =>
                {
                    var found = new List<string>();
                    var sc = _app.System.ServiceController;
                    if (sc.Exists("vgc") || sc.Exists("vgk"))
                    {
                        found.Add("Riot Vanguard (Valorant / LoL)");
                    }

                    if (sc.Exists("FACEIT"))
                    {
                        found.Add("FACEIT Anti-Cheat");
                    }

                    return found;
                });

                if (detectedAntiCheats.Count > 0)
                {
                    var acAnswer = MessageBox.Show(
                        $"CẢNH BÁO ANTI-CHEAT — Phát hiện trên máy:\n• {string.Join("\n• ", detectedAntiCheats)}\n\nTắt VBS / Memory Integrity (HVCI) có thể khiến FACEIT AC từ chối chạy và Riot Vanguard báo lỗi VAN: RESTRICTION!\n\nBạn vẫn chắc chắn muốn tắt VBS / HVCI?",
                        Res("Str.AppTitle"),
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);
                    if (acAnswer != MessageBoxResult.Yes)
                    {
                        return;
                    }

                    _options.ForceVbsWithAntiCheat = true;
                }
            }

            if (!dryRun)
            {
                NoteWiFiFixSession(
                    selected.Select(p => p.Tweak.Id).Concat(pendingUndo),
                    restoring: false);
            }

            var progress = new Progress<RunProgress>(p =>
            {
                Progress = p.Total == 0 ? 0 : p.Index * 100.0 / p.Total;
                BusyText = $"{p.Index}/{p.Total} · {p.Text}";
            });

            var report = await _app.Orchestrator.ApplyAsync(
                profile,
                preset,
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
            await RefreshBackedUpTweakIdsCacheAsync();
            AppStateRecorder.RecordApply(_state, report, preset, _customSelection, _options, DateTime.UtcNow);
            RecordPowerFingerprint(
                selected.Select(p => p.Tweak.Id),
                report.Results.Where(r => r.Outcome == TweakOutcome.Reverted).Select(r => r.TweakId));
            ApplyRebootStatus(RebootTracker.Evaluate(_state, RebootTracker.CurrentBootTimeUtc(), out _));
            SaveState();
            LastRunText = $"Đã áp dụng {report.Count(TweakOutcome.Applied)} · dọn dẹp {report.Count(TweakOutcome.Executed)} · sẵn tối ưu {report.Count(TweakOutcome.AlreadyOptimal)} · lỗi {report.Count(TweakOutcome.Failed)}";
            await CaptureAfterAsync(includeNetworkPing: false);
        }
        finally
        {
            _options.ForceVbsWithAntiCheat = false;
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

        if (!CanRestore)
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

        IsBusy = true;
        IsLogExpanded = true;
        try
        {
            var profile = await RefreshRuntimeProfileAsync(_profile);
            if (IsBoostOn)
            {
                IsBoostOn = false;
            }

            NoteWiFiFixSession(BackedUpTweakIds(), restoring: true);
            var progress = new Progress<RunProgress>(p =>
            {
                Progress = p.Total == 0 ? 0 : p.Index * 100.0 / p.Total;
                BusyText = $"Khôi phục {p.Index}/{p.Total} · {p.Text}";
            });
            var report = await _app.Orchestrator.RestoreAsync(profile, progress, _options);
            HasBackup = _app.Orchestrator.Backup.HasBackup;
            await RefreshBackedUpTweakIdsCacheAsync();
            AppStateRecorder.RecordRestore(_state, report, HasBackup, _app.Catalog, _options, DateTime.UtcNow);
            RecordPowerFingerprint(Array.Empty<string>(), report.Results.Where(r => r.Outcome == TweakOutcome.Reverted).Select(r => r.TweakId));
            ApplyRebootStatus(RebootTracker.Evaluate(_state, RebootTracker.CurrentBootTimeUtc(), out _));
            SaveState();
            LastRunText = $"Đã khôi phục {report.Count(TweakOutcome.Reverted)} hạng mục · lỗi {report.Count(TweakOutcome.Failed)}";
            await CaptureAfterAsync(includeNetworkPing: false);
        }
        finally
        {
            _options.ForceVbsWithAntiCheat = false;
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
            var profile = await RefreshRuntimeProfileAsync(_profile);
            NoteWiFiFixSession(new[] { tweakId }, restoring: false);
            var report = await _app.Orchestrator.ApplySingleAsync(tweakId, profile, _preset, _options);
            HasBackup = _app.Orchestrator.Backup.HasBackup;
            await RefreshBackedUpTweakIdsCacheAsync();
            RecordPowerFingerprint(
                report.Results.Where(r => r.Outcome == TweakOutcome.Applied).Select(r => r.TweakId),
                report.Results.Where(r => r.Outcome == TweakOutcome.Reverted).Select(r => r.TweakId));
            AppStateRecorder.RecordQuickApply(_state, report, _options, DateTime.UtcNow);
            ApplyRebootStatus(RebootTracker.Evaluate(_state, RebootTracker.CurrentBootTimeUtc(), out _));
            LastRunText = $"{tweak.Name} · {report.Results.FirstOrDefault()?.Message}";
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
        if (_profile is not null)
        {
            _app.ThermalMonitor.TurboDisabledByCoolPreset = preset == UserPreset.Cool
                || (_currentStates.TryGetValue(LaptopCoolTweak.TweakId, out var coolOn) && coolOn);
        }

        OnPropertyChanged(nameof(IsCool));
        OnPropertyChanged(nameof(IsBalanced));
        OnPropertyChanged(nameof(IsCompetitive));
        OnPropertyChanged(nameof(IsCustom));
        OnPropertyChanged(nameof(HeroTopText));
        OnPropertyChanged(nameof(HeroDoneTopText));

        PresetDescription = preset switch
        {
            UserPreset.Cool => "Siêu mát = Cân bằng + tắt Turbo Boost CPU khi cắm sạc (laptop): máy mát & êm nhất, game nặng CPU có thể giảm FPS. Tự gỡ các mục chỉ dành cho Esports nếu đang bật — không cần khởi động lại.",
            UserPreset.Balanced => "Cân bằng: tinh chỉnh Windows an toàn (GameDVR, Tối ưu Game Cửa sổ, hiệu ứng giao diện, MMCSS). Khi chuyển từ Siêu mát, app trả Turbo Boost về giá trị gốc.",
            UserPreset.Competitive => "Esports thêm các mục hiệu năng theo phần cứng: Power Plan, Core Parking (desktop), PCIe ASPM và AMD ULPS. Hồ sơ theo game quản lý trong NVIDIA App hoặc Tùy chỉnh.",
            _ => "Tùy chỉnh (Custom): bật/tắt chi tiết từng mục, gồm tác vụ Telemetry định kỳ, NVMe NOPPME, AMD Large Page, NVAPI DRS, ngoại lệ Defender, dịch vụ nền, nén RAM/Large Pages, HAGS, MPO, mạng và các mục Chuyên sâu (VBS/HVCI, CPU Mitigations, Dynamic Tick, IRQ Affinity).",
        };

        ApplyPlanToItems();
    }

    /// <summary>Tweak ids that currently have a backup snapshot (= applied by the app and not restored yet).</summary>
    /// <summary>Items still applied that the selected preset will undo (computed for this hardware).</summary>
    private IReadOnlyList<string> PendingUndoIds() =>
        _profile is null ? Array.Empty<string>() : PresetRules.PendingUndo(_app.Catalog, _profile, _preset, BackedUpTweakIds());

    private IReadOnlyCollection<string> BackedUpTweakIds() => _cachedBackedUpIds;

    private async Task<IReadOnlyCollection<string>?> RefreshBackedUpTweakIdsCacheAsync()
    {
        var loaded = await Task.Run(TryGetBackedUpTweakIds);
        if (loaded is not null)
        {
            _cachedBackedUpIds = loaded;
        }

        return loaded;
    }

    private IReadOnlyCollection<string>? TryGetBackedUpTweakIds()
    {
        try
        {
            return _app.Orchestrator.Backup.Load()?.Snapshots.Keys.ToList() ?? (IReadOnlyCollection<string>)Array.Empty<string>();
        }
        catch
        {
            return null;
        }
    }

    private IReadOnlyList<TweakPlanItem> CurrentPlan() =>
        _profile is null
            ? Array.Empty<TweakPlanItem>()
            : _app.Orchestrator.BuildPlan(_profile, _preset, _preset == UserPreset.Custom ? _customSelection : null);

    private void ApplyPlanToItems()
    {
        var plan = CurrentPlan();
        _applyingPlanToItems = true;
        try
        {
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
        }
        finally
        {
            _applyingPlanToItems = false;
        }

        UpdateSelectionSummary();
    }

    private async Task<HardwareProfile> RefreshRuntimeProfileAsync(HardwareProfile previous)
    {
        var profile = await _app.Hardware.RefreshRuntimeAsync(previous);
        _profile = profile;
        if (profile.PowerSource != previous.PowerSource || profile.ActiveNetwork != previous.ActiveNetwork)
        {
            FillHardware(profile);
            ApplyPlanToItems();
        }

        return profile;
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
            ? _state.PendingRebootTweakIds.Where(id => RebootTracker.IsApplyPending(_state, id)).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        var pendingUndo = PendingUndoIds();
        _presetProgress = PresetProgress.Compute(
            plan,
            id => _currentStates.TryGetValue(id, out var ok) && ok,
            id => awaiting.Contains(id),
            pendingUndo.Count);

        bool WaitingForRestart(string id) => _state.PendingRebootTweakIds.Contains(id)
            || _state.DeferredRevertTweakIds.Contains(id);

        // Both HAGS actions describe the same Windows setting.
        var hagsPending = WaitingForRestart(HagsTweak.TweakId) || WaitingForRestart(HagsOffTweak.TweakId);
        foreach (var item in Tweaks)
        {
            item.WillRestore = pendingUndo.Contains(item.Id);
            item.IsAwaitingReboot = item.Id is HagsTweak.TweakId or HagsOffTweak.TweakId
                ? hagsPending : WaitingForRestart(item.Id);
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
        var presetLine = $"Chế độ đang chọn: {TweakTexts.PresetName(_preset)}";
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
        NotifyTimerToggleAvailability();
        UpdateProgressUi();
        await CheckPowerDriftAsync();
    }

    private void NotifyTimerToggleAvailability()
    {
        OnPropertyChanged(nameof(IsTimerResolutionToggleEnabled));
        OnPropertyChanged(nameof(TimerToggleLabel));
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
            NotifyTimerToggleAvailability();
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
        // 1. VBS / Memory Integrity status
        HasVbsWarning = snap.VbsRunning || snap.HvciRunning;
        VbsStateKind = HasVbsWarning ? "ok" : "info";
        VbsHeadline = snap.VbsStatusText;
        VbsToolTip = snap.VbsAdvisoryText;
        VbsDetail = snap.VbsAdvisoryText;

        // 2. HAGS configuration and VRAM
        HagsHeadline = snap.HagsVerdictText;
        HagsStateKind = "info";
        HagsDetail = "Để biết tác động trên máy này, đo FPS trung bình và 1% low trong cùng cảnh game ở từng cấu hình HAGS sau khi khởi động lại.";

        // 3. Background private committed memory & dedicated VRAM
        var lowMemory = snap.TotalRamMb > 0 && snap.AvailableRamMb < snap.TotalRamMb / 10;
        var highVramDrain = snap.PrimaryGpuVramMb is > 0 and <= 8192 && snap.BackgroundHogVramMb >= 256;
        var vramSummary = snap.BackgroundHogVramMb >= 64 ? $" · {snap.BackgroundHogVramMb} MiB VRAM" : string.Empty;
        if (snap.BackgroundHogCount > 0 || snap.BackgroundHogVramMb >= 64)
        {
            BgHogsStateKind = (lowMemory || highVramDrain) ? "warn" : "idle";
            BgHogsHeadline = snap.BackgroundHogCount > 0
                ? $"{snap.BackgroundHogCount} ứng dụng nền · {snap.BackgroundHogRamMb / 1024.0:0.00} GiB RAM{vramSummary}"
                : $"Ứng dụng nền dùng {snap.BackgroundHogVramMb} MiB VRAM";
            var preview = snap.ActiveHogNames.Take(5).ToList();
            var more = snap.ActiveHogNames.Count > preview.Count ? $" (+{snap.ActiveHogNames.Count - preview.Count})" : string.Empty;
            var names = preview.Count > 0 ? string.Join(", ", preview) + more : string.Empty;
            var vramPreview = snap.ActiveVramHogNames is { Count: > 0 }
                ? "VRAM: " + string.Join(", ", snap.ActiveVramHogNames.Take(4))
                : string.Empty;
            var combinedNames = string.Join(" · ", new[] { names, vramPreview }.Where(s => !string.IsNullOrEmpty(s)));
            BgHogsDetail = highVramDrain
                ? $"GPU chỉ có {Math.Round(snap.PrimaryGpuVramMb / 1024.0, MidpointRounding.AwayFromZero):0} GB VRAM — nên đóng app nền ăn VRAM trước khi chơi. {combinedNames}".Trim()
                : lowMemory
                    ? $"RAM khả dụng còn {snap.AvailableRamMb / 1024.0:0.0} GiB. Lưu công việc rồi đóng ứng dụng bạn chưa cần. {combinedNames}".Trim()
                    : combinedNames;
            var tipLines = new List<string>();
            if (snap.ActiveHogNames.Count > 0)
            {
                tipLines.Add("Ứng dụng nền từ 256 MiB bộ nhớ riêng:\n• " + string.Join("\n• ", snap.ActiveHogNames));
            }

            if (snap.ActiveVramHogNames is { Count: > 0 })
            {
                tipLines.Add("Ứng dụng nền chiếm VRAM riêng (≥ 32 MiB):\n• " + string.Join("\n• ", snap.ActiveVramHogNames));
            }

            BgHogsToolTip = tipLines.Count > 0 ? string.Join("\n\n", tipLines) : BgHogsDetail;
        }
        else
        {
            BgHogsStateKind = lowMemory ? "warn" : "ok";
            BgHogsHeadline = $"RAM khả dụng {snap.AvailableRamMb / 1024.0:0.0} GiB";
            BgHogsDetail = "Trong nhóm ứng dụng nền đã kiểm tra, mức dùng bộ nhớ riêng của từng ứng dụng dưới 256 MiB và VRAM dưới 64 MiB.";
            BgHogsToolTip = BgHogsDetail;
        }

        // 4. BIOS / Hardware Bottleneck Advisories (RAM Single-Channel / XMP, 60Hz monitor, PCIe mismatch, GPU throttle)
        HardwareAdvisories.Clear();
        if (snap.HardwareAdvisories is not null)
        {
            foreach (var advisory in snap.HardwareAdvisories)
            {
                if (!string.IsNullOrWhiteSpace(advisory))
                {
                    HardwareAdvisories.Add(advisory);
                }
            }
        }

        OnPropertyChanged(nameof(HasHardwareAdvisories));
        OnPropertyChanged(nameof(HardwareAdvisoriesHeader));

        if (_currentStates.TryGetValue(LaptopCoolTweak.TweakId, out var coolActive))
        {
            _app.ThermalMonitor.TurboDisabledByCoolPreset = _preset == UserPreset.Cool || coolActive;
        }
        else
        {
            _app.ThermalMonitor.TurboDisabledByCoolPreset = _preset == UserPreset.Cool;
        }
    }

    private void ApplyThermalSnapshot(ThermalSnapshot snap)
    {
        ThermalStateKind = snap.OverallStatus switch
        {
            ThermalSeverity.Throttling => "danger",
            ThermalSeverity.Warm => "warn",
            _ => "ok",
        };
        ThermalHeadline = snap.Headline;
        ThermalDetail = snap.Detail;
        ThermalToolTip = string.Join("\n", new[] { snap.CpuReason, snap.GpuReason, snap.Advisory }.Where(s => !string.IsNullOrWhiteSpace(s)));
        IsThermalThrottling = snap.OverallStatus == ThermalSeverity.Throttling;
        ThermalAlertBannerText = IsThermalThrottling
            ? $"{snap.Headline} — {snap.Advisory}"
            : string.Empty;
    }

    private void RefreshBoostStatus()
    {
        var boost = _app.Boost;
        var hasActiveEffect = boost.BoostedGameName is not null
            || boost.ThrottledHogCount > 0
            || boost.IsTimerHeld
            || boost.IsGameCpuSetPinned
            || boost.IsSearchServicePaused;
        BoostProcessStatusKind = boost.IsActive && hasActiveEffect ? "ok" : "idle";

        if (!boost.IsActive)
        {
            BoostProcessStatusText = "Gaming Boost đang tắt.";
            BoostRuntimeDetailsText = string.Empty;
            return;
        }

        BoostProcessStatusText = boost.ForegroundGameName is not { } game
            ? "Đang chờ game ở cửa sổ trước…"
            : $"{(boost.BoostedGameName is null ? "Đang theo dõi" : "Đã tối ưu game")}: {game} · Hạ ưu tiên nền: {boost.ThrottledHogCount}";

        var timerStatus = boost.IsTimerHeld
            ? "Timer 0.5 ms: Đang giữ"
            : !IsTimerResolutionToggleEnabled
                ? "Timer 0.5 ms: Cần Global Timer (Win11)"
                : EnableTimerResolution
                    ? (_profile?.OnBattery == true ? "Timer 0.5 ms: Tạm nghỉ (đang dùng pin)" : "Timer 0.5 ms: Đang bật (0.5 ms)")
                    : "Timer: Mặc định";

        var parts = new List<string>
        {
            timerStatus,
            boost.IsGameCpuSetPinned
                ? "CPU Sets: Đang ghim"
                : EnableCpuSetPinning ? "CPU Sets: Sẵn sàng" : "CPU Sets: Tắt",
            boost.IsSearchServicePaused
                ? "WSearch: Đang tạm dừng"
                : EnableServicePause ? "WSearch: Chờ vào trận" : "WSearch: Bình thường",
        };
        if (boost.PurgeCount > 0)
        {
            parts.Add($"Tự dọn Standby: {boost.PurgeCount} lần");
        }
        else if (EnableAutoStandbyPurge)
        {
            parts.Add("Tự dọn Standby: Sẵn sàng");
        }

        if (boost.ActiveAfterburnerProfile is { } abProfile)
        {
            parts.Add($"Afterburner: Profile {abProfile}");
        }
        else if (EnableAfterburnerAutoProfile && HasAfterburner)
        {
            parts.Add($"Afterburner: Sẵn sàng (P{AfterburnerGameProfile})");
        }

        BoostRuntimeDetailsText = string.Join(" · ", parts);
    }

    /// <summary>
    /// Lightweight update of the Before/After Timer Resolution &amp; Gaming Boost rows without re-scanning all 45 OS tweaks.
    /// </summary>
    private void RefreshBoostMetricsInTable()
    {
        if (_baselineSnapshot is null || _profile is null)
        {
            return;
        }

        double? timerMs = null;
        try
        {
            timerMs = _app.System.Native.QueryTimerResolution()?.CurrentMs;
        }
        catch
        {
            timerMs = (_afterSnapshot ?? _latestSnapshot ?? _baselineSnapshot).TimerResolutionMs;
        }

        var source = _afterSnapshot ?? _latestSnapshot ?? _baselineSnapshot;
        var updated = source with
        {
            BoostActive = _app.Boost.IsActive,
            BoostedGameName = _app.Boost.BoostedGameName,
            ThrottledHogCount = _app.Boost.ThrottledHogCount,
            TimerResolutionMs = timerMs,
            TweakOptimal = _currentStates.Count > 0
                ? new Dictionary<string, bool>(_currentStates, StringComparer.Ordinal)
                : source.TweakOptimal,
        };
        _latestSnapshot = updated;
        _afterSnapshot = updated;

        var plan = CurrentPlan();
        UpdateMetricsTable(
            DiagnosticComparer.Recount(_baselineSnapshot, plan),
            DiagnosticComparer.Recount(updated, plan));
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

        var ramSpeed = p.RamConfiguredMhz > 0 ? $" · {p.RamConfiguredMhz} MT/s" : string.Empty;
        var ramChannel = p.IsLikelySingleChannel ? " · 1 thanh" : string.Empty;
        Hardware[2].Value = $"{p.RamTotalMb / 1024.0:0} GB{ramSpeed}{ramChannel}";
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
