using LibreHardwareMonitor.Hardware;
using RavenfallPcTemp.Models;

namespace RavenfallPcTemp.Services;

public sealed class HardwareMonitorService : IDisposable
{
    private readonly WmiInventoryService _wmiService = new();
    private readonly UpdateVisitor _updateVisitor = new();
    private readonly object _computerLock = new();

    private Computer? _computer;
    private StaticHardwareInventory _inventory = new();
    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private int _intervalMs = 1500;
    private string? _initError;
    private bool _disposed;

    public event Action<HardwareSnapshot>? SnapshotUpdated;

    public void Start(int intervalMs = 1500)
    {
        if (_disposed) return;

        _intervalMs = Math.Clamp(intervalMs, 500, 10000);
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _pollTask = Task.Run(async () =>
        {
            // 1. Collect static hardware inventory via WMI once off the UI thread.
            try
            {
                _inventory = _wmiService.Collect();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"WMI inventory error: {ex.Message}");
            }

            // 2. Initialize LibreHardwareMonitor (uses PawnIO on modern versions).
            InitializeComputer();

            // 3. Emit initial snapshot immediately, then loop every intervalMs.
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var snapshot = ReadSnapshot();
                    SnapshotUpdated?.Invoke(snapshot);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Sensor poll error: {ex.Message}");
                }

                try
                {
                    await Task.Delay(_intervalMs, token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, token);
    }

    public void UpdateInterval(int intervalMs)
    {
        _intervalMs = Math.Clamp(intervalMs, 500, 10000);
    }

    private void InitializeComputer()
    {
        lock (_computerLock)
        {
            try
            {
                _computer = new Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = true,
                    IsMemoryEnabled = true,
                    IsMotherboardEnabled = true,
                    IsStorageEnabled = true,
                    IsControllerEnabled = false,
                    IsNetworkEnabled = false,
                    IsPsuEnabled = false
                };

                _computer.Open();
                _initError = null;
            }
            catch (UnauthorizedAccessException)
            {
                _initError = "Administrator access is required to read low-level hardware sensors.";
                SafeCloseComputer();
            }
            catch (Exception ex)
            {
                _initError = $"Low-level sensor driver unavailable (ensure PawnIO is installed and run as Administrator): {ex.Message}";
                SafeCloseComputer();
            }
        }
    }

    private HardwareSnapshot ReadSnapshot()
    {
        var snapshot = new HardwareSnapshot
        {
            Inventory = _inventory,
            CpuName = !string.IsNullOrWhiteSpace(_inventory.CpuModel) ? _inventory.CpuModel : "Unknown CPU",
            UpdatedAt = DateTime.Now
        };

        // Pre-populate storage list from WMI so drives remain visible even if sensors are N/A.
        var storageByModel = new List<LiveStorageReading>();
        foreach (var d in _inventory.StorageDrives)
        {
            var reading = new LiveStorageReading
            {
                Model = d.Model,
                CapacityText = FormatCapacity(d.SizeGb),
                InterfaceText = string.IsNullOrWhiteSpace(d.MediaType)
                    ? d.Interface
                    : $"{d.Interface} · {d.MediaType}"
            };
            storageByModel.Add(reading);
        }

        // Pre-populate GPUs from WMI.
        var gpuReadings = new List<LiveGpuReading>();
        foreach (var g in _inventory.Gpus)
        {
            gpuReadings.Add(new LiveGpuReading
            {
                Name = g.Name,
                VramGb = g.VramGb
            });
        }

        bool anyTempFound = false;

        lock (_computerLock)
        {
            if (_computer != null)
            {
                try
                {
                    _computer.Accept(_updateVisitor);

                    foreach (var hw in _computer.Hardware)
                    {
                        switch (hw.HardwareType)
                        {
                            case HardwareType.Cpu:
                                ReadCpu(hw, snapshot, ref anyTempFound);
                                break;

                            case HardwareType.GpuNvidia:
                            case HardwareType.GpuAmd:
                            case HardwareType.GpuIntel:
                                ReadGpu(hw, gpuReadings, ref anyTempFound);
                                break;

                            case HardwareType.Memory:
                                ReadMemory(hw, snapshot, ref anyTempFound);
                                break;

                            case HardwareType.Motherboard:
                                ReadMotherboard(hw, snapshot, ref anyTempFound);
                                break;

                            case HardwareType.Storage:
                                ReadStorage(hw, storageByModel, ref anyTempFound);
                                break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    snapshot.HasDriverWarning = true;
                    snapshot.StatusMessage = $"Sensor read interrupted: {ex.Message}";
                }
            }
        }

        snapshot.Gpus = gpuReadings;
        snapshot.StorageDrives = storageByModel;

        if (!string.IsNullOrWhiteSpace(_initError))
        {
            snapshot.HasDriverWarning = true;
            snapshot.StatusMessage = _initError;
        }
        else if (!anyTempFound && !snapshot.HasDriverWarning)
        {
            snapshot.HasDriverWarning = true;
            snapshot.StatusMessage =
                "No temperature sensors reported. Ensure Ravenfall is running as Administrator and the PawnIO driver is installed (used by LibreHardwareMonitorLib).";
        }

        return snapshot;
    }

    private static void ReadCpu(IHardware hw, HardwareSnapshot snapshot, ref bool anyTempFound)
    {
        if (!string.IsNullOrWhiteSpace(hw.Name))
            snapshot.CpuName = hw.Name;

        var tempSensors = hw.Sensors
            .Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Value.Value > 0f)
            .ToList();

        ISensor? bestTemp =
            tempSensors.FirstOrDefault(s => s.Name.Contains("Tctl/Tdie", StringComparison.OrdinalIgnoreCase)) ??
            tempSensors.FirstOrDefault(s => s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase)) ??
            tempSensors.FirstOrDefault(s => s.Name.Contains("Core Average", StringComparison.OrdinalIgnoreCase)) ??
            tempSensors.FirstOrDefault(s => s.Name.Contains("Core Max", StringComparison.OrdinalIgnoreCase)) ??
            tempSensors.FirstOrDefault(s => s.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase)) ??
            tempSensors.FirstOrDefault();

        if (bestTemp?.Value != null)
        {
            snapshot.CpuTempC = bestTemp.Value;
            anyTempFound = true;
        }

        // Average active core clock (ignore bus clock).
        var clocks = hw.Sensors
            .Where(s => s.SensorType == SensorType.Clock &&
                        s.Value.HasValue &&
                        s.Value.Value > 100f &&
                        !s.Name.Contains("Bus", StringComparison.OrdinalIgnoreCase))
            .Select(s => s.Value!.Value)
            .ToList();

        if (clocks.Count > 0)
            snapshot.CpuClockMHz = clocks.Average();
    }

    private static void ReadGpu(IHardware hw, List<LiveGpuReading> gpuReadings, ref bool anyTempFound)
    {
        var tempSensors = hw.Sensors
            .Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Value.Value > 0f)
            .ToList();

        ISensor? bestTemp =
            tempSensors.FirstOrDefault(s => s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase)) ??
            tempSensors.FirstOrDefault(s => s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase)) ??
            tempSensors.FirstOrDefault(s => s.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase)) ??
            tempSensors.FirstOrDefault();

        var loadSensors = hw.Sensors
            .Where(s => s.SensorType == SensorType.Load && s.Value.HasValue)
            .ToList();

        ISensor? coreLoad =
            loadSensors.FirstOrDefault(s => s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase)) ??
            loadSensors.FirstOrDefault(s => s.Name.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase)) ??
            loadSensors.FirstOrDefault();

        if (bestTemp?.Value != null)
            anyTempFound = true;

        var existing = gpuReadings.FirstOrDefault(g =>
            g.Name.Equals(hw.Name, StringComparison.OrdinalIgnoreCase) ||
            g.Name.Contains(hw.Name, StringComparison.OrdinalIgnoreCase) ||
            hw.Name.Contains(g.Name, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            existing.TemperatureC = bestTemp?.Value;
            existing.LoadPercent = coreLoad?.Value;
        }
        else
        {
            gpuReadings.Add(new LiveGpuReading
            {
                Name = hw.Name,
                TemperatureC = bestTemp?.Value,
                LoadPercent = coreLoad?.Value
            });
        }
    }

    private static void ReadMemory(IHardware hw, HardwareSnapshot snapshot, ref bool anyTempFound)
    {
        var tempSensors = hw.Sensors
            .Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Value.Value > 0f)
            .ToList();

        if (tempSensors.Count > 0)
        {
            snapshot.RamTempC = tempSensors.Average(s => s.Value!.Value);
            anyTempFound = true;
        }

        var loadSensor = hw.Sensors.FirstOrDefault(s =>
            s.SensorType == SensorType.Load &&
            s.Name.Equals("Memory", StringComparison.OrdinalIgnoreCase) &&
            s.Value.HasValue);

        if (loadSensor?.Value != null)
            snapshot.RamLoadPercent = loadSensor.Value;
    }

    private static void ReadMotherboard(IHardware hw, HardwareSnapshot snapshot, ref bool anyTempFound)
    {
        var allTemps = new List<ISensor>();
        CollectTempsRecursive(hw, allTemps);

        ISensor? best =
            allTemps.FirstOrDefault(s => s.Name.Contains("Chipset", StringComparison.OrdinalIgnoreCase)) ??
            allTemps.FirstOrDefault(s => s.Name.Contains("VRM", StringComparison.OrdinalIgnoreCase)) ??
            allTemps.FirstOrDefault(s => s.Name.Contains("MOS", StringComparison.OrdinalIgnoreCase)) ??
            allTemps.FirstOrDefault(s => s.Name.Contains("System", StringComparison.OrdinalIgnoreCase)) ??
            allTemps.FirstOrDefault(s => s.Name.Contains("Motherboard", StringComparison.OrdinalIgnoreCase)) ??
            allTemps.FirstOrDefault(s => s.Value.HasValue && s.Value.Value > 10f && s.Value.Value < 110f);

        if (best?.Value != null)
        {
            snapshot.MotherboardTempC = best.Value;
            snapshot.MotherboardSensorLabel = best.Name;
            anyTempFound = true;
        }
    }

    private static void CollectTempsRecursive(IHardware hw, List<ISensor> results)
    {
        foreach (var s in hw.Sensors)
        {
            if (s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Value.Value > 0f && s.Value.Value < 125f)
                results.Add(s);
        }

        foreach (var sub in hw.SubHardware)
        {
            CollectTempsRecursive(sub, results);
        }
    }

    private static void ReadStorage(IHardware hw, List<LiveStorageReading> storageList, ref bool anyTempFound)
    {
        var tempSensors = hw.Sensors
            .Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Value.Value > 0f && s.Value.Value < 120f)
            .ToList();

        ISensor? temp =
            tempSensors.FirstOrDefault(s => s.Name.Equals("Temperature", StringComparison.OrdinalIgnoreCase)) ??
            tempSensors.FirstOrDefault();

        if (temp?.Value != null)
            anyTempFound = true;

        var existing = storageList.FirstOrDefault(d =>
            d.Model.Equals(hw.Name, StringComparison.OrdinalIgnoreCase) ||
            d.Model.Contains(hw.Name, StringComparison.OrdinalIgnoreCase) ||
            hw.Name.Contains(d.Model, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            existing.TemperatureC = temp?.Value;
        }
        else
        {
            storageList.Add(new LiveStorageReading
            {
                Model = hw.Name,
                InterfaceText = hw.Name.Contains("NVMe", StringComparison.OrdinalIgnoreCase) ? "NVMe" : "Drive",
                TemperatureC = temp?.Value
            });
        }
    }

    private static string FormatCapacity(double sizeGb)
    {
        if (sizeGb <= 0) return string.Empty;
        if (sizeGb >= 1000) return $"{sizeGb / 1000.0:0.##} TB";
        return $"{Math.Round(sizeGb):0} GB";
    }

    private void SafeCloseComputer()
    {
        try
        {
            _computer?.Close();
        }
        catch
        {
            // Ignore shutdown errors.
        }
        finally
        {
            _computer = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _cts?.Cancel();
        try
        {
            _pollTask?.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Ignore timeout.
        }

        lock (_computerLock)
        {
            SafeCloseComputer();
        }

        _cts?.Dispose();
    }

    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer)
        {
            computer.Traverse(this);
        }

        public void VisitHardware(IHardware hardware)
        {
            hardware.Update();
            foreach (var subHardware in hardware.SubHardware)
                subHardware.Accept(this);
        }

        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }
}
