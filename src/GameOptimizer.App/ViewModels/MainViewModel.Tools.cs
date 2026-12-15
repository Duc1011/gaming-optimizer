using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using System.Windows.Threading;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Safety;
using GameOptimizer.Diagnostics;
using Microsoft.Win32;

namespace GameOptimizer.UI.ViewModels;

/// <summary>
/// Tools added after the WinTuner comparison: MSI Afterburner on/off switch, CPU load test, and the warning shown when
/// another program changed the power settings the app applied.
/// </summary>
public sealed record AfterburnerProfileOption(int Value, string Label);

public sealed partial class MainViewModel
{
    private static readonly TimeSpan AfterburnerPollInterval = TimeSpan.FromSeconds(3);

    private DispatcherTimer? _afterburnerTimer;
    private string? _afterburnerExe;
    private bool _isAfterburnerOn;
    private bool _afterburnerBusy;
    private bool _isWindowVisible = true;
    private bool _afterburnerRefreshInFlight;
    private bool _enableAfterburnerAutoProfile;
    private int _afterburnerGameProfile = 1;
    private int _afterburnerIdleProfile;
    private string _afterburnerStatusText = "Đang tìm MSI Afterburner…";
    private string _powerDriftText = string.Empty;
    private string? _lastLoggedDrift;
    private string _cpuLoadTestText = string.Empty;
    private bool _cpuLoadTestRunning;
    private PresentMonSummary? _presentMonBefore;
    private PresentMonSummary? _presentMonAfter;
    private string _presentMonBeforeText = string.Empty;
    private string _presentMonAfterText = string.Empty;
    private string _presentMonComparisonText = string.Empty;

    public ICommand PickAfterburnerCommand => _pickAfterburnerCommand ??= new RelayCommand(_ => PickAfterburner());

    public ICommand CpuLoadTestCommand => _cpuLoadTestCommand ??= new AsyncRelayCommand(_ => RunCpuLoadTestAsync(), OnError, _ => !_cpuLoadTestRunning && !IsBusy);

    public ICommand LoadPresentMonBeforeCommand => _loadPresentMonBeforeCommand ??= new RelayCommand(_ => LoadPresentMonCsv(isBefore: true));

    public ICommand LoadPresentMonAfterCommand => _loadPresentMonAfterCommand ??= new RelayCommand(_ => LoadPresentMonCsv(isBefore: false));

    public ICommand ClearPresentMonCommand => _clearPresentMonCommand ??= new RelayCommand(_ => ClearPresentMon());

    private ICommand? _pickAfterburnerCommand;
    private ICommand? _cpuLoadTestCommand;
    private ICommand? _loadPresentMonBeforeCommand;
    private ICommand? _loadPresentMonAfterCommand;
    private ICommand? _clearPresentMonCommand;

    public IReadOnlyList<AfterburnerProfileOption> AfterburnerGameProfileChoices { get; } = new AfterburnerProfileOption[]
    {
        new(1, "Profile 1"),
        new(2, "Profile 2"),
        new(3, "Profile 3"),
        new(4, "Profile 4"),
        new(5, "Profile 5"),
    };

    public IReadOnlyList<AfterburnerProfileOption> AfterburnerIdleProfileChoices { get; } = new AfterburnerProfileOption[]
    {
        new(0, "Không đổi"),
        new(1, "Profile 1"),
        new(2, "Profile 2"),
        new(3, "Profile 3"),
        new(4, "Profile 4"),
        new(5, "Profile 5"),
    };

    public bool EnableAfterburnerAutoProfile
    {
        get => _enableAfterburnerAutoProfile;
        set
        {
            if (Set(ref _enableAfterburnerAutoProfile, value))
            {
                _app.Boost.EnableAfterburnerAutoProfile = value;
                _state.EnableAfterburnerAutoProfile = value;
                SaveState();
                RefreshBoostStatus();
            }
        }
    }

    public int AfterburnerGameProfile
    {
        get => _afterburnerGameProfile;
        set
        {
            var clamped = Math.Clamp(value, 1, 5);
            if (Set(ref _afterburnerGameProfile, clamped))
            {
                _app.Boost.AfterburnerGameProfile = clamped;
                _state.AfterburnerGameProfile = clamped;
                SaveState();
                RefreshBoostStatus();
            }
        }
    }

    public int AfterburnerIdleProfile
    {
        get => _afterburnerIdleProfile;
        set
        {
            var normalized = value is >= 1 and <= 5 ? value : 0;
            if (Set(ref _afterburnerIdleProfile, normalized))
            {
                _app.Boost.AfterburnerIdleProfile = normalized;
                _state.AfterburnerIdleProfile = normalized;
                SaveState();
            }
        }
    }

    // ---------------------------------------------------------------- MSI Afterburner

    public bool HasAfterburner => _afterburnerExe is not null;

    public bool HasNoAfterburner => _afterburnerExe is null;

    public bool CanToggleAfterburner => HasAfterburner && !_afterburnerBusy;

    public string AfterburnerStatusText
    {
        get => _afterburnerStatusText;
        private set => Set(ref _afterburnerStatusText, value);
    }

    /// <summary>On = MSI Afterburner running (it starts RTSS, the in-game FPS / temperature overlay).</summary>
    public bool IsAfterburnerOn
    {
        get => _isAfterburnerOn;
        set
        {
            if (_isAfterburnerOn == value || _afterburnerExe is null || _afterburnerBusy)
            {
                OnPropertyChanged();
                return;
            }

            _ = ToggleAfterburnerAsync(value);
        }
    }

    /// <summary>Pauses periodic Afterburner process polling while hidden in tray; resumes and refreshes on show.</summary>
    public void SetWindowVisible(bool visible)
    {
        _isWindowVisible = visible;
        if (_afterburnerTimer is null)
        {
            return;
        }

        if (visible)
        {
            _afterburnerTimer.Start();
            _ = RefreshAfterburnerStateAsync();
        }
        else
        {
            _afterburnerTimer.Stop();
        }
    }

    private async Task InitializeAfterburnerAsync()
    {
        var custom = _state.AfterburnerPath;
        _afterburnerExe = await Task.Run(() => SafeLocate(custom));
        _app.Boost.AfterburnerExePath = _afterburnerExe;
        NotifyAfterburner();
        await RefreshAfterburnerStateAsync();
        if (_afterburnerExe is not null)
        {
            _app.Log.Info($"Đã tìm thấy MSI Afterburner: {_afterburnerExe}");
        }

        _afterburnerTimer ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = AfterburnerPollInterval };
        _afterburnerTimer.Tick -= OnAfterburnerTimer;
        _afterburnerTimer.Tick += OnAfterburnerTimer;
        if (_isWindowVisible)
        {
            _afterburnerTimer.Start();
        }
    }

    private string? SafeLocate(string? custom)
    {
        try
        {
            return _app.Afterburner.Locate(custom);
        }
        catch (Exception ex)
        {
            _app.Log.Warn("Không dò được MSI Afterburner: " + ex.Message);
            return null;
        }
    }

    private void OnAfterburnerTimer(object? sender, EventArgs e)
    {
        if (_isWindowVisible)
        {
            _ = RefreshAfterburnerStateAsync();
        }
    }

    /// <summary>The user may open / close Afterburner by hand: keep the switch in sync without blocking the UI thread.</summary>
    private async Task RefreshAfterburnerStateAsync()
    {
        if (_afterburnerBusy || _afterburnerRefreshInFlight)
        {
            return;
        }

        _afterburnerRefreshInFlight = true;
        try
        {
            var (ok, running, overlay) = await Task.Run(() =>
            {
                try
                {
                    return (true, _app.Afterburner.IsAfterburnerRunning, _app.Afterburner.IsOverlayRunning);
                }
                catch
                {
                    return (false, false, false);
                }
            });

            if (!ok || _afterburnerBusy)
            {
                return;
            }

            if (_isAfterburnerOn != running)
            {
                _isAfterburnerOn = running;
                OnPropertyChanged(nameof(IsAfterburnerOn));
            }

            AfterburnerStatusText = _afterburnerExe is null
                ? "Chưa tìm thấy MSI Afterburner — bấm \"Chọn file…\" để chỉ đường dẫn MSIAfterburner.exe."
                : running
                    ? overlay
                        ? "Đang chạy · RTSS đang hiển thị FPS/nhiệt độ trong game."
                        : "Đang chạy · chưa thấy RTSS — bật On-Screen Display trong Afterburner để hiện FPS trong game."
                    : overlay
                        ? "Afterburner đã tắt nhưng RTSS vẫn chạy — gạt TẮT một lần nữa để đóng cả RTSS."
                        : "Đang tắt · không có overlay trong game.";
        }
        finally
        {
            _afterburnerRefreshInFlight = false;
        }
    }

    private async Task ToggleAfterburnerAsync(bool turnOn)
    {
        if (_afterburnerExe is null)
        {
            return;
        }

        _afterburnerBusy = true;
        NotifyAfterburner();
        AfterburnerStatusText = turnOn ? "Đang mở MSI Afterburner…" : "Đang đóng MSI Afterburner + RTSS…";
        try
        {
            var exe = _afterburnerExe;
            if (turnOn)
            {
                var (ok, error) = await Task.Run(() => (_app.Afterburner.Start(exe, out var e), e));
                if (ok)
                {
                    _app.Log.Success("Đã bật MSI Afterburner (FPS / nhiệt độ hiển thị trong game qua RTSS).");
                }
                else
                {
                    _app.Log.Warn("Không mở được MSI Afterburner: " + error);
                }

                await Task.Delay(1500); // let it register before polling
            }
            else
            {
                var (closed, error) = await Task.Run(() => (_app.Afterburner.Stop(out var e), e));
                _app.Log.Info(closed > 0
                    ? $"Đã tắt MSI Afterburner + RTSS ({closed} tiến trình). GPU giữ mặc định của driver."
                    : "MSI Afterburner không chạy — không có gì để tắt.");
                if (error.Length > 0)
                {
                    _app.Log.Warn("Một số tiến trình không đóng được: " + error);
                }
            }
        }
        catch (Exception ex)
        {
            _app.Log.Warn("Lỗi điều khiển MSI Afterburner: " + ex.Message);
        }
        finally
        {
            _afterburnerBusy = false;
            NotifyAfterburner();
            await RefreshAfterburnerStateAsync();
        }
    }

    private void PickAfterburner()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Chọn MSIAfterburner.exe",
            Filter = "MSI Afterburner (MSIAfterburner.exe)|MSIAfterburner.exe",
            Multiselect = false,
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() != true || dialog.FileNames.Length == 0)
        {
            return;
        }

        var path = AfterburnerLocator.Normalize(dialog.FileNames[0]);
        if (path is null || !File.Exists(path))
        {
            _app.Log.Warn("File đã chọn không phải MSIAfterburner.exe.");
            return;
        }

        _afterburnerExe = path;
        _app.Boost.AfterburnerExePath = path;
        _state.AfterburnerPath = path;
        SaveState();
        _app.Log.Info($"Đã lưu đường dẫn MSI Afterburner: {path}");
        NotifyAfterburner();
        _ = RefreshAfterburnerStateAsync();
    }

    // ---------------------------------------------------------------- PresentMon CSV A/B Comparator

    public string PresentMonBeforeText
    {
        get => _presentMonBeforeText;
        private set
        {
            if (Set(ref _presentMonBeforeText, value))
            {
                OnPropertyChanged(nameof(HasPresentMonResult));
            }
        }
    }

    public string PresentMonAfterText
    {
        get => _presentMonAfterText;
        private set
        {
            if (Set(ref _presentMonAfterText, value))
            {
                OnPropertyChanged(nameof(HasPresentMonResult));
            }
        }
    }

    public string PresentMonComparisonText
    {
        get => _presentMonComparisonText;
        private set
        {
            if (Set(ref _presentMonComparisonText, value))
            {
                OnPropertyChanged(nameof(HasPresentMonComparison));
            }
        }
    }

    public bool HasPresentMonResult => _presentMonBeforeText.Length > 0 || _presentMonAfterText.Length > 0;

    public bool HasPresentMonComparison => _presentMonComparisonText.Length > 0;

    private void LoadPresentMonCsv(bool isBefore)
    {
        var dialog = new OpenFileDialog
        {
            Title = isBefore ? "Chọn tệp CSV PresentMon Trước (A)" : "Chọn tệp CSV PresentMon Sau (B)",
            Filter = "PresentMon / CapFrameX CSV (*.csv)|*.csv|Tất cả tệp (*.*)|*.*",
            Multiselect = false,
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() != true || dialog.FileNames.Length == 0)
        {
            return;
        }

        var (summary, error) = PresentMonAnalyzer.ParseFile(dialog.FileNames[0]);
        if (summary is null)
        {
            var msg = error ?? "Không đọc được tệp PresentMon CSV.";
            if (isBefore)
            {
                _presentMonBefore = null;
                PresentMonBeforeText = $"Lượt A lỗi: {msg}";
            }
            else
            {
                _presentMonAfter = null;
                PresentMonAfterText = $"Lượt B lỗi: {msg}";
            }

            PresentMonComparisonText = string.Empty;
            _app.Log.Warn($"PresentMon CSV: {msg}");
            return;
        }

        if (isBefore)
        {
            _presentMonBefore = summary;
            PresentMonBeforeText = PresentMonAnalyzer.FormatSummary("Trước (A)", summary);
            _app.Log.Info(PresentMonBeforeText);
        }
        else
        {
            _presentMonAfter = summary;
            PresentMonAfterText = PresentMonAnalyzer.FormatSummary("Sau (B)", summary);
            _app.Log.Info(PresentMonAfterText);
        }

        if (_presentMonBefore is not null && _presentMonAfter is not null)
        {
            var comparison = PresentMonAnalyzer.Compare(_presentMonBefore, _presentMonAfter);
            PresentMonComparisonText = comparison.SummaryText;
            _app.Log.Success(comparison.SummaryText);
        }
        else
        {
            PresentMonComparisonText = string.Empty;
        }
    }

    private void ClearPresentMon()
    {
        _presentMonBefore = null;
        _presentMonAfter = null;
        PresentMonBeforeText = string.Empty;
        PresentMonAfterText = string.Empty;
        PresentMonComparisonText = string.Empty;
    }

    private void NotifyAfterburner()
    {
        OnPropertyChanged(nameof(HasAfterburner));
        OnPropertyChanged(nameof(HasNoAfterburner));
        OnPropertyChanged(nameof(CanToggleAfterburner));
    }

    private void StopAfterburnerPolling() => _afterburnerTimer?.Stop();

    // ---------------------------------------------------------------- CPU load test

    public string CpuLoadTestText
    {
        get => _cpuLoadTestText;
        private set
        {
            if (Set(ref _cpuLoadTestText, value))
            {
                OnPropertyChanged(nameof(HasCpuLoadTestText));
            }
        }
    }

    public bool HasCpuLoadTestText => _cpuLoadTestText.Length > 0;

    private async Task RunCpuLoadTestAsync()
    {
        _cpuLoadTestRunning = true;
        IsBusy = true;
        BusyText = "Đang đo xung CPU khi tải (2 giây)…";
        CommandManager.InvalidateRequerySuggested();
        CpuLoadTestText = "Đang cho CPU chạy hết công suất 2 giây để đo xung…";
        try
        {
            var result = await CpuLoadProbe.RunAsync(_app.System.Native, TimeSpan.FromSeconds(2));
            if (result is null)
            {
                CpuLoadTestText = "Không đọc được bộ đếm hiệu năng CPU của Windows.";
                _app.Log.Warn(CpuLoadTestText);
                return;
            }

            CpuLoadTestText = TelemetryFormat.DescribeLoadTest(result);
            _app.Log.Info(CpuLoadTestText);
        }
        finally
        {
            _cpuLoadTestRunning = false;
            IsBusy = false;
            BusyText = string.Empty;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    // ---------------------------------------------------------------- power drift

    public string PowerDriftText
    {
        get => _powerDriftText;
        private set
        {
            if (Set(ref _powerDriftText, value))
            {
                OnPropertyChanged(nameof(HasPowerDrift));
            }
        }
    }

    public bool HasPowerDrift => _powerDriftText.Length > 0;

    /// <summary>Remembers the power settings right after a run that applied or undid power tweaks.</summary>
    private void RecordPowerFingerprint(IEnumerable<string> plannedTweakIds, IEnumerable<string> revertedTweakIds)
    {
        var fingerprint = PowerDrift.Capture(_app.System.Power, _app.System.Native);
        AppStateRecorder.RecordPowerFingerprint(_state, plannedTweakIds, revertedTweakIds, BackedUpTweakIds(), fingerprint, dryRun: false);
        PowerDriftText = string.Empty;
        _lastLoggedDrift = null;
    }

    /// <summary>Compares the current power settings with the recorded ones (cheap reads, off the UI thread).</summary>
    private async Task CheckPowerDriftAsync()
    {
        var expected = _state.PowerAfterApply;
        if (expected is null)
        {
            PowerDriftText = string.Empty;
            return;
        }

        var power = _app.System.Power;
        var native = _app.System.Native;
        var warning = await Task.Run(() =>
        {
            var current = PowerDrift.Capture(power, native);
            if (current is null)
            {
                return null;
            }

            string SchemeName(Guid? id) =>
                id is null ? "?" : power.ListSchemes().FirstOrDefault(s => s.Id == id)?.Name ?? id.Value.ToString();

            var changes = PowerDrift.Describe(expected, current, SchemeName);
            if (changes.Count == 0)
            {
                return null;
            }

            var names = Process.GetProcesses().Select(p =>
            {
                using (p)
                {
                    return p.ProcessName;
                }
            });
            return PowerDrift.BuildWarning(changes, PowerDrift.FindRunningPowerTools(names));
        });

        PowerDriftText = warning ?? string.Empty;
        if (warning is not null && warning != _lastLoggedDrift)
        {
            _lastLoggedDrift = warning;
            _app.Log.Warn(warning);
        }
    }

    /// <summary>
    /// Explains in the log that WiFiFix holds Wi-Fi power / PCIe ASPM until its game session ends (no conflict, nothing
    /// to do), when this run touches those settings during a session. Reading the state file never throws.
    /// </summary>
    private void NoteWiFiFixSession(IEnumerable<string> touchedTweakIds, bool restoring)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var notice = WiFiFixInterop.BuildNotice(WiFiFixInterop.IsSessionActive(localAppData), touchedTweakIds, restoring);
        if (notice is not null)
        {
            _app.Log.Info(notice);
        }
    }
}
