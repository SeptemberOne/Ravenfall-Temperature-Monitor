namespace RavenfallPcTemp.Models;

public enum TempSeverity
{
    Unknown,
    Cool,
    Warm,
    Hot
}

public static class TempClassifier
{
    public static TempSeverity Classify(float? celsius, bool isStorage = false)
    {
        if (!celsius.HasValue || float.IsNaN(celsius.Value) || celsius.Value <= 0f || celsius.Value > 150f)
            return TempSeverity.Unknown;

        if (isStorage)
        {
            if (celsius.Value < 45f) return TempSeverity.Cool;
            if (celsius.Value < 60f) return TempSeverity.Warm;
            return TempSeverity.Hot;
        }

        if (celsius.Value < 60f) return TempSeverity.Cool;
        if (celsius.Value < 80f) return TempSeverity.Warm;
        return TempSeverity.Hot;
    }

    public static string FormatTemp(float? celsius)
    {
        if (!celsius.HasValue || float.IsNaN(celsius.Value) || celsius.Value <= 0f || celsius.Value > 150f)
            return "N/A";

        return $"{Math.Round(celsius.Value):0}°C";
    }
}

public sealed class StaticHardwareInventory
{
    public string OsSummary { get; set; } = "Detecting...";
    public string OsBuildDetail { get; set; } = string.Empty;

    public string CpuModel { get; set; } = "Unknown CPU";
    public int CpuCores { get; set; }
    public int CpuThreads { get; set; }
    public double? CpuBaseClockMHz { get; set; }

    public List<StaticGpuInfo> Gpus { get; set; } = new();

    public double RamTotalGb { get; set; }
    public string RamType { get; set; } = "Unknown";
    public int? RamSpeedMHz { get; set; }
    public int RamStickCount { get; set; }
    public int RamTotalSlots { get; set; }

    public string MotherboardManufacturer { get; set; } = "Unknown";
    public string MotherboardModel { get; set; } = "Unknown";
    public string BiosVersion { get; set; } = "Unknown";

    public List<StaticStorageInfo> StorageDrives { get; set; } = new();
    public List<NetworkAdapterInfo> NetworkAdapters { get; set; } = new();
    public List<string> AudioDevices { get; set; } = new();
    public List<DisplayMonitorInfo> Displays { get; set; } = new();
}

public sealed class StaticGpuInfo
{
    public string Name { get; set; } = "Unknown GPU";
    public double? VramGb { get; set; }
}

public sealed class StaticStorageInfo
{
    public string Model { get; set; } = "Unknown Drive";
    public double SizeGb { get; set; }
    public string Interface { get; set; } = "Unknown";
    public string MediaType { get; set; } = string.Empty;
}

public sealed class NetworkAdapterInfo
{
    public string Name { get; set; } = "Unknown Adapter";
    public string ConnectionType { get; set; } = "Network";
    public string SpeedText { get; set; } = string.Empty;
}

public sealed class DisplayMonitorInfo
{
    public string Name { get; set; } = "Display";
    public string Resolution { get; set; } = "Unknown";
    public int? RefreshRateHz { get; set; }
    public bool IsPrimary { get; set; }
}

public sealed class LiveGpuReading
{
    public string Name { get; set; } = "GPU";
    public float? TemperatureC { get; set; }
    public float? LoadPercent { get; set; }
    public double? VramGb { get; set; }
    public TempSeverity Severity => TempClassifier.Classify(TemperatureC);
    public string FormattedTemp => TempClassifier.FormatTemp(TemperatureC);
    public string FormattedLoad => LoadPercent.HasValue ? $"{Math.Round(LoadPercent.Value):0}%" : "N/A";
}

public sealed class LiveStorageReading
{
    public string Model { get; set; } = "Storage Drive";
    public string CapacityText { get; set; } = string.Empty;
    public string InterfaceText { get; set; } = string.Empty;
    public float? TemperatureC { get; set; }
    public TempSeverity Severity => TempClassifier.Classify(TemperatureC, isStorage: true);
    public string FormattedTemp => TempClassifier.FormatTemp(TemperatureC);
}

public sealed class HardwareSnapshot
{
    public StaticHardwareInventory Inventory { get; set; } = new();

    public string CpuName { get; set; } = "Detecting...";
    public float? CpuTempC { get; set; }
    public float? CpuClockMHz { get; set; }
    public TempSeverity CpuSeverity => TempClassifier.Classify(CpuTempC);
    public string CpuFormattedTemp => TempClassifier.FormatTemp(CpuTempC);

    public List<LiveGpuReading> Gpus { get; set; } = new();

    public float? RamTempC { get; set; }
    public float? RamLoadPercent { get; set; }
    public TempSeverity RamSeverity => TempClassifier.Classify(RamTempC);
    public string RamFormattedTemp => TempClassifier.FormatTemp(RamTempC);

    public float? MotherboardTempC { get; set; }
    public string MotherboardSensorLabel { get; set; } = string.Empty;
    public TempSeverity MotherboardSeverity => TempClassifier.Classify(MotherboardTempC);
    public string MotherboardFormattedTemp => TempClassifier.FormatTemp(MotherboardTempC);

    public List<LiveStorageReading> StorageDrives { get; set; } = new();

    public string? StatusMessage { get; set; }
    public bool HasDriverWarning { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
