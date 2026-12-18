using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace GameOptimizer.UI;

/// <summary>
/// Tray icon shown while the app runs: left-click opens the window; right-click menu = Mở / Gaming Boost / Thoát hẳn.
/// WinForms NotifyIcon on the WPF dispatcher thread (WPF has no tray icon of its own).
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.ToolStripMenuItem _boostItem;
    private readonly Forms.ToolStripMenuItem _exitItem;
    private readonly string _tooltip;
    private bool _disposed;

    public TrayIcon(string tooltip, string openText, string boostText, string exitText)
    {
        _tooltip = tooltip;
        _menu = new Forms.ContextMenuStrip();

        var open = new Forms.ToolStripMenuItem(openText);
        open.Font = new Drawing.Font(open.Font, Drawing.FontStyle.Bold);
        open.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);

        _boostItem = new Forms.ToolStripMenuItem(boostText);
        _boostItem.Click += (_, _) => BoostToggleRequested?.Invoke(this, EventArgs.Empty);

        _exitItem = new Forms.ToolStripMenuItem(exitText);
        _exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _menu.Items.Add(open);
        _menu.Items.Add(_boostItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(_exitItem);

        _icon = new Forms.NotifyIcon
        {
            Icon = LoadAppIcon(),
            Text = Truncate(tooltip),
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                OpenRequested?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    public event EventHandler? OpenRequested;

    public event EventHandler? BoostToggleRequested;

    public event EventHandler? ExitRequested;

    /// <summary>Reflects Gaming Boost in the menu check mark and the hover text.</summary>
    public void SetBoost(bool on, bool canToggle)
    {
        if (_disposed)
        {
            return;
        }

        _boostItem.Checked = on;
        _boostItem.Enabled = canToggle;
        _icon.Text = Truncate(on ? _tooltip + " · Boost BẬT" : _tooltip);
    }

    public void SetExitEnabled(bool enabled)
    {
        if (!_disposed)
        {
            _exitItem.Enabled = enabled;
        }
    }

    public void ShowHint(string title, string text)
    {
        if (!_disposed)
        {
            _icon.ShowBalloonTip(5000, title, text, Forms.ToolTipIcon.Info);
        }
    }

    public void ShowWarning(string title, string text)
    {
        if (!_disposed)
        {
            _icon.ShowBalloonTip(7000, title, text, Forms.ToolTipIcon.Warning);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _icon.Visible = false; // removes the icon immediately instead of leaving a ghost until mouse-over
        _icon.Dispose();
        _menu.Dispose();
    }

    // NotifyIcon.Text is limited (127 chars on .NET 8; keep well below for older shells).
    private static string Truncate(string text) => text.Length <= 63 ? text : text[..63];

    private static Drawing.Icon LoadAppIcon()
    {
        try
        {
            if (Environment.ProcessPath is { } exe && Drawing.Icon.ExtractAssociatedIcon(exe) is { } icon)
            {
                return icon;
            }
        }
        catch
        {
            // Fall back to the generic icon.
        }

        return Drawing.SystemIcons.Application;
    }
}
