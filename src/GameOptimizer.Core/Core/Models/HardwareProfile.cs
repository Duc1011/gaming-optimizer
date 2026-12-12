namespace GameOptimizer.Core.Models;

public enum CpuVendor { Unknown, Intel, Amd, Other }

public enum GpuVendor { Unknown, Nvidia, Amd, Intel, Other }

public enum DiskMediaType { Unknown, Hdd, Ssd, Nvme }

public enum FormFactor { Desktop, Laptop }

public enum PowerSource { Unknown, Ac, Battery }

public enum NicType { Unknown, Ethernet, Wifi, Other }

public sealed record CpuInfo(
    string Name,
    CpuVendor Vendor,
    int Cores,
    int Threads,
    bool IsHybrid,
    bool IsX3D,
    bool IsDualCcdX3D);

public sealed record GpuInfo(
    string Name,
    GpuVendor Vendor,
    string PnpDeviceId,
    string DriverVersion,
    bool IsIntegrated,
    long VramMb = 0);

public sealed record DiskInfo(string Name, DiskMediaType MediaType, bool IsSystemDisk);

public sealed record OsInfo(string ProductName, string DisplayVersion, int Build)
{
    public bool IsWindows11 => Build >= 22000;
}

/// <param name="Id">Adapter GUID including braces, e.g. "{1234...}". Matches Tcpip\Parameters\Interfaces subkeys.</param>
/// <param name="IfIndex">IPv4 interface index (used by netsh / iphlpapi).</param>
/// <param name="PnpDeviceId">PnP instance path (PCI\VEN_...) when known.</param>
public sealed record NetworkAdapterInfo(
    string Id,
    string Name,
    string Description,
    NicType Type,
    int IfIndex,
    long SpeedMbps,
    string? Gateway,
    string? PnpDeviceId);

/// <summary>
/// Snapshot of the machine that every tweak consults before doing anything (AI.md §2.3 Hardware-Aware).
/// </summary>
public sealed record HardwareProfile
{
    public CpuInfo Cpu { get; init; } = new("Không xác định", CpuVendor.Unknown, 0, 0, false, false, false);

    public IReadOnlyList<GpuInfo> Gpus { get; init; } = Array.Empty<GpuInfo>();

    public long RamTotalMb { get; init; }

    public IReadOnlyList<DiskInfo> Disks { get; init; } = Array.Empty<DiskInfo>();

    public FormFactor FormFactor { get; init; } = FormFactor.Desktop;

    public PowerSource PowerSource { get; init; } = PowerSource.Ac;

    public OsInfo Os { get; init; } = new("Windows", "", 0);

    public NetworkAdapterInfo? ActiveNetwork { get; init; }

    /// <summary>Read-only HwSchMode state: true = enabled (2), false = disabled (1), null = OS default/unknown.</summary>
    public bool? CurrentHagsEnabled { get; init; }

    /// <summary>Read-only Virtualization-Based Security status from Win32_DeviceGuard (status == 2).</summary>
    public bool VbsRunning { get; init; }

    /// <summary>Read-only Memory Integrity (HVCI) status from Win32_DeviceGuard (SecurityServicesRunning contains 2).</summary>
    public bool HvciRunning { get; init; }

    /// <summary>Read-only check whether Win11 GlobalTimerResolutionRequests == 1.</summary>
    public bool GlobalTimerResolutionEnabled { get; init; }

    /// <summary>Discrete GPU when present, otherwise the first adapter.</summary>
    public GpuInfo? PrimaryGpu => Gpus.FirstOrDefault(g => !g.IsIntegrated) ?? Gpus.FirstOrDefault();

    /// <summary>Dedicated VRAM of the primary GPU in MB (0 when unknown).</summary>
    public long PrimaryGpuVramMb => PrimaryGpu?.VramMb ?? 0;

    /// <summary>True when both an integrated GPU and a discrete GPU are present (Optimus / dual-GPU).</summary>
    public bool IsDualGpu => Gpus.Any(g => g.IsIntegrated) && Gpus.Any(g => !g.IsIntegrated);

    public bool IsLaptop => FormFactor == FormFactor.Laptop;

    public bool OnBattery => PowerSource == PowerSource.Battery;

    public bool HasSsd => Disks.Any(d => d.MediaType is DiskMediaType.Ssd or DiskMediaType.Nvme);

    public DiskMediaType SystemDiskType =>
        Disks.FirstOrDefault(d => d.IsSystemDisk)?.MediaType ?? DiskMediaType.Unknown;
}
