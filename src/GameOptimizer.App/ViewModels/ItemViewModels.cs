using System.IO;
using System.Windows.Media;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Localization;
using GameOptimizer.Core.Models;

namespace GameOptimizer.UI.ViewModels;

public sealed class HardwareChip : ObservableObject
{
    private string _value = "…";

    public HardwareChip(string label) => Label = label;

    public string Label { get; }

    public string Value
    {
        get => _value;
        set => Set(ref _value, value);
    }
}

public sealed class TweakItemViewModel : ObservableObject
{
    private bool _isSelected;
    private bool _isEditable;
    private bool _isSupported = true;
    private string _reason = string.Empty;
    private string _stateText = string.Empty;
    private bool _isOptimal;
    private bool _isAwaitingReboot;
    private bool _willRestore;

    public TweakItemViewModel(ITweak tweak, int originalIndex = 0)
    {
        Tweak = tweak;
        OriginalIndex = originalIndex;
    }

    public ITweak Tweak { get; }

    public int OriginalIndex { get; }

    public string Id => Tweak.Id;

    public string Name => Tweak.Name;

    public string Description => Tweak.Description;

    public string TechnicalDetail => Tweak.TechnicalDetail;

    public RiskLevel Risk => Tweak.RiskLevel;

    public bool IsAdvanced => Tweak.RiskLevel == RiskLevel.Advanced;

    public string RiskText => Tweak.RiskLevel == RiskLevel.Advanced
        ? "⚠ Chuyên sâu"
        : TweakTexts.RiskName(Tweak.RiskLevel);

    public string AdvancedWarningText => IsAdvanced
        ? "⚠ Mục Chuyên sâu — đọc kỹ cảnh báo Anti-Cheat / bảo mật trước khi bật."
        : string.Empty;

    public TweakCategory Category => Tweak.Category;

    public string CategoryName => TweakTexts.CategoryName(Tweak.Category);

    public bool IsNetworkOnly => Tweak.Category == TweakCategory.Network;

    /// <summary>Keeps FPS-relevant categories first and separates Network-only tweaks at the bottom.</summary>
    public int CategorySortOrder => Tweak.Category switch
    {
        TweakCategory.Cpu => 0,
        TweakCategory.Gpu => 1,
        TweakCategory.Memory => 2,
        TweakCategory.System => 3,
        TweakCategory.Network => 4,
        _ => 5,
    };

    public bool RequiresReboot => Tweak.RequiresReboot;

    public bool IsStateless => Tweak.IsStateless;

    public string ToolTipText =>
        (IsAdvanced ? "⚠ MỤC CHUYÊN SÂU — Đọc kỹ rủi ro Anti-Cheat, bảo mật và ổn định trước khi bật!\n\n" : string.Empty)
        + $"{Description}\n\nKỹ thuật: {TechnicalDetail}"
        + (IsSupported ? string.Empty : $"\n\nKhông áp dụng: {Reason}");

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
            {
                NotifyApplyStatus();
            }
        }
    }

    /// <summary>Only in Custom preset and only when the hardware supports it.</summary>
    public bool IsEditable
    {
        get => _isEditable;
        set => Set(ref _isEditable, value);
    }

    public bool IsSupported
    {
        get => _isSupported;
        set
        {
            if (Set(ref _isSupported, value))
            {
                OnPropertyChanged(nameof(ToolTipText));
                NotifyApplyStatus();
            }
        }
    }

    public string Reason
    {
        get => _reason;
        set
        {
            if (Set(ref _reason, value))
            {
                OnPropertyChanged(nameof(ToolTipText));
            }
        }
    }

    public string StateText
    {
        get => _stateText;
        set
        {
            if (Set(ref _stateText, value))
            {
                NotifyApplyStatus();
            }
        }
    }

    public bool IsOptimal
    {
        get => _isOptimal;
        set
        {
            if (Set(ref _isOptimal, value))
            {
                NotifyApplyStatus();
            }
        }
    }

    /// <summary>The saved setting is pending a restart after apply or restore.</summary>
    public bool IsAwaitingReboot
    {
        get => _isAwaitingReboot;
        set
        {
            if (Set(ref _isAwaitingReboot, value))
            {
                NotifyApplyStatus();
            }
        }
    }

    public bool WillRestore
    {
        get => _willRestore;
        set
        {
            if (Set(ref _willRestore, value))
            {
                NotifyApplyStatus();
            }
        }
    }

    public string SelectionText => WillRestore ? "Sẽ hoàn tác"
        : !IsSupported ? "Không hỗ trợ"
        : IsSelected ? "Đã chọn" : "Không chọn";

    public string CurrentValueText => !IsSupported ? string.Empty
        : IsStateless ? "Tác vụ một lần"
        : StateText.Length == 0 ? "Đang kiểm tra…"
        : IsAwaitingReboot ? $"Cấu hình đã lưu · {StateText}"
        : $"Trên máy · {StateText}";

    public string ActionText => IsAwaitingReboot ? "Chờ khởi động lại để hoàn tất"
        : WillRestore ? "Sẽ trả về giá trị đã sao lưu khi bấm tối ưu"
        : IsSelected && IsSupported && RequiresReboot && !IsOptimal && StateText.Length > 0
            ? "Cần khởi động lại sau khi thay đổi" : string.Empty;

    private void NotifyApplyStatus()
    {
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(CurrentValueText));
        OnPropertyChanged(nameof(ActionText));
    }
}

public sealed class MetricRow : ObservableObject
{
    private string _name;
    private string _before = "—";
    private string _after = "—";
    private MetricVerdict _verdict = MetricVerdict.Unchanged;
    private string? _detail;

    public MetricRow(string key, string name)
    {
        Key = key;
        _name = name;
    }

    public MetricRow(DiagnosticComparisonRow row)
    {
        Key = row.Key;
        _name = row.Label;
        _before = row.BeforeText;
        _after = row.AfterText;
        _verdict = row.Verdict;
        _detail = row.Detail;
    }

    public string Key { get; }

    public string Name
    {
        get => _name;
        set => Set(ref _name, value);
    }

    public string Before
    {
        get => _before;
        set
        {
            if (Set(ref _before, value))
            {
                OnPropertyChanged(nameof(ToolTipText));
            }
        }
    }

    public string After
    {
        get => _after;
        set
        {
            if (Set(ref _after, value))
            {
                OnPropertyChanged(nameof(ToolTipText));
            }
        }
    }

    public MetricVerdict Verdict
    {
        get => _verdict;
        set
        {
            if (Set(ref _verdict, value))
            {
                OnPropertyChanged(nameof(Improved));
                OnPropertyChanged(nameof(Degraded));
                OnPropertyChanged(nameof(ToolTipText));
            }
        }
    }

    public bool Improved => Verdict == MetricVerdict.Improved;

    public bool Degraded => Verdict == MetricVerdict.Degraded;

    public string? Detail
    {
        get => _detail;
        set
        {
            if (Set(ref _detail, value))
            {
                OnPropertyChanged(nameof(ToolTipText));
            }
        }
    }

    public string ToolTipText
    {
        get
        {
            var verdictLabel = Verdict switch
            {
                MetricVerdict.Improved => "Tốt hơn",
                MetricVerdict.Degraded => "Kém hơn",
                MetricVerdict.InfoChanged => "Đã thay đổi",
                _ => "Không đổi",
            };
            var summary = $"{Name}\nTrước: {Before}\nSau: {After} ({verdictLabel})";
            return string.IsNullOrWhiteSpace(Detail) ? summary : $"{summary}\n\n{Detail}";
        }
    }

    public void ApplyFrom(DiagnosticComparisonRow row)
    {
        Name = row.Label;
        Before = row.BeforeText;
        After = row.AfterText;
        Verdict = row.Verdict;
        Detail = row.Detail;
    }
}

public sealed class GameExecutableItem
{
    public GameExecutableItem(string fullPath)
    {
        FullPath = fullPath;
        FileName = Path.GetFileName(fullPath);
        ProcessName = Path.GetFileNameWithoutExtension(fullPath);
    }

    public string FullPath { get; }

    public string FileName { get; }

    public string ProcessName { get; }
}

public sealed class LogLineViewModel
{
    private static readonly Brush InfoBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xC9, 0xD1, 0xD9)));
    private static readonly Brush SuccessBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x2E, 0xE6, 0xA6)));
    private static readonly Brush WarnBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF5, 0xB5, 0x47)));
    private static readonly Brush ErrorBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF2, 0x61, 0x6A)));
    private static readonly Brush DebugBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x6B, 0x75, 0x85)));

    public LogLineViewModel(LogEntry entry)
    {
        Time = entry.Time.ToString("HH:mm:ss");
        var detail = entry.OldValue is not null || entry.NewValue is not null
            ? $"   {entry.OldValue ?? "∅"}  →  {entry.NewValue ?? "∅"}"
            : string.Empty;
        Text = entry.Message + detail;
        Brush = entry.Level switch
        {
            LogLevel.Success => SuccessBrush,
            LogLevel.Warning => WarnBrush,
            LogLevel.Error => ErrorBrush,
            LogLevel.Debug => DebugBrush,
            _ => InfoBrush,
        };
    }

    public string Time { get; }

    public string Text { get; }

    public Brush Brush { get; }

    private static Brush Freeze(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }
}
