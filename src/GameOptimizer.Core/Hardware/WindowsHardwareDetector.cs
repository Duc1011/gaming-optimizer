using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.Hardware;

/// <summary>Builds the <see cref="HardwareProfile"/> from registry, native APIs and CIM. Every probe is isolated.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsHardwareDetector : IHardwareDetector
{
    private const string StorageNamespace = @"root\Microsoft\Windows\Storage";
    private const string DeviceGuardNamespace = @"root\Microsoft\Windows\DeviceGuard";
    private const string CimV2 = @"root\cimv2";

    private readonly IRegistryAccess _registry;
    private readonly INativeSystem _native;
    private readonly ILogSink _log;

    public WindowsHardwareDetector(IRegistryAccess registry, INativeSystem native, ILogSink log)
    {
        _registry = registry;
        _native = native;
        _log = log;
    }

    public Task<HardwareProfile> DetectAsync(CancellationToken cancellationToken = default) =>
        Task.Run(Detect, cancellationToken);

    public Task<HardwareProfile> RefreshRuntimeAsync(HardwareProfile profile, CancellationToken cancellationToken = default) =>
        Task.Run(() => profile with
        {
            PowerSource = profile.IsLaptop ? Safe(DetectLaptopPowerSource, PowerSource.Unknown, "nguồn điện") : PowerSource.Ac,
            ActiveNetwork = Safe(DetectNetwork, null, "card mạng"),
        }, cancellationToken);

    private HardwareProfile Detect()
    {
        var cpu = Safe(DetectCpu, new CpuInfo("Không xác định", CpuVendor.Unknown, 0, Environment.ProcessorCount, false, false, false), "CPU");
        var gpus = Safe(DetectGpus, Array.Empty<GpuInfo>(), "GPU");
        var ram = Safe(() => _native.GetMemoryStatus().TotalMb, 0L, "RAM");
        var (ramDimms, ramConfiguredMhz, ramMaxMhz, ramFormFactor, isSolderedLpddr) = Safe(DetectRamInfo, (0, 0, 0, 0, false), "RAM XMP/Channel");
        var (currentHz, maxHz) = Safe(DetectDisplayRefreshRate, (0, 0), "tần số quét màn hình");
        var disks = Safe(DetectDisks, Array.Empty<DiskInfo>(), "ổ đĩa");
        var (form, power) = Safe(DetectPower, (FormFactor.Desktop, PowerSource.Ac), "nguồn điện");
        var os = Safe(DetectOs, new OsInfo("Windows", string.Empty, Environment.OSVersion.Version.Build), "Windows");
        var nic = Safe(DetectNetwork, null, "card mạng");
        var hags = Safe(DetectCurrentHags, (bool?)null, "HAGS");
        var (vbsRunning, hvciRunning) = Safe(DetectDeviceGuard, (false, false), "Device Guard / VBS");
        var globalTimer = Safe(DetectGlobalTimerResolution, false, "GlobalTimerResolutionRequests");

        return new HardwareProfile
        {
            Cpu = cpu,
            Gpus = gpus,
            RamTotalMb = ram,
            RamDimmCount = ramDimms,
            RamConfiguredMhz = ramConfiguredMhz,
            RamMaxSpeedMhz = ramMaxMhz,
            RamFormFactor = ramFormFactor,
            IsRamSolderedLpddr = isSolderedLpddr,
            CurrentRefreshHz = currentHz,
            MaxSupportedRefreshHz = maxHz,
            Disks = disks,
            FormFactor = form,
            PowerSource = power,
            Os = os,
            ActiveNetwork = nic,
            CurrentHagsEnabled = hags,
            VbsRunning = vbsRunning,
            HvciRunning = hvciRunning,
            GlobalTimerResolutionEnabled = globalTimer,
        };
    }

    private T Safe<T>(Func<T> probe, T fallback, string what)
    {
        try
        {
            return probe();
        }
        catch (Exception ex)
        {
            _log.Warn($"Không nhận diện được {what}: {ex.Message}");
            return fallback;
        }
    }

    private CpuInfo DetectCpu()
    {
        var name = _registry.GetValue(RegHive.LocalMachine, RegistryPaths.CentralProcessor0, "ProcessorNameString")?.AsText?.Trim() ?? "CPU";
        var vendorId = _registry.GetValue(RegHive.LocalMachine, RegistryPaths.CentralProcessor0, "VendorIdentifier")?.AsText ?? string.Empty;
        var (cores, efficiencyClasses) = QueryCoreTopology();
        return new CpuInfo(
            name,
            HardwareRules.CpuVendorFrom(vendorId, name),
            cores,
            Environment.ProcessorCount,
            IsHybrid: efficiencyClasses > 1,
            IsX3D: HardwareRules.IsX3D(name),
            IsDualCcdX3D: HardwareRules.IsDualCcdX3D(name));
    }

    /// <summary>Physical cores and distinct EfficiencyClass values (P/E cores) via GetLogicalProcessorInformationEx.</summary>
    private static (int Cores, int EfficiencyClasses) QueryCoreTopology()
    {
        const int relationProcessorCore = 0;
        uint length = 0;
        GetLogicalProcessorInformationEx(relationProcessorCore, IntPtr.Zero, ref length);
        if (length == 0)
        {
            return (0, 1);
        }

        var buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetLogicalProcessorInformationEx(relationProcessorCore, buffer, ref length))
            {
                return (0, 1);
            }

            var cores = 0;
            var classes = new HashSet<byte>();
            var offset = 0;
            while (offset < length)
            {
                var relationship = Marshal.ReadInt32(buffer, offset);
                var size = Marshal.ReadInt32(buffer, offset + 4);
                if (relationship == relationProcessorCore)
                {
                    cores++;
                    classes.Add(Marshal.ReadByte(buffer, offset + 9)); // PROCESSOR_RELATIONSHIP.EfficiencyClass
                }

                if (size <= 0)
                {
                    break;
                }

                offset += size;
            }

            return (cores, Math.Max(1, classes.Count));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private IReadOnlyList<GpuInfo> DetectGpus()
    {
        var vramByAdapter = ReadRegistryDisplayVram();
        var list = new List<GpuInfo>();
        foreach (var row in Cim.Query(CimV2, "Win32_VideoController", null, "Name", "PNPDeviceID", "DriverVersion", "AdapterRAM"))
        {
            var name = row.Str("Name");
            var pnp = row.Str("PNPDeviceID");
            if (string.IsNullOrEmpty(name) || HardwareRules.ShouldIgnoreGpu(name))
            {
                continue;
            }

            var vendor = HardwareRules.GpuVendorFrom(pnp, name);
            var wmiRamMb = (long)(row.Ulong("AdapterRAM") / (1024UL * 1024UL));
            var vramMb = MatchVramMb(vramByAdapter, pnp, name, wmiRamMb);
            list.Add(new GpuInfo(name, vendor, pnp, row.Str("DriverVersion"), HardwareRules.IsIntegratedGpu(vendor, name), vramMb));
        }

        return list;
    }

    /// <summary>
    /// Reads 64-bit VRAM sizes from Display Adapter Class subkeys (0000, 0001...) because WMI
    /// Win32_VideoController.AdapterRAM is 32-bit and truncates GPUs with > 4 GB VRAM.
    /// </summary>
    private List<(string MatchingId, string DriverDesc, long VramMb)> ReadRegistryDisplayVram()
    {
        var results = new List<(string, string, long)>();
        foreach (var sub in _registry.GetSubKeyNames(RegHive.LocalMachine, RegistryPaths.DisplayAdapterClass))
        {
            if (sub.Length != 4 || !sub.All(char.IsDigit))
            {
                continue;
            }

            var path = $@"{RegistryPaths.DisplayAdapterClass}\{sub}";
            var qw = _registry.GetValue(RegHive.LocalMachine, path, RegistryPaths.HardwareInfoQwMemorySize);
            var bytes = ParseMemoryBytes(qw);
            if (bytes <= 0)
            {
                var dw = _registry.GetValue(RegHive.LocalMachine, path, RegistryPaths.HardwareInfoMemorySize);
                bytes = ParseMemoryBytes(dw);
            }

            if (bytes <= 0)
            {
                continue;
            }

            var matchId = _registry.GetValue(RegHive.LocalMachine, path, RegistryPaths.MatchingDeviceId)?.AsText ?? string.Empty;
            var desc = _registry.GetValue(RegHive.LocalMachine, path, RegistryPaths.DriverDesc)?.AsText ?? string.Empty;
            results.Add((matchId, desc, (long)(bytes / (1024UL * 1024UL))));
        }

        return results;
    }

    internal static ulong ParseMemoryBytes(RegValue? value)
    {
        if (value is null)
        {
            return 0;
        }

        if (value.Kind is RegKind.QWord or RegKind.DWord)
        {
            var n = Convert.ToInt64(value.Data);
            return n > 0 ? (ulong)n : 0;
        }

        if (value.Kind == RegKind.Binary && value.Data is byte[] bytes)
        {
            if (bytes.Length >= 8)
            {
                return BitConverter.ToUInt64(bytes, 0);
            }

            if (bytes.Length >= 4)
            {
                return BitConverter.ToUInt32(bytes, 0);
            }
        }

        return 0;
    }

    private static long MatchVramMb(
        List<(string MatchingId, string DriverDesc, long VramMb)> entries,
        string pnpDeviceId,
        string gpuName,
        long wmiFallbackMb)
    {
        if (entries.Count > 0)
        {
            // Match by PCI VEN_xxxx&DEV_yyyy token first (most accurate for multi-GPU rigs).
            var pciPrefix = ExtractVenDev(pnpDeviceId);
            if (!string.IsNullOrEmpty(pciPrefix))
            {
                var byPci = entries.FirstOrDefault(e => e.MatchingId.Contains(pciPrefix, StringComparison.OrdinalIgnoreCase));
                if (byPci.VramMb > 0)
                {
                    return byPci.VramMb;
                }
            }

            // Fallback: match by DriverDesc == WMI Name.
            var byName = entries.FirstOrDefault(e => string.Equals(e.DriverDesc, gpuName, StringComparison.OrdinalIgnoreCase));
            if (byName.VramMb > 0)
            {
                return byName.VramMb;
            }
        }

        return wmiFallbackMb;
    }

    private static string ExtractVenDev(string pnpDeviceId)
    {
        var ven = pnpDeviceId.IndexOf("VEN_", StringComparison.OrdinalIgnoreCase);
        if (ven < 0)
        {
            return string.Empty;
        }

        var dev = pnpDeviceId.IndexOf("DEV_", ven, StringComparison.OrdinalIgnoreCase);
        if (dev < 0 || dev + 8 > pnpDeviceId.Length)
        {
            return string.Empty;
        }

        return pnpDeviceId.Substring(ven, (dev + 8) - ven);
    }

    private bool? DetectCurrentHags()
    {
        var raw = _registry.GetValue(RegHive.LocalMachine, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode)?.AsNumber;
        return raw switch
        {
            2 => true,
            1 => false,
            _ => null,
        };
    }

    private (bool VbsRunning, bool HvciRunning) DetectDeviceGuard()
    {
        var rows = Cim.Query(
            DeviceGuardNamespace,
            "Win32_DeviceGuard",
            null,
            "VirtualizationBasedSecurityStatus",
            "SecurityServicesRunning");
        if (rows.Count == 0)
        {
            return (false, false);
        }

        var row = rows[0];
        var vbs = row.Int("VirtualizationBasedSecurityStatus") == 2;
        var hvci = row.Ints("SecurityServicesRunning").Contains(2);
        return (vbs, hvci);
    }

    private (int Dimms, int ConfiguredMhz, int MaxSpeedMhz, int FormFactor, bool IsSolderedLpddr) DetectRamInfo()
    {
        var rows = Cim.Query(
            CimV2,
            "Win32_PhysicalMemory",
            null,
            "ConfiguredClockSpeed",
            "Speed",
            "DeviceLocator",
            "BankLabel",
            "FormFactor",
            "SMBIOSMemoryType");
        if (rows.Count == 0)
        {
            return (0, 0, 0, 0, false);
        }

        var configured = new List<int>();
        var rated = new List<int>();
        var formFactor = 0;
        var isSolderedLpddr = false;
        foreach (var row in rows)
        {
            var cfg = row.Int("ConfiguredClockSpeed");
            var spd = row.Int("Speed");
            if (cfg > 0)
            {
                configured.Add(cfg);
            }

            if (spd > 0)
            {
                rated.Add(spd);
            }

            var ff = row.Int("FormFactor");
            if (formFactor == 0 && ff > 0)
            {
                formFactor = ff;
            }

            // SMBIOS Memory Type: 27=LPDDR, 28=LPDDR2, 29=LPDDR3, 30=LPDDR4, 35=LPDDR5 (multi-channel soldered packages).
            var memType = row.Int("SMBIOSMemoryType");
            if (memType is 27 or 28 or 29 or 30 or 35)
            {
                isSolderedLpddr = true;
            }
        }

        var configuredMhz = configured.Count > 0 ? configured.Min() : (rated.Count > 0 ? rated.Min() : 0);
        var maxMhz = rated.Count > 0 ? rated.Max() : configuredMhz;
        return (rows.Count, configuredMhz, maxMhz, formFactor, isSolderedLpddr);
    }

    private static (int CurrentHz, int MaxSupportedHz) DetectDisplayRefreshRate()
    {
        const int enumCurrentSettings = -1;
        var current = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
        if (!EnumDisplaySettingsW(null, enumCurrentSettings, ref current) || current.dmDisplayFrequency == 0)
        {
            return (0, 0);
        }

        var currentHz = (int)current.dmDisplayFrequency;
        var maxHz = currentHz;
        var mode = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
        for (var i = 0; EnumDisplaySettingsW(null, i, ref mode); i++)
        {
            if (mode.dmPelsWidth == current.dmPelsWidth
                && mode.dmPelsHeight == current.dmPelsHeight
                && mode.dmBitsPerPel == current.dmBitsPerPel
                && (int)mode.dmDisplayFrequency > maxHz)
            {
                maxHz = (int)mode.dmDisplayFrequency;
            }
        }

        return (currentHz, maxHz);
    }

    private bool DetectGlobalTimerResolution() =>
        _registry.GetValue(RegHive.LocalMachine, RegistryPaths.SessionManagerKernel, RegistryPaths.GlobalTimerResolutionRequests)?.AsNumber == 1;

    private IReadOnlyList<DiskInfo> DetectDisks()
    {
        var systemLetter = char.ToUpperInvariant(Path.GetPathRoot(Environment.SystemDirectory)?[0] ?? 'C');
        var systemDisk = -1;
        foreach (var p in Cim.Query(StorageNamespace, "MSFT_Partition", null, "DiskNumber", "DriveLetter"))
        {
            var letter = p.Int("DriveLetter");
            if (letter != 0 && char.ToUpperInvariant((char)letter) == systemLetter)
            {
                systemDisk = p.Int("DiskNumber");
                break;
            }
        }

        var disks = new List<DiskInfo>();
        foreach (var d in Cim.Query(StorageNamespace, "MSFT_PhysicalDisk", null, "DeviceId", "FriendlyName", "MediaType", "BusType"))
        {
            var type = HardwareRules.DiskTypeFrom(d.Int("MediaType"), d.Int("BusType"));
            var isSystem = int.TryParse(d.Str("DeviceId"), out var number) && number == systemDisk;
            disks.Add(new DiskInfo(d.Str("FriendlyName"), type, isSystem));
        }

        return disks;
    }

    private (FormFactor, PowerSource) DetectPower()
    {
        var status = new SYSTEM_POWER_STATUS();
        var hasStatus = GetSystemPowerStatus(ref status);
        var hasBattery = hasStatus && status.BatteryFlag != 255 && (status.BatteryFlag & 128) == 0;

        int[] chassis;
        try
        {
            chassis = Cim.Query(CimV2, "Win32_SystemEnclosure", null, "ChassisTypes").SelectMany(r => r.Ints("ChassisTypes")).ToArray();
        }
        catch
        {
            chassis = Array.Empty<int>();
        }

        // Desktop chassis wins over a battery report (USB UPS units can show up as a battery).
        var laptop = !HardwareRules.IsDesktopChassis(chassis) && (hasBattery || HardwareRules.IsLaptopChassis(chassis));
        if (!laptop)
        {
            return (FormFactor.Desktop, PowerSource.Ac);
        }

        return (FormFactor.Laptop, hasStatus ? DecodePowerSource(status.ACLineStatus) : PowerSource.Unknown);
    }

    private static PowerSource DetectLaptopPowerSource()
    {
        var status = new SYSTEM_POWER_STATUS();
        return GetSystemPowerStatus(ref status) ? DecodePowerSource(status.ACLineStatus) : PowerSource.Unknown;
    }

    private static PowerSource DecodePowerSource(byte acLineStatus) =>
        acLineStatus switch
        {
            1 => PowerSource.Ac,
            0 => PowerSource.Battery,
            _ => PowerSource.Unknown,
        };

    private OsInfo DetectOs()
    {
        var build = Environment.OSVersion.Version.Build;
        var product = _registry.GetValue(RegHive.LocalMachine, RegistryPaths.WindowsCurrentVersion, "ProductName")?.AsText ?? "Windows";
        var display = _registry.GetValue(RegHive.LocalMachine, RegistryPaths.WindowsCurrentVersion, "DisplayVersion")?.AsText ?? string.Empty;
        if (build >= 22000)
        {
            product = product.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
        }

        return new OsInfo(product, display, build);
    }

    private NetworkAdapterInfo? DetectNetwork()
    {
        int? bestIndex = null;
        var dest = BitConverter.ToUInt32(IPAddress.Parse("1.1.1.1").GetAddressBytes(), 0);
        if (GetBestInterface(dest, out var idx) == 0)
        {
            bestIndex = (int)idx;
        }

        var candidates = new List<(NetworkInterface Nic, int Index, string? Gateway)>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up
                || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            try
            {
                var props = nic.GetIPProperties();
                var v4 = props.GetIPv4Properties();
                if (v4 is null)
                {
                    continue;
                }

                var gateway = props.GatewayAddresses
                    .Select(g => g.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any))
                    ?.ToString();
                candidates.Add((nic, v4.Index, gateway));
            }
            catch (NetworkInformationException)
            {
                // No IPv4 on this adapter.
            }
        }

        var chosen = candidates.FirstOrDefault(c => c.Index == bestIndex);
        if (chosen.Nic is null)
        {
            chosen = candidates
                .Where(c => c.Gateway is not null && !HardwareRules.LooksVirtualAdapter(c.Nic.Description))
                .OrderBy(c => c.Nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 1 : 0)
                .FirstOrDefault();
        }

        if (chosen.Nic is null)
        {
            return null;
        }

        var type = chosen.Nic.NetworkInterfaceType switch
        {
            NetworkInterfaceType.Wireless80211 => NicType.Wifi,
            NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT
                or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Ethernet3Megabit => NicType.Ethernet,
            _ => NicType.Other,
        };

        var pnp = _registry.GetValue(RegHive.LocalMachine, $@"{RegistryPaths.NetworkConnections}\{chosen.Nic.Id}\Connection", RegistryPaths.PnPInstanceId)?.AsText;

        return new NetworkAdapterInfo(
            chosen.Nic.Id,
            chosen.Nic.Name,
            chosen.Nic.Description,
            type,
            chosen.Index,
            chosen.Nic.Speed > 0 ? chosen.Nic.Speed / 1_000_000 : 0,
            chosen.Gateway,
            pnp);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string? deviceName, int modeNum, ref DEVMODE devMode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(ref SYSTEM_POWER_STATUS status);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformationEx(int relationshipType, IntPtr buffer, ref uint returnedLength);

    [DllImport("iphlpapi.dll")]
    private static extern int GetBestInterface(uint dwDestAddr, out uint pdwBestIfIndex);
}
