using System.Security.Principal;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.UI.ViewModels;

/// <summary>
/// Chạy ngầm dưới khay: X hides the window (Gaming Boost keeps running) and the optional "Khởi động cùng Windows"
/// logon task. The task itself is the source of truth for that switch — it is read back from Task Scheduler.
/// </summary>
public sealed partial class MainViewModel
{
    private bool _closeToTray;
    private bool _startWithWindows;
    private bool _changingStartWithWindows;

    /// <summary>X hides to the tray instead of exiting (default on).</summary>
    public bool CloseToTray
    {
        get => _closeToTray;
        set
        {
            if (Set(ref _closeToTray, value))
            {
                _state.CloseToTray = value;
                SaveState();
                _app.Log.Info(value
                    ? "Đã bật: bấm X sẽ thu app xuống khay, Gaming Boost vẫn chạy. Thoát hẳn: chuột phải icon ở khay."
                    : "Đã tắt chạy ngầm: bấm X sẽ thoát app và dừng Gaming Boost.");
            }
        }
    }

    /// <summary>Logon task present. Off until the user turns it on; a failed change snaps the switch back.</summary>
    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (value == _startWithWindows || _changingStartWithWindows)
            {
                return;
            }

            _changingStartWithWindows = true;
            try
            {
                var exe = Environment.ProcessPath;
                string error;
                bool ok;
                if (value && string.IsNullOrEmpty(exe))
                {
                    ok = false;
                    error = "không xác định được đường dẫn GameOptimizer.exe.";
                }
                else
                {
                    ok = value
                        ? _app.AutoStart.Register(exe!, CurrentUserId(), out error)
                        : _app.AutoStart.Unregister(out error);
                }

                if (ok)
                {
                    _startWithWindows = value;
                    if (value)
                    {
                        _app.Log.Success("Đã bật khởi động cùng Windows: app sẽ chạy ngầm dưới khay ~15 giây sau khi đăng nhập (không hiện UAC).");
                        if (!AutoStartGamingBoost)
                        {
                            _app.Log.Info("Gợi ý: bật thêm \"Tự bật Gaming Boost\" để Boost chạy ngay khi app tự khởi động.");
                        }
                    }
                    else
                    {
                        _app.Log.Info("Đã tắt khởi động cùng Windows (đã xoá tác vụ trong Task Scheduler).");
                    }
                }
                else
                {
                    _app.Log.Warn($"Không đổi được \"Khởi động cùng Windows\": {error}");
                }
            }
            finally
            {
                _changingStartWithWindows = false;
                OnPropertyChanged(nameof(StartWithWindows));
            }
        }
    }

    /// <summary>Tray menu: toggle Gaming Boost (ignored while an optimization / restore is running).</summary>
    public void ToggleBoostFromTray()
    {
        if (IsIdle)
        {
            IsBoostOn = !IsBoostOn;
        }
    }

    /// <summary>True the first time ever the window is hidden to the tray (show the explanatory balloon once).</summary>
    public bool ConsumeTrayHint()
    {
        if (_state.TrayHintShown)
        {
            return false;
        }

        _state.TrayHintShown = true;
        SaveState();
        return true;
    }

    private async Task LoadAutoStartAsync()
    {
        try
        {
            var exe = Environment.ProcessPath;
            var user = CurrentUserId();
            var (registered, repaired, error) = await Task.Run(() =>
            {
                var command = _app.AutoStart.RegisteredCommand();
                var repairError = string.Empty;
                var moved = !string.IsNullOrEmpty(exe) && _app.AutoStart.RepairIfMoved(command, exe!, user, out repairError);
                return (command, moved, repairError);
            });

            _startWithWindows = registered is not null;
            OnPropertyChanged(nameof(StartWithWindows));
            if (repaired)
            {
                _app.Log.Info($"Tác vụ khởi động cùng Windows đã được trỏ sang bản app đang chạy: {exe}");
            }
            else if (!string.IsNullOrEmpty(error))
            {
                _app.Log.Warn($"Không cập nhật được tác vụ khởi động cùng Windows: {error}");
            }
        }
        catch (Exception ex)
        {
            _app.Log.Warn($"Không đọc được trạng thái khởi động cùng Windows: {ex.Message}");
        }
    }

    private static string CurrentUserId()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.Name;
    }
}
