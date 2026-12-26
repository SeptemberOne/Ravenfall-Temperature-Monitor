namespace RavenfallPcTemp.Models;

public sealed class AppSettings
{
    public bool ShowTaskbarTemps { get; set; }
    public bool ShowMiniPill { get; set; }
    public int RefreshIntervalMs { get; set; } = 1500;
    public double? TaskbarTempOffsetX { get; set; }
    public bool TaskbarTempLocked { get; set; }
    public double? MiniPillLeft { get; set; }
    public double? MiniPillTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
}
