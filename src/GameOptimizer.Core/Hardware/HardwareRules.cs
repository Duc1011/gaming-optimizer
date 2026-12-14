using System.Text.RegularExpressions;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Hardware;

/// <summary>Pure, unit-testable classification rules used by the detector and by tweaks.</summary>
public static class HardwareRules
{
    // Dual-CCD 3D V-Cache parts (desktop + mobile HX3D) rely on AMD's driver + Balanced plan core
    // parking to steer games onto the V-Cache CCD; changing the plan or unparking cores hurts them.
    private static readonly Regex DualCcdX3D = new(@"\b(7900|7950|9900|9950)X3D|\b(7945|9955)HX3D", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex NvidiaHags = new(@"\bRTX\b|\bGTX\s?16\d{2}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NvidiaDlssFg = new(@"\bRTX\s*(4|5)\d{3}\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // AMD officially supports stable HAGS starting with RDNA 3 (RX 7000) and RX 9000; RX 5000/6000 excluded.
    private static readonly Regex AmdHags = new(@"\bRX\s?(7|9)\d{3}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex IntelDiscreteArc = new(@"Arc(\(TM\))?\s*[AB]\d{3}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AmdDiscrete = new(@"\bRX\b|\bPro W|\bVega (56|64)\b|Radeon VII", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex IntelCoreISeries = new(@"\bi[3579][-\s](\d{3,5})\w*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex IntelModernNonI = new(@"\bCore(?:\(TM\))?\s+(?:Ultra|[357])\b|\bN\d{3}\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex IntelModernXeon = new(@"\bXeon\b.*?\b(?:W\d-(?:24|25|34|35)\d{2}|(?:84|85|64|65|54|55|44|45)\d{2})\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AmdRyzenModel = new(@"\bRyzen\b.*?\b(\d{4})([A-Za-z]*)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AmdLegacyOther = new(@"\b(?:FX-|Athlon\b|A(?:4|6|8|10|12)-|Threadripper\s+[123]\d{3})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly int[] LaptopChassis = { 8, 9, 10, 11, 12, 14, 18, 21, 30, 31, 32 };
    private static readonly int[] DesktopChassis = { 3, 4, 5, 6, 7, 13, 15, 16, 24, 35, 36 };

    private static readonly string[] VirtualAdapterHints =
    {
        "virtual", "hyper-v", "vmware", "virtualbox", "vpn", "tap-", "wireguard", "loopback", "tunnel", "zerotier", "tailscale",
    };

    private static readonly string[] IgnoredGpuHints =
    {
        "basic display", "basic render", "remote display", "virtual", "parsec", "idd", "meta virtual",
    };

    public static bool IsX3D(string cpuName) => cpuName.Contains("X3D", StringComparison.OrdinalIgnoreCase);

    public static bool IsDualCcdX3D(string cpuName) => DualCcdX3D.IsMatch(cpuName);

    /// <summary>
    /// True ONLY for older architectures where software Spectre/Meltdown mitigations carry measurable gaming overhead:
    /// Intel Core &lt;= 11th Gen (and legacy pre-12th Pentium/Celeron/Xeon) and AMD Zen 1 / Zen+ / Zen 2
    /// (Ryzen 1000–3000, Ryzen 4000 mobile, and Zen 2 Lucienne 5300U/5500U/5700U).
    /// Returns false for modern CPUs (Intel 12th–15th Gen / Core Ultra, AMD Zen 3/3+/4/5 including Ryzen 6800H / 5600X / 7000–9000).
    /// </summary>
    public static bool IsLegacyMitigationCpu(CpuInfo cpu)
    {
        if (cpu.IsHybrid || cpu.IsX3D || string.IsNullOrWhiteSpace(cpu.Name))
        {
            return false;
        }

        var name = cpu.Name;
        if (cpu.Vendor == CpuVendor.Intel)
        {
            if (IntelModernNonI.IsMatch(name))
            {
                return false;
            }

            var coreMatch = IntelCoreISeries.Match(name);
            if (coreMatch.Success && int.TryParse(coreMatch.Groups[1].Value, out var model))
            {
                return model < 12000;
            }

            if (name.Contains("Xeon", StringComparison.OrdinalIgnoreCase))
            {
                return !IntelModernXeon.IsMatch(name);
            }

            return name.Contains("Core(TM)2", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Core 2", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Pentium", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Celeron", StringComparison.OrdinalIgnoreCase);
        }

        if (cpu.Vendor == CpuVendor.Amd)
        {
            if (name.Contains("Ryzen AI", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var ryzenMatch = AmdRyzenModel.Match(name);
            if (ryzenMatch.Success && int.TryParse(ryzenMatch.Groups[1].Value, out var model))
            {
                if (model is >= 1000 and < 5000)
                {
                    return true;
                }

                // Zen 2 Lucienne mobile SKUs inside the 5000 series; all other 5000+ (5600X, 5800H, 6800H, 7000–9000) are Zen 3+.
                var suffix = ryzenMatch.Groups[2].Value;
                return (model is 5300 or 5500 or 5700) && suffix.Equals("U", StringComparison.OrdinalIgnoreCase);
            }

            return AmdLegacyOther.IsMatch(name);
        }

        return false;
    }

    public static CpuVendor CpuVendorFrom(string vendorIdentifier, string name)
    {
        var s = vendorIdentifier + " " + name;
        if (s.Contains("Intel", StringComparison.OrdinalIgnoreCase))
        {
            return CpuVendor.Intel;
        }

        if (s.Contains("AMD", StringComparison.OrdinalIgnoreCase))
        {
            return CpuVendor.Amd;
        }

        return string.IsNullOrWhiteSpace(s) ? CpuVendor.Unknown : CpuVendor.Other;
    }

    public static GpuVendor GpuVendorFrom(string pnpDeviceId, string name)
    {
        var id = pnpDeviceId.ToUpperInvariant();
        if (id.Contains("VEN_10DE") || name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
        {
            return GpuVendor.Nvidia;
        }

        if (id.Contains("VEN_1002") || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) || name.StartsWith("AMD", StringComparison.OrdinalIgnoreCase))
        {
            return GpuVendor.Amd;
        }

        if (id.Contains("VEN_8086") || name.Contains("Intel", StringComparison.OrdinalIgnoreCase))
        {
            return GpuVendor.Intel;
        }

        return GpuVendor.Other;
    }

    public static bool IsIntegratedGpu(GpuVendor vendor, string name) => vendor switch
    {
        // Discrete Arc cards are "Arc A770 / B580"; Core Ultra iGPUs are just "Arc(TM) Graphics".
        GpuVendor.Intel => !IntelDiscreteArc.IsMatch(name),
        GpuVendor.Amd => !AmdDiscrete.IsMatch(name),
        _ => false,
    };

    public static bool ShouldIgnoreGpu(string name) =>
        IgnoredGpuHints.Any(h => name.Contains(h, StringComparison.OrdinalIgnoreCase));

    public static bool SupportsHags(GpuInfo gpu) => gpu.Vendor switch
    {
        GpuVendor.Nvidia => NvidiaHags.IsMatch(gpu.Name),
        GpuVendor.Amd => AmdHags.IsMatch(gpu.Name),
        GpuVendor.Intel => IntelDiscreteArc.IsMatch(gpu.Name),
        _ => false,
    };

    /// <summary>NVIDIA RTX 40 / 50 series GPUs supporting DLSS 3/4 Frame Generation (which requires HAGS).</summary>
    public static bool SupportsDlssFrameGen(GpuInfo gpu) =>
        gpu.Vendor == GpuVendor.Nvidia && NvidiaDlssFg.IsMatch(gpu.Name);

    /// <summary>True when primary GPU VRAM is known and ≤ 8 GB — HAGS overhead can hurt 1% lows on these cards.</summary>
    public static bool HagsRiskLowVram(HardwareProfile profile) =>
        profile.PrimaryGpu is { } gpu && HagsRiskLowVram(gpu);

    public static bool HagsRiskLowVram(GpuInfo gpu) => gpu.VramMb is > 0 and <= 8192;

    /// <summary>True when both an iGPU and a discrete GPU are present (Optimus laptop or dual-GPU desktop).</summary>
    public static bool IsDualGpu(HardwareProfile profile) => profile.IsDualGpu;

    public static bool IsLaptopChassis(IEnumerable<int> chassisTypes) => chassisTypes.Any(t => LaptopChassis.Contains(t));

    public static bool IsDesktopChassis(IEnumerable<int> chassisTypes) => chassisTypes.Any(t => DesktopChassis.Contains(t));

    public static bool LooksVirtualAdapter(string description) =>
        VirtualAdapterHints.Any(h => description.Contains(h, StringComparison.OrdinalIgnoreCase));

    /// <summary>MSFT_PhysicalDisk MediaType (3 HDD, 4 SSD, 5 SCM) + BusType (17 NVMe).</summary>
    public static DiskMediaType DiskTypeFrom(int mediaType, int busType) => (mediaType, busType) switch
    {
        (_, 17) => DiskMediaType.Nvme,
        (4, _) or (5, _) => DiskMediaType.Ssd,
        (3, _) => DiskMediaType.Hdd,
        _ => DiskMediaType.Unknown,
    };
}
