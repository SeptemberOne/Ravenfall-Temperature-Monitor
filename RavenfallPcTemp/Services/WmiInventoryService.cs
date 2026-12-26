using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using RavenfallPcTemp.Models;

namespace RavenfallPcTemp.Services;

public sealed class WmiInventoryService
{
    public StaticHardwareInventory Collect()
    {
        var inv = new StaticHardwareInventory();

        PopulateOs(inv);
        PopulateCpu(inv);
        PopulateGpus(inv);
        PopulateRam(inv);
        PopulateMotherboardAndBios(inv);
        PopulateStorage(inv);
        PopulateNetwork(inv);
        PopulateAudio(inv);
        PopulateDisplays(inv);

        return inv;
    }

    private static void PopulateOs(StaticHardwareInventory inv)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Caption, Version, BuildNumber, OSArchitecture FROM Win32_OperatingSystem");
            foreach (ManagementObject obj in searcher.Get())
            {
                string caption = SafeString(obj["Caption"])
                    .Replace("Microsoft ", string.Empty, StringComparison.OrdinalIgnoreCase)
                    .Trim();
                string version = SafeString(obj["Version"]);
                string build = SafeString(obj["BuildNumber"]);
                string arch = SafeString(obj["OSArchitecture"]);

                // Windows 11 display version (e.g., 24H2) from registry when available.
                string displayVersion = ReadRegistryString(
                    @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion");

                inv.OsSummary = string.IsNullOrWhiteSpace(caption) ? "Windows" : caption;
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(displayVersion)) parts.Add(displayVersion);
                if (!string.IsNullOrWhiteSpace(build)) parts.Add($"Build {build}");
                else if (!string.IsNullOrWhiteSpace(version)) parts.Add($"v{version}");
                if (!string.IsNullOrWhiteSpace(arch)) parts.Add(arch);

                inv.OsBuildDetail = string.Join(" · ", parts);
                break;
            }
        }
        catch
        {
            inv.OsSummary = Environment.OSVersion.VersionString;
        }
    }

    private static void PopulateCpu(StaticHardwareInventory inv)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor");
            foreach (ManagementObject obj in searcher.Get())
            {
                inv.CpuModel = CleanWhitespace(SafeString(obj["Name"]));
                inv.CpuCores = SafeInt(obj["NumberOfCores"]);
                inv.CpuThreads = SafeInt(obj["NumberOfLogicalProcessors"]);
                int maxClock = SafeInt(obj["MaxClockSpeed"]);
                if (maxClock > 0) inv.CpuBaseClockMHz = maxClock;
                break;
            }
        }
        catch
        {
            // Keep defaults.
        }
    }

    private static void PopulateGpus(StaticHardwareInventory inv)
    {
        try
        {
            var registryVram = ReadGpuVramFromRegistry();

            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, AdapterRAM FROM Win32_VideoController");
            foreach (ManagementObject obj in searcher.Get())
            {
                string name = CleanWhitespace(SafeString(obj["Name"]));
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                // Skip virtual / basic remote display adapters if real GPUs exist.
                if (name.Contains("Microsoft Basic Display", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Remote Display", StringComparison.OrdinalIgnoreCase))
                    continue;

                double? vramGb = null;
                if (registryVram.TryGetValue(name, out double regGb) && regGb > 0)
                {
                    vramGb = regGb;
                }
                else
                {
                    long bytes = SafeLong(obj["AdapterRAM"]);
                    if (bytes > 0)
                        vramGb = Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 1);
                }

                inv.Gpus.Add(new StaticGpuInfo
                {
                    Name = name,
                    VramGb = vramGb
                });
            }
        }
        catch
        {
            // Keep empty list.
        }
    }

    private static Dictionary<string, double> ReadGpuVramFromRegistry()
    {
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        const string displayClassKey =
            @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

        try
        {
            using var baseKey = Registry.LocalMachine.OpenSubKey(displayClassKey);
            if (baseKey == null) return result;

            foreach (string subName in baseKey.GetSubKeyNames())
            {
                if (subName.Length != 4 || !subName.All(char.IsDigit))
                    continue;

                using var subKey = baseKey.OpenSubKey(subName);
                if (subKey == null) continue;

                string? driverDesc = subKey.GetValue("DriverDesc") as string;
                if (string.IsNullOrWhiteSpace(driverDesc)) continue;

                object? qwMemorySize = subKey.GetValue("HardwareInformation.qwMemorySize");
                if (qwMemorySize is long lBytes && lBytes > 0)
                {
                    result[CleanWhitespace(driverDesc)] = Math.Round(lBytes / (1024.0 * 1024.0 * 1024.0), 1);
                }
                else if (qwMemorySize is byte[] bytes && bytes.Length >= 8)
                {
                    ulong uBytes = BitConverter.ToUInt64(bytes, 0);
                    if (uBytes > 0)
                        result[CleanWhitespace(driverDesc)] = Math.Round(uBytes / (1024.0 * 1024.0 * 1024.0), 1);
                }
            }
        }
        catch
        {
            // Ignore registry permission errors.
        }

        return result;
    }

    private static void PopulateRam(StaticHardwareInventory inv)
    {
        try
        {
            long totalBytes = 0;
            int stickCount = 0;
            int? speedMHz = null;
            string ramType = "Unknown";

            using (var searcher = new ManagementObjectSearcher(
                "SELECT Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType, MemoryType FROM Win32_PhysicalMemory"))
            {
                foreach (ManagementObject obj in searcher.Get())
                {
                    long capacity = SafeLong(obj["Capacity"]);
                    if (capacity <= 0) continue;

                    totalBytes += capacity;
                    stickCount++;

                    int configured = SafeInt(obj["ConfiguredClockSpeed"]);
                    int rawSpeed = SafeInt(obj["Speed"]);
                    int effective = configured > 0 ? configured : rawSpeed;
                    if (effective > 0 && (!speedMHz.HasValue || effective > speedMHz.Value))
                        speedMHz = effective;

                    int smbiosType = SafeInt(obj["SMBIOSMemoryType"]);
                    string decoded = DecodeMemoryType(smbiosType);
                    if (decoded == "Unknown")
                        decoded = DecodeLegacyMemoryType(SafeInt(obj["MemoryType"]));

                    if (decoded != "Unknown")
                        ramType = decoded;
                }
            }

            inv.RamTotalGb = Math.Round(totalBytes / (1024.0 * 1024.0 * 1024.0), 1);
            inv.RamStickCount = stickCount;
            inv.RamSpeedMHz = speedMHz;
            inv.RamType = ramType;

            using var arraySearcher = new ManagementObjectSearcher("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray");
            int totalSlots = 0;
            foreach (ManagementObject obj in arraySearcher.Get())
            {
                totalSlots += SafeInt(obj["MemoryDevices"]);
            }
            inv.RamTotalSlots = totalSlots;
        }
        catch
        {
            // Keep defaults.
        }
    }

    private static string DecodeMemoryType(int code) => code switch
    {
        20 => "DDR",
        21 => "DDR2",
        22 => "DDR2 FB-DIMM",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => "Unknown"
    };

    private static string DecodeLegacyMemoryType(int code) => code switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        _ => "Unknown"
    };

    private static void PopulateMotherboardAndBios(StaticHardwareInventory inv)
    {
        try
        {
            using var boardSearcher = new ManagementObjectSearcher(
                "SELECT Manufacturer, Product FROM Win32_BaseBoard");
            foreach (ManagementObject obj in boardSearcher.Get())
            {
                inv.MotherboardManufacturer = CleanWhitespace(SafeString(obj["Manufacturer"]));
                inv.MotherboardModel = CleanWhitespace(SafeString(obj["Product"]));
                break;
            }
        }
        catch
        {
            // Keep defaults.
        }

        try
        {
            using var biosSearcher = new ManagementObjectSearcher(
                "SELECT SMBIOSBIOSVersion, Version, ReleaseDate FROM Win32_BIOS");
            foreach (ManagementObject obj in biosSearcher.Get())
            {
                string smbios = SafeString(obj["SMBIOSBIOSVersion"]);
                string version = SafeString(obj["Version"]);
                string dateRaw = SafeString(obj["ReleaseDate"]);
                string biosDate = FormatWmiDate(dateRaw);

                string ver = !string.IsNullOrWhiteSpace(smbios) ? smbios : version;
                inv.BiosVersion = !string.IsNullOrWhiteSpace(biosDate)
                    ? $"{ver} ({biosDate})"
                    : (!string.IsNullOrWhiteSpace(ver) ? ver : "Unknown");
                break;
            }
        }
        catch
        {
            // Keep defaults.
        }
    }

    private static void PopulateStorage(StaticHardwareInventory inv)
    {
        // Try MSFT_PhysicalDisk first for richer BusType (NVMe/SATA/USB) and MediaType (SSD/HDD).
        var physicalMeta = new Dictionary<string, (string BusType, string MediaType)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var msftSearcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Storage",
                "SELECT FriendlyName, BusType, MediaType FROM MSFT_PhysicalDisk");
            foreach (ManagementObject obj in msftSearcher.Get())
            {
                string name = CleanWhitespace(SafeString(obj["FriendlyName"]));
                if (string.IsNullOrWhiteSpace(name)) continue;

                string bus = SafeInt(obj["BusType"]) switch
                {
                    3 => "SATA",
                    7 => "USB",
                    10 => "SAS",
                    11 => "SATA",
                    17 => "NVMe",
                    _ => string.Empty
                };

                string media = SafeInt(obj["MediaType"]) switch
                {
                    3 => "HDD",
                    4 => "SSD",
                    5 => "SCM",
                    _ => string.Empty
                };

                physicalMeta[name] = (bus, media);
            }
        }
        catch
        {
            // MSFT_PhysicalDisk may not be accessible on older/restricted systems.
        }

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Model, Size, InterfaceType FROM Win32_DiskDrive");
            foreach (ManagementObject obj in searcher.Get())
            {
                string model = CleanWhitespace(SafeString(obj["Model"]));
                if (string.IsNullOrWhiteSpace(model)) continue;

                long sizeBytes = SafeLong(obj["Size"]);
                double sizeGb = sizeBytes > 0 ? Math.Round(sizeBytes / (1000.0 * 1000.0 * 1000.0), 0) : 0;
                string iface = SafeString(obj["InterfaceType"]);
                string media = string.Empty;

                if (physicalMeta.TryGetValue(model, out var meta))
                {
                    if (!string.IsNullOrWhiteSpace(meta.BusType)) iface = meta.BusType;
                    media = meta.MediaType;
                }
                else
                {
                    if (model.Contains("NVMe", StringComparison.OrdinalIgnoreCase))
                        iface = "NVMe";
                    else if (iface.Equals("IDE", StringComparison.OrdinalIgnoreCase))
                        iface = "SATA";
                }

                inv.StorageDrives.Add(new StaticStorageInfo
                {
                    Model = model,
                    SizeGb = sizeGb,
                    Interface = string.IsNullOrWhiteSpace(iface) ? "Drive" : iface,
                    MediaType = media
                });
            }
        }
        catch
        {
            // Keep empty list.
        }
    }

    private static void PopulateNetwork(StaticHardwareInventory inv)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, NetConnectionID, NetConnectionStatus, PhysicalAdapter, AdapterType, Speed FROM Win32_NetworkAdapter WHERE PhysicalAdapter = True");
            foreach (ManagementObject obj in searcher.Get())
            {
                int status = SafeInt(obj["NetConnectionStatus"]);
                // 2 = Connected
                if (status != 2) continue;

                string name = CleanWhitespace(SafeString(obj["Name"]));
                string connId = CleanWhitespace(SafeString(obj["NetConnectionID"]));
                string adapterType = SafeString(obj["AdapterType"]);
                long speedBps = SafeLong(obj["Speed"]);

                string type = (connId.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase) ||
                               name.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase) ||
                               name.Contains("Wireless", StringComparison.OrdinalIgnoreCase) ||
                               name.Contains("802.11", StringComparison.OrdinalIgnoreCase))
                    ? "Wi-Fi"
                    : (!string.IsNullOrWhiteSpace(adapterType) ? "Ethernet" : "Network");

                string speedText = string.Empty;
                if (speedBps > 0 && speedBps < long.MaxValue)
                {
                    double mbps = speedBps / 1_000_000.0;
                    speedText = mbps >= 1000
                        ? $"{mbps / 1000.0:0.#} Gbps"
                        : $"{Math.Round(mbps):0} Mbps";
                }

                inv.NetworkAdapters.Add(new NetworkAdapterInfo
                {
                    Name = string.IsNullOrWhiteSpace(name) ? connId : name,
                    ConnectionType = type,
                    SpeedText = speedText
                });
            }
        }
        catch
        {
            // Keep empty list.
        }
    }

    private static void PopulateAudio(StaticHardwareInventory inv)
    {
        try
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Status FROM Win32_SoundDevice");
            foreach (ManagementObject obj in searcher.Get())
            {
                string status = SafeString(obj["Status"]);
                if (!string.IsNullOrWhiteSpace(status) && !status.Equals("OK", StringComparison.OrdinalIgnoreCase))
                    continue;

                string name = CleanWhitespace(SafeString(obj["Name"]));
                if (!string.IsNullOrWhiteSpace(name) && seen.Add(name))
                    inv.AudioDevices.Add(name);
            }
        }
        catch
        {
            // Keep empty list.
        }
    }

    private static void PopulateDisplays(StaticHardwareInventory inv)
    {
        var friendlyNames = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\WMI",
                "SELECT UserFriendlyName, Active FROM WmiMonitorID");
            foreach (ManagementObject obj in searcher.Get())
            {
                if (obj["UserFriendlyName"] is ushort[] chars)
                {
                    string name = DecodeUShortString(chars);
                    if (!string.IsNullOrWhiteSpace(name))
                        friendlyNames.Add(name);
                }
            }
        }
        catch
        {
            // WmiMonitorID is optional fallback.
        }

        try
        {
            var screens = System.Windows.Forms.Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                var screen = screens[i];
                string resolution = $"{screen.Bounds.Width}×{screen.Bounds.Height}";
                int? refreshHz = GetDisplayRefreshRate(screen.DeviceName);

                string name = i < friendlyNames.Count
                    ? friendlyNames[i]
                    : $"Display {i + 1}";

                inv.Displays.Add(new DisplayMonitorInfo
                {
                    Name = name,
                    Resolution = resolution,
                    RefreshRateHz = refreshHz,
                    IsPrimary = screen.Primary
                });
            }
        }
        catch
        {
            // Keep empty list.
        }
    }

    private static string DecodeUShortString(ushort[] values)
    {
        var sb = new StringBuilder();
        foreach (ushort v in values)
        {
            if (v == 0) break;
            sb.Append((char)v);
        }
        return CleanWhitespace(sb.ToString());
    }

    private static string FormatWmiDate(string wmiDate)
    {
        if (string.IsNullOrWhiteSpace(wmiDate) || wmiDate.Length < 8)
            return string.Empty;

        string y = wmiDate.Substring(0, 4);
        string m = wmiDate.Substring(4, 2);
        string d = wmiDate.Substring(6, 2);
        return $"{y}-{m}-{d}";
    }

    private static string ReadRegistryString(string subKeyPath, string valueName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(subKeyPath);
            return key?.GetValue(valueName)?.ToString()?.Trim() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string SafeString(object? value) => value?.ToString()?.Trim() ?? string.Empty;

    private static int SafeInt(object? value)
    {
        if (value == null) return 0;
        return int.TryParse(value.ToString(), out int parsed) ? parsed : 0;
    }

    private static long SafeLong(object? value)
    {
        if (value == null) return 0;
        return long.TryParse(value.ToString(), out long parsed) ? parsed : 0;
    }

    private static string CleanWhitespace(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        return string.Join(" ", input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

    private const int ENUM_CURRENT_SETTINGS = -1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct DEVMODE
    {
        private const int CCHDEVICENAME = 32;
        private const int CCHFORMNAME = 32;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCHDEVICENAME)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CCHFORMNAME)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    private static int? GetDisplayRefreshRate(string deviceName)
    {
        try
        {
            var mode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            if (EnumDisplaySettings(deviceName, ENUM_CURRENT_SETTINGS, ref mode) && mode.dmDisplayFrequency > 1)
                return mode.dmDisplayFrequency;
        }
        catch
        {
            // Ignore P/Invoke failure.
        }
        return null;
    }
}
