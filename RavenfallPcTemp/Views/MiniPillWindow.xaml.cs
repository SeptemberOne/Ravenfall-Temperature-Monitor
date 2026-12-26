using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RavenfallPcTemp.Models;

namespace RavenfallPcTemp.Views;

public partial class MiniPillWindow : Window
{
    public event Action? OpenRequested;
    public event Action? HideRequested;
    public event Action? ExitRequested;
    public event Action<double, double>? PositionChanged;

    public MiniPillWindow(double? savedLeft, double? savedTop)
    {
        InitializeComponent();

        if (savedLeft.HasValue && savedTop.HasValue && IsWithinVirtualScreen(savedLeft.Value, savedTop.Value))
        {
            Left = savedLeft.Value;
            Top = savedTop.Value;
        }
        else
        {
            // Default position: bottom-right just above the taskbar.
            var workArea = SystemParameters.WorkArea;
            Left = Math.Max(workArea.Left + 8, workArea.Right - 175);
            Top = Math.Max(workArea.Top + 8, workArea.Bottom - 44);
        }
    }

    public void UpdateTemps(HardwareSnapshot snapshot)
    {
        CpuTempText.Text = snapshot.CpuFormattedTemp;
        CpuTempText.Foreground = GetForegroundBrush(snapshot.CpuSeverity);

        var gpu = snapshot.Gpus.FirstOrDefault();
        GpuTempText.Text = gpu?.FormattedTemp ?? "N/A";
        GpuTempText.Foreground = GetForegroundBrush(gpu?.Severity ?? TempSeverity.Unknown);
    }

    private SolidColorBrush GetForegroundBrush(TempSeverity severity) => severity switch
    {
        TempSeverity.Cool => (SolidColorBrush)FindResource("TempCoolFgBrush"),
        TempSeverity.Warm => (SolidColorBrush)FindResource("TempWarmFgBrush"),
        TempSeverity.Hot => (SolidColorBrush)FindResource("TempHotFgBrush"),
        _ => (SolidColorBrush)FindResource("TempUnknownFgBrush")
    };

    private static bool IsWithinVirtualScreen(double left, double top)
    {
        return left >= SystemParameters.VirtualScreenLeft - 20 &&
               left <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 40 &&
               top >= SystemParameters.VirtualScreenTop - 20 &&
               top <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 20;
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            OpenRequested?.Invoke();
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
            PositionChanged?.Invoke(Left, Top);
        }
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        PositionChanged?.Invoke(Left, Top);
    }

    private void OnOpenClick(object sender, RoutedEventArgs e) => OpenRequested?.Invoke();
    private void OnHideClick(object sender, RoutedEventArgs e) => HideRequested?.Invoke();
    private void OnExitClick(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();
}
