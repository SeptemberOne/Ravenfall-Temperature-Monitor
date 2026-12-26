using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using RavenfallPcTemp.Models;

namespace RavenfallPcTemp.Views;

public partial class TaskbarTempWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_APPWINDOW = 0x00040000;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    private double? _offsetX;
    private bool _isLocked;
    private bool _isDragging;
    private int _dragStartCursorX;
    private int _dragStartWindowX;
    private RECT _lastTaskbarRect;
    private bool _initialPositioned;

    public event Action? OpenRequested;
    public event Action? HideRequested;
    public event Action? ExitRequested;
    public event Action<double>? OffsetXChanged;
    public event Action<bool>? LockChanged;

    public TaskbarTempWindow(double? savedOffsetX, bool isLocked)
    {
        InitializeComponent();

        _offsetX = savedOffsetX;
        _isLocked = isLocked;
        LockPositionMenuItem.IsChecked = isLocked;
        Cursor = isLocked ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeWE;

        Loaded += (_, _) => PositionOnTaskbar(forceRecalculate: true);
        SizeChanged += (_, _) =>
        {
            if (_initialPositioned)
                PositionOnTaskbar(forceRecalculate: false);
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            long exStyle = GetWindowLongPtrCompat(hwnd, GWL_EXSTYLE);
            exStyle |= WS_EX_TOOLWINDOW;
            exStyle &= ~WS_EX_APPWINDOW;
            SetWindowLongPtrCompat(hwnd, GWL_EXSTYLE, exStyle);
        }
    }

    public void UpdateTemps(HardwareSnapshot snapshot)
    {
        CpuTempText.Text = FormatTemp(snapshot.CpuTempC);

        var gpu = snapshot.Gpus.FirstOrDefault();
        GpuTempText.Text = FormatTemp(gpu?.TemperatureC);

        if (!_isDragging && IsVisible)
        {
            if (TryGetTaskbarRect(out var rect) && !rect.Equals(_lastTaskbarRect))
            {
                PositionOnTaskbar(forceRecalculate: true);
            }
            else
            {
                ReassertTopmost();
            }
        }
    }

    public void SetLocked(bool isLocked)
    {
        _isLocked = isLocked;
        LockPositionMenuItem.IsChecked = isLocked;
        Cursor = isLocked ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeWE;
    }

    public void ReassertTopmost()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    private void PositionOnTaskbar(bool forceRecalculate)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (!TryGetTaskbarRect(out var taskbarRect))
            return;

        _lastTaskbarRect = taskbarRect;

        if (!GetWindowRect(hwnd, out var winRect))
            return;

        int winWidth = Math.Max(1, winRect.Right - winRect.Left);
        int taskbarHeightPx = Math.Max(1, taskbarRect.Bottom - taskbarRect.Top);

        // Match the full taskbar height in WPF DIPs and physical pixels.
        var dpi = VisualTreeHelper.GetDpi(this);
        double taskbarHeightDip = taskbarHeightPx / dpi.DpiScaleY;
        if (Math.Abs(Height - taskbarHeightDip) > 0.5)
            Height = taskbarHeightDip;

        int targetY = taskbarRect.Top;

        int targetX;
        if (_offsetX.HasValue)
        {
            targetX = taskbarRect.Left + (int)Math.Round(_offsetX.Value);
        }
        else if (forceRecalculate || !_initialPositioned)
        {
            targetX = GetDefaultX(taskbarRect, winWidth);
        }
        else
        {
            targetX = winRect.Left;
        }

        int minX = taskbarRect.Left;
        int maxX = Math.Max(minX, taskbarRect.Right - winWidth);
        targetX = Math.Clamp(targetX, minX, maxX);

        SetWindowPos(hwnd, HWND_TOPMOST, targetX, targetY, winWidth, taskbarHeightPx,
            SWP_NOACTIVATE | SWP_SHOWWINDOW);

        _initialPositioned = true;
    }

    private static int GetDefaultX(RECT taskbarRect, int winWidth)
    {
        IntPtr shellTray = FindWindow("Shell_TrayWnd", null);
        if (shellTray != IntPtr.Zero)
        {
            IntPtr trayNotify = FindWindowEx(shellTray, IntPtr.Zero, "TrayNotifyWnd", null);
            if (trayNotify != IntPtr.Zero && GetWindowRect(trayNotify, out var notifyRect))
            {
                int notifyWidth = notifyRect.Right - notifyRect.Left;
                if (notifyWidth > 0 && notifyRect.Left > taskbarRect.Left + winWidth)
                {
                    return notifyRect.Left - winWidth - 10;
                }
            }
        }

        // Fallback: right side leaving space for system tray/clock.
        return Math.Max(taskbarRect.Left, taskbarRect.Right - winWidth - 220);
    }

    private static bool TryGetTaskbarRect(out RECT rect)
    {
        rect = default;
        IntPtr shellTray = FindWindow("Shell_TrayWnd", null);
        if (shellTray == IntPtr.Zero)
            return false;

        return GetWindowRect(shellTray, out rect) &&
               rect.Right > rect.Left &&
               rect.Bottom > rect.Top;
    }

    private static string FormatTemp(float? celsius)
    {
        if (!celsius.HasValue || float.IsNaN(celsius.Value) || celsius.Value <= 0f || celsius.Value > 150f)
            return "--°C";

        return $"{Math.Round(celsius.Value):0}°C";
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            OpenRequested?.Invoke();
            return;
        }

        if (_isLocked) return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (GetCursorPos(out var pt) && GetWindowRect(hwnd, out var winRect))
        {
            _isDragging = true;
            _dragStartCursorX = pt.X;
            _dragStartWindowX = winRect.Left;
            CaptureMouse();
            e.Handled = true;
        }
    }

    private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging) return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (!GetCursorPos(out var pt) || !TryGetTaskbarRect(out var taskbarRect) || !GetWindowRect(hwnd, out var winRect))
            return;

        int winWidth = Math.Max(1, winRect.Right - winRect.Left);
        int taskbarHeightPx = Math.Max(1, taskbarRect.Bottom - taskbarRect.Top);
        int deltaX = pt.X - _dragStartCursorX;

        int minX = taskbarRect.Left;
        int maxX = Math.Max(minX, taskbarRect.Right - winWidth);
        int targetX = Math.Clamp(_dragStartWindowX + deltaX, minX, maxX);
        int targetY = taskbarRect.Top;

        SetWindowPos(hwnd, HWND_TOPMOST, targetX, targetY, winWidth, taskbarHeightPx,
            SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;

        _isDragging = false;
        ReleaseMouseCapture();

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero &&
            TryGetTaskbarRect(out var taskbarRect) &&
            GetWindowRect(hwnd, out var winRect))
        {
            double newOffsetX = winRect.Left - taskbarRect.Left;
            _offsetX = newOffsetX;
            OffsetXChanged?.Invoke(newOffsetX);
        }

        e.Handled = true;
    }

    private void OnLockPositionClick(object sender, RoutedEventArgs e)
    {
        bool nextLocked = LockPositionMenuItem.IsChecked;
        SetLocked(nextLocked);
        LockChanged?.Invoke(nextLocked);
    }

    private void OnOpenClick(object sender, RoutedEventArgs e) => OpenRequested?.Invoke();
    private void OnHideClick(object sender, RoutedEventArgs e) => HideRequested?.Invoke();
    private void OnExitClick(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT : IEquatable<RECT>
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public bool Equals(RECT other) =>
            Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;

        public override bool Equals(object? obj) => obj is RECT other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
    private static extern long GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    private static extern long SetWindowLongPtr64(IntPtr hWnd, int nIndex, long dwNewLong);

    private static long GetWindowLongPtrCompat(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : GetWindowLong32(hWnd, nIndex);

    private static long SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, long dwNewLong) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : SetWindowLong32(hWnd, nIndex, (int)dwNewLong);
}
