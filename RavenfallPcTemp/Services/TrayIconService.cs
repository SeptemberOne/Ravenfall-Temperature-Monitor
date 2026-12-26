using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Forms;
using RavenfallPcTemp.Models;
using RavenfallPcTemp.Views;

namespace RavenfallPcTemp.Services;

/// <summary>
/// Manages the docked, transparent two-line taskbar temperature overlay and a single app NotifyIcon (using Assets\app.ico).
/// Does NOT create any numbered or square CPU/GPU tray badges.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _appTrayIcon;
    private readonly ContextMenuStrip _trayMenu;
    private readonly Icon? _appIcon;

    private TaskbarTempWindow? _overlayWindow;
    private double? _savedOffsetX;
    private bool _isLocked;
    private bool _disposed;

    public event Action? OpenRequested;
    public event Action? HideRequested;
    public event Action? ExitRequested;
    public event Action<double>? OffsetXChanged;
    public event Action<bool>? LockChanged;

    public TrayIconService(double? savedOffsetX = null, bool isLocked = false)
    {
        _savedOffsetX = savedOffsetX;
        _isLocked = isLocked;

        _appIcon = LoadAppIcon();

        _trayMenu = new ContextMenuStrip
        {
            BackColor = Color.FromArgb(23, 29, 37),
            ForeColor = Color.FromArgb(199, 213, 224),
            ShowImageMargin = false
        };

        var openItem = new ToolStripMenuItem("Open Temp Monitor");
        openItem.Click += (_, _) => OpenRequested?.Invoke();

        var exitItem = new ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        _trayMenu.Items.Add(openItem);
        _trayMenu.Items.Add(new ToolStripSeparator());
        _trayMenu.Items.Add(exitItem);

        _appTrayIcon = new NotifyIcon
        {
            Icon = _appIcon ?? SystemIcons.Application,
            Text = "Ravenfall Temperature Monitor",
            ContextMenuStrip = _trayMenu,
            Visible = true
        };
        _appTrayIcon.DoubleClick += (_, _) => OpenRequested?.Invoke();
        _appTrayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                OpenRequested?.Invoke();
        };
    }

    public void SetVisible(bool visible)
    {
        if (_disposed) return;

        if (visible)
        {
            EnsureWindow();
            _overlayWindow!.Show();
            _overlayWindow.ReassertTopmost();
        }
        else
        {
            CloseWindow();
        }
    }

    public void Update(HardwareSnapshot snapshot)
    {
        if (_disposed || _overlayWindow == null || !_overlayWindow.IsVisible)
            return;

        _overlayWindow.UpdateTemps(snapshot);
    }

    private void EnsureWindow()
    {
        if (_overlayWindow != null) return;

        _overlayWindow = new TaskbarTempWindow(_savedOffsetX, _isLocked);
        _overlayWindow.OpenRequested += () => OpenRequested?.Invoke();
        _overlayWindow.HideRequested += () => HideRequested?.Invoke();
        _overlayWindow.ExitRequested += () => ExitRequested?.Invoke();
        _overlayWindow.OffsetXChanged += offsetX =>
        {
            _savedOffsetX = offsetX;
            OffsetXChanged?.Invoke(offsetX);
        };
        _overlayWindow.LockChanged += isLocked =>
        {
            _isLocked = isLocked;
            LockChanged?.Invoke(isLocked);
        };
    }

    private void CloseWindow()
    {
        if (_overlayWindow == null) return;

        _overlayWindow.Close();
        _overlayWindow = null;
    }

    private static Icon? LoadAppIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
            var info = System.Windows.Application.GetResourceStream(uri);
            if (info?.Stream != null)
            {
                using Stream stream = info.Stream;
                return new Icon(stream);
            }
        }
        catch
        {
            // Fallback to executable icon below.
        }

        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
                return Icon.ExtractAssociatedIcon(exePath);
        }
        catch
        {
            // Ignore.
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        CloseWindow();

        _appTrayIcon.Visible = false;
        _appTrayIcon.Dispose();
        _trayMenu.Dispose();
        _appIcon?.Dispose();
    }
}
