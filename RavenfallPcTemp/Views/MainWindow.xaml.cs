using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Shapes;
using RavenfallPcTemp.Models;
using RavenfallPcTemp.Services;

namespace RavenfallPcTemp.Views;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService = new();
    private readonly HardwareMonitorService _monitorService = new();
    private readonly TrayIconService _trayService;
    private readonly AppSettings _settings;
    private readonly ObservableCollection<SummaryTempRow> _gpuRows = new();
    private readonly ObservableCollection<SummaryTempRow> _storageRows = new();

    private MiniPillWindow? _miniPill;
    private HardwareSnapshot? _latestSnapshot;
    private bool _isExplicitExit;
    private bool _staticPopulated;

    public MainWindow()
    {
        InitializeComponent();

        var asmVersion = Assembly.GetExecutingAssembly().GetName().Version;
        string versionTag = asmVersion != null
            ? $"v{asmVersion.Major}.{asmVersion.Minor}.{Math.Max(0, asmVersion.Build)}"
            : "v1.0.0";
        Title = $"Ravenfall Temperature Monitor {versionTag}";
        AppVersionText.Text = versionTag;

        _settings = _settingsService.Load();
        _trayService = new TrayIconService(_settings.TaskbarTempOffsetX, _settings.TaskbarTempLocked);

        GpuList.ItemsSource = _gpuRows;
        StorageList.ItemsSource = _storageRows;

        if (_settings.WindowWidth is >= 620) Width = _settings.WindowWidth.Value;
        if (_settings.WindowHeight is >= 400 and <= 700) Height = _settings.WindowHeight.Value;

        TaskbarToggle.IsChecked = _settings.ShowTaskbarTemps;
        MiniPillToggle.IsChecked = _settings.ShowMiniPill;

        _trayService.OpenRequested += () => Dispatcher.Invoke(RestoreFromTray);
        _trayService.HideRequested += () => Dispatcher.Invoke(() => ApplyTaskbarTempsState(false, save: true));
        _trayService.ExitRequested += () => Dispatcher.Invoke(ExitApplication);
        _trayService.OffsetXChanged += offsetX =>
        {
            _settings.TaskbarTempOffsetX = offsetX;
            _settingsService.Save(_settings);
        };
        _trayService.LockChanged += isLocked =>
        {
            _settings.TaskbarTempLocked = isLocked;
            _settingsService.Save(_settings);
        };

        _trayService.SetVisible(_settings.ShowTaskbarTemps);

        if (_settings.ShowMiniPill)
            ShowMiniPill();

        UpdateTrayHint();

        StateChanged += OnWindowStateChanged;
        Closing += OnWindowClosing;

        _monitorService.SnapshotUpdated += OnSnapshotUpdated;
        _monitorService.Start(_settings.RefreshIntervalMs);
    }

    private void OnSnapshotUpdated(HardwareSnapshot snapshot)
    {
        _latestSnapshot = snapshot;

        Dispatcher.BeginInvoke(() =>
        {
            ApplySnapshot(snapshot);
            _trayService.Update(snapshot);
            _miniPill?.UpdateTemps(snapshot);
        });
    }

    private void ApplySnapshot(HardwareSnapshot snapshot)
    {
        var inv = snapshot.Inventory;

        // Populate static OS line once ready.
        if (!_staticPopulated || OsLineText.Text == "Detecting...")
        {
            string osLine = string.IsNullOrWhiteSpace(inv.OsBuildDetail)
                ? inv.OsSummary
                : $"{inv.OsSummary} ({inv.OsBuildDetail})";
            SetTextIfChanged(OsLineText, osLine);

            _staticPopulated = true;
        }

        // Driver / permission banner
        if (snapshot.HasDriverWarning && !string.IsNullOrWhiteSpace(snapshot.StatusMessage))
        {
            NoticeText.Text = snapshot.StatusMessage;
            NoticeBanner.Visibility = Visibility.Visible;
            LiveDot.Fill = (SolidColorBrush)FindResource("TempWarmFgBrush");
        }
        else
        {
            NoticeBanner.Visibility = Visibility.Collapsed;
            LiveDot.Fill = (SolidColorBrush)FindResource("TempCoolFgBrush");
        }

        UpdatedText.Text = $"Updated {snapshot.UpdatedAt:HH:mm:ss}";

        // CPU
        var cpuParts = new List<string> { snapshot.CpuName };
        if (inv.CpuCores > 0 || inv.CpuThreads > 0)
            cpuParts.Add($"{inv.CpuCores}C/{inv.CpuThreads}T");
        if (snapshot.CpuClockMHz.HasValue)
            cpuParts.Add($"{snapshot.CpuClockMHz.Value / 1000.0:0.00} GHz");
        else if (inv.CpuBaseClockMHz.HasValue)
            cpuParts.Add($"{inv.CpuBaseClockMHz.Value / 1000.0:0.00} GHz base");
        SetTextIfChanged(CpuLineText, string.Join(" · ", cpuParts));
        ApplyInlineTemp(CpuTempPanel, CpuTempDot, CpuTempText, snapshot.CpuTempC, snapshot.CpuFormattedTemp, snapshot.CpuSeverity);

        // RAM
        var ramTitleParts = new List<string>();
        if (inv.RamTotalGb > 0) ramTitleParts.Add($"{inv.RamTotalGb:0.#} GB");
        if (!string.IsNullOrWhiteSpace(inv.RamType) && inv.RamType != "Unknown") ramTitleParts.Add(inv.RamType);
        if (inv.RamSpeedMHz.HasValue) ramTitleParts.Add($"{inv.RamSpeedMHz.Value} MHz");

        var ramParts = new List<string>();
        ramParts.Add(ramTitleParts.Count > 0 ? string.Join(" ", ramTitleParts) : "System Memory");
        if (inv.RamStickCount > 0)
        {
            string slotSuffix = inv.RamTotalSlots > 0 ? $" of {inv.RamTotalSlots} slots" : string.Empty;
            ramParts.Add($"{inv.RamStickCount} {(inv.RamStickCount == 1 ? "stick" : "sticks")}{slotSuffix}");
        }
        if (snapshot.RamLoadPercent.HasValue)
            ramParts.Add($"Usage {Math.Round(snapshot.RamLoadPercent.Value):0}%");
        SetTextIfChanged(RamLineText, string.Join(" · ", ramParts));
        ApplyInlineTemp(RamTempPanel, RamTempDot, RamTempText, snapshot.RamTempC, snapshot.RamFormattedTemp, snapshot.RamSeverity);

        // Motherboard
        string moboName = string.Join(" ", new[] { inv.MotherboardManufacturer, inv.MotherboardModel }
            .Where(s => !string.IsNullOrWhiteSpace(s) && !s.Equals("Unknown", StringComparison.OrdinalIgnoreCase)));
        if (string.IsNullOrWhiteSpace(moboName)) moboName = "Unknown Motherboard";
        string biosSuffix = !string.IsNullOrWhiteSpace(inv.BiosVersion) && inv.BiosVersion != "Unknown"
            ? $" (BIOS {inv.BiosVersion})"
            : string.Empty;
        SetTextIfChanged(MoboLineText, $"{moboName}{biosSuffix}");
        ApplyInlineTemp(MoboTempPanel, MoboTempDot, MoboTempText, snapshot.MotherboardTempC, snapshot.MotherboardFormattedTemp, snapshot.MotherboardSeverity);

        // Graphics (update in place so text selection is preserved across refreshes)
        var gpuData = snapshot.Gpus.Select(g =>
        {
            var parts = new List<string> { g.Name };
            if (g.VramGb.HasValue && g.VramGb.Value > 0)
                parts.Add($"{g.VramGb.Value:0.#} GB VRAM");
            if (g.LoadPercent.HasValue)
                parts.Add($"Load {g.FormattedLoad}");

            bool hasTemp = g.Severity != TempSeverity.Unknown;
            return (
                Line: string.Join(" · ", parts),
                TempText: g.FormattedTemp,
                TempFg: GetTempForeground(g.Severity),
                TempVisibility: hasTemp ? Visibility.Visible : Visibility.Collapsed);
        }).ToList();
        SyncRows(_gpuRows, gpuData);
        GpuEmptyText.Visibility = _gpuRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Storage (update in place so text selection is preserved across refreshes)
        var storageData = snapshot.StorageDrives.Select(d =>
        {
            var parts = new List<string> { d.Model };
            var specParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(d.CapacityText)) specParts.Add(d.CapacityText);
            if (!string.IsNullOrWhiteSpace(d.InterfaceText)) specParts.Add(d.InterfaceText);
            if (specParts.Count > 0) parts.Add(string.Join(" ", specParts));

            bool hasTemp = d.Severity != TempSeverity.Unknown;
            return (
                Line: string.Join(" · ", parts),
                TempText: d.FormattedTemp,
                TempFg: GetTempForeground(d.Severity),
                TempVisibility: hasTemp ? Visibility.Visible : Visibility.Collapsed);
        }).ToList();
        SyncRows(_storageRows, storageData);
        StorageEmptyText.Visibility = _storageRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyInlineTemp(
        StackPanel panel,
        Ellipse dot,
        TextBlock textBlock,
        float? celsius,
        string formattedText,
        TempSeverity severity)
    {
        if (!celsius.HasValue || severity == TempSeverity.Unknown)
        {
            panel.Visibility = Visibility.Collapsed;
            return;
        }

        var brush = GetTempForeground(severity);
        dot.Fill = brush;
        textBlock.Text = formattedText;
        textBlock.Foreground = brush;
        panel.Visibility = Visibility.Visible;
    }

    private SolidColorBrush GetTempForeground(TempSeverity severity) => severity switch
    {
        TempSeverity.Cool => (SolidColorBrush)FindResource("TempCoolFgBrush"),
        TempSeverity.Warm => (SolidColorBrush)FindResource("TempWarmFgBrush"),
        TempSeverity.Hot => (SolidColorBrush)FindResource("TempHotFgBrush"),
        _ => (SolidColorBrush)FindResource("TempUnknownFgBrush")
    };

    private void OnTaskbarToggleChanged(object sender, RoutedEventArgs e)
    {
        bool enabled = TaskbarToggle.IsChecked == true;
        ApplyTaskbarTempsState(enabled, save: true);
    }

    private void ApplyTaskbarTempsState(bool enabled, bool save)
    {
        _settings.ShowTaskbarTemps = enabled;
        TaskbarToggle.IsChecked = enabled;

        _trayService.SetVisible(enabled);
        if (enabled && _latestSnapshot != null)
            _trayService.Update(_latestSnapshot);

        if (!enabled && !IsVisible)
            RestoreFromTray();

        UpdateTrayHint();

        if (save)
            _settingsService.Save(_settings);
    }

    private void OnMiniPillToggleChanged(object sender, RoutedEventArgs e)
    {
        bool enabled = MiniPillToggle.IsChecked == true;
        ApplyMiniPillState(enabled, save: true);
    }

    private void ApplyMiniPillState(bool enabled, bool save)
    {
        _settings.ShowMiniPill = enabled;
        MiniPillToggle.IsChecked = enabled;

        if (enabled)
            ShowMiniPill();
        else
            CloseMiniPill();

        if (save)
            _settingsService.Save(_settings);
    }

    private void ShowMiniPill()
    {
        if (_miniPill != null) return;

        _miniPill = new MiniPillWindow(_settings.MiniPillLeft, _settings.MiniPillTop);
        _miniPill.OpenRequested += RestoreFromTray;
        _miniPill.HideRequested += () => ApplyMiniPillState(false, save: true);
        _miniPill.ExitRequested += ExitApplication;
        _miniPill.PositionChanged += (left, top) =>
        {
            _settings.MiniPillLeft = left;
            _settings.MiniPillTop = top;
            _settingsService.Save(_settings);
        };

        if (_latestSnapshot != null)
            _miniPill.UpdateTemps(_latestSnapshot);

        _miniPill.Show();
    }

    private void CloseMiniPill()
    {
        if (_miniPill == null) return;
        _miniPill.Close();
        _miniPill = null;
    }

    private void UpdateTrayHint()
    {
        TrayHintText.Text = _settings.ShowTaskbarTemps
            ? "Close hides to tray · Right-click taskbar temps to lock, open, hide, or exit"
            : "Close hides to tray · Use the tray icon right-click menu to exit";
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            Hide();
            ShowInTaskbar = false;
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!_isExplicitExit)
        {
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
            return;
        }

        _settings.WindowWidth = ActualWidth >= 620 ? ActualWidth : _settings.WindowWidth;
        _settings.WindowHeight = ActualHeight >= 400 ? ActualHeight : _settings.WindowHeight;
        _settingsService.Save(_settings);

        CleanupResources();
    }

    private void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    private void OnAboutLinkNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://ravenfall.uk")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to open link: {ex.Message}");
        }
        e.Handled = true;
    }

    private void ExitApplication()
    {
        _isExplicitExit = true;
        CleanupResources();
        System.Windows.Application.Current.Shutdown();
    }

    private void CleanupResources()
    {
        _monitorService.SnapshotUpdated -= OnSnapshotUpdated;
        _monitorService.Dispose();
        CloseMiniPill();
        _trayService.Dispose();
    }

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_CAPTION_COLOR = 35;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            int useDark = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));

            // Match Steam chrome (#171D25) in BGR COLORREF format on Windows 11.
            int captionColor = 0x00251D17;
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));
        }
    }

    private static void SetTextIfChanged(System.Windows.Controls.TextBox textBox, string value)
    {
        if (!string.Equals(textBox.Text, value, StringComparison.Ordinal))
            textBox.Text = value;
    }

    private static void SyncRows(
        ObservableCollection<SummaryTempRow> target,
        List<(string Line, string TempText, SolidColorBrush TempFg, Visibility TempVisibility)> source)
    {
        while (target.Count > source.Count)
            target.RemoveAt(target.Count - 1);

        for (int i = 0; i < source.Count; i++)
        {
            var item = source[i];
            if (i < target.Count)
            {
                var row = target[i];
                row.Line = item.Line;
                row.TempText = item.TempText;
                row.TempFg = item.TempFg;
                row.TempVisibility = item.TempVisibility;
            }
            else
            {
                target.Add(new SummaryTempRow(item.Line, item.TempText, item.TempFg, item.TempVisibility));
            }
        }
    }

    private sealed class SummaryTempRow : INotifyPropertyChanged
    {
        private string _line;
        private string _tempText;
        private SolidColorBrush _tempFg;
        private Visibility _tempVisibility;

        public SummaryTempRow(string line, string tempText, SolidColorBrush tempFg, Visibility tempVisibility)
        {
            _line = line;
            _tempText = tempText;
            _tempFg = tempFg;
            _tempVisibility = tempVisibility;
        }

        public string Line
        {
            get => _line;
            set
            {
                if (!string.Equals(_line, value, StringComparison.Ordinal))
                {
                    _line = value;
                    OnPropertyChanged();
                }
            }
        }

        public string TempText
        {
            get => _tempText;
            set
            {
                if (!string.Equals(_tempText, value, StringComparison.Ordinal))
                {
                    _tempText = value;
                    OnPropertyChanged();
                }
            }
        }

        public SolidColorBrush TempFg
        {
            get => _tempFg;
            set
            {
                if (!ReferenceEquals(_tempFg, value))
                {
                    _tempFg = value;
                    OnPropertyChanged();
                }
            }
        }

        public Visibility TempVisibility
        {
            get => _tempVisibility;
            set
            {
                if (_tempVisibility != value)
                {
                    _tempVisibility = value;
                    OnPropertyChanged();
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
