using RavenfallPcTemp.Models;
using RavenfallPcTemp.Views;

namespace RavenfallPcTemp.Services;

/// <summary>
/// Manages the docked, transparent two-line taskbar temperature overlay (no NotifyIcon tray badges).
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private TaskbarTempWindow? _overlayWindow;
    private double? _savedOffsetX;
    private bool _isLocked;
    private bool _disposed;

    public event Action? OpenRequested;
    public event Action? HideRequested;
    public event Action<double>? OffsetXChanged;
    public event Action<bool>? LockChanged;

    public TrayIconService(double? savedOffsetX = null, bool isLocked = false)
    {
        _savedOffsetX = savedOffsetX;
        _isLocked = isLocked;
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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        CloseWindow();
    }
}
