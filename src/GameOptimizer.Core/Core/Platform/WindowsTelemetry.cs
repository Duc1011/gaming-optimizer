using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameOptimizer.Core.Models;
using Microsoft.Win32;

namespace GameOptimizer.Core.Platform;

/// <summary>
/// Read-only telemetry used by diagnostics:
/// <list type="bullet">
/// <item>CPU: PDH counter <c>\Processor Information(_Total)\% Processor Performance</c> (what Task Manager's "Speed"
/// uses) × the base clock from <c>HARDWARE\DESCRIPTION\System\CentralProcessor\0\~MHz</c>.</item>
/// <item>NVIDIA GPU: <c>nvidia-smi --query-gpu=temperature.gpu,clocks.gr,power.draw</c> (driver-supplied tool).</item>
/// </list>
/// Nothing here writes to the system.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsTelemetry
{
    private const string PerformanceCounterPath = @"\Processor Information(_Total)\% Processor Performance";
    private const string ProcessorTimeCounterPath = @"\Processor Information(_Total)\% Processor Time";
    private const string PerformanceLimitCounterPath = @"\Processor Information(_Total)\% Performance Limit";
    private const string GpuDedicatedMemoryCounterPath = @"\GPU Process Memory(*)\Dedicated Usage";
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhFmtLarge = 0x00000400;
    private const uint PdhMoreData = 0x800007D2;
    private static readonly TimeSpan SampleGap = TimeSpan.FromMilliseconds(250);
    private static volatile bool _acpiThermalUnsupported;

    /// <summary>
    /// Reads dedicated GPU VRAM bytes per process from PDH (<c>\GPU Process Memory(*)\Dedicated Usage</c>).
    /// Instantaneous single-sample counter (no Sleep); returns an empty map when unavailable.
    /// </summary>
    public static Dictionary<int, long> QueryProcessDedicatedVramBytes()
    {
        var byPid = new Dictionary<int, long>();
        if (!OperatingSystem.IsWindows())
        {
            return byPid;
        }

        var query = IntPtr.Zero;
        var buffer = IntPtr.Zero;
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0
                || PdhAddEnglishCounter(query, GpuDedicatedMemoryCounterPath, IntPtr.Zero, out var counter) != 0
                || PdhCollectQueryData(query) != 0)
            {
                return byPid;
            }

            uint bufferSize = 0;
            var status = PdhGetFormattedCounterArray(counter, PdhFmtLarge, ref bufferSize, out var itemCount, IntPtr.Zero);
            if (status != PdhMoreData || bufferSize == 0)
            {
                return byPid;
            }

            buffer = Marshal.AllocHGlobal(checked((int)bufferSize));
            if (PdhGetFormattedCounterArray(counter, PdhFmtLarge, ref bufferSize, out itemCount, buffer) != 0 || itemCount == 0)
            {
                return byPid;
            }

            var stride = Marshal.SizeOf<PdhFmtCounterValueItemLarge>();
            for (var i = 0; i < itemCount; i++)
            {
                var item = Marshal.PtrToStructure<PdhFmtCounterValueItemLarge>(IntPtr.Add(buffer, i * stride));
                if (item.CStatus != 0 || item.LongValue <= 0 || item.SzName == IntPtr.Zero)
                {
                    continue;
                }

                var name = Marshal.PtrToStringUni(item.SzName);
                if (GameOptimizer.Diagnostics.TelemetryFormat.TryParsePidFromGpuInstance(name, out var pid))
                {
                    byPid[pid] = byPid.GetValueOrDefault(pid) + item.LongValue;
                }
            }
        }
        catch
        {
            // PDH GPU counter unavailable on older drivers/VMs: degrade cleanly.
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }

            if (query != IntPtr.Zero)
            {
                PdhCloseQuery(query);
            }
        }

        return byPid;
    }

    public static CpuClockReading? SampleCpuClock()
    {
        var baseMhz = ReadBaseMhz();
        if (baseMhz is null or <= 0)
        {
            return null;
        }

        IntPtr query = IntPtr.Zero;
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0
                || PdhAddEnglishCounter(query, PerformanceCounterPath, IntPtr.Zero, out var counter) != 0
                || PdhCollectQueryData(query) != 0)
            {
                return null;
            }

            Thread.Sleep(SampleGap); // rate counters need two samples
            if (PdhCollectQueryData(query) != 0
                || PdhGetFormattedCounterValue(counter, PdhFmtDouble, out _, out var value) != 0
                || value.CStatus != 0)
            {
                return null;
            }

            var percent = value.DoubleValue;
            return percent <= 0 ? null : new CpuClockReading(baseMhz.Value * percent / 100.0, baseMhz.Value, percent);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (query != IntPtr.Zero)
            {
                PdhCloseQuery(query);
            }
        }
    }

    /// <summary>
    /// Samples CPU clock, load, Windows power/thermal performance limit, and ACPI thermal zone temperature (if exposed).
    /// Returns null only if no counter or sensor could be read at all.
    /// </summary>
    public static CpuThermalSample? SampleCpuThermal()
    {
        var baseMhz = ReadBaseMhz();
        double? perfPct = null;
        double? loadPct = null;
        double? perfLimitPct = null;

        var query = IntPtr.Zero;
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out query) == 0)
            {
                var hasPerf = PdhAddEnglishCounter(query, PerformanceCounterPath, IntPtr.Zero, out var perfCounter) == 0;
                var hasLoad = PdhAddEnglishCounter(query, ProcessorTimeCounterPath, IntPtr.Zero, out var loadCounter) == 0;
                var hasLimit = PdhAddEnglishCounter(query, PerformanceLimitCounterPath, IntPtr.Zero, out var limitCounter) == 0;

                if ((hasPerf || hasLoad || hasLimit) && PdhCollectQueryData(query) == 0)
                {
                    Thread.Sleep(SampleGap);
                    if (PdhCollectQueryData(query) == 0)
                    {
                        if (hasPerf && PdhGetFormattedCounterValue(perfCounter, PdhFmtDouble, out _, out var pv) == 0 && pv.CStatus == 0 && pv.DoubleValue > 0)
                        {
                            perfPct = pv.DoubleValue;
                        }

                        if (hasLoad && PdhGetFormattedCounterValue(loadCounter, PdhFmtDouble, out _, out var lv) == 0 && lv.CStatus == 0)
                        {
                            loadPct = Math.Clamp(lv.DoubleValue, 0.0, 100.0);
                        }

                        if (hasLimit && PdhGetFormattedCounterValue(limitCounter, PdhFmtDouble, out _, out var lim) == 0 && lim.CStatus == 0 && lim.DoubleValue > 0)
                        {
                            perfLimitPct = lim.DoubleValue;
                        }
                    }
                }
            }
        }
        catch
        {
            // PDH failure: fall back to whatever sensors remain.
        }
        finally
        {
            if (query != IntPtr.Zero)
            {
                PdhCloseQuery(query);
            }
        }

        var tempC = QueryAcpiCpuTempC();
        double? effectiveMhz = baseMhz is > 0 && perfPct is > 0
            ? baseMhz.Value * perfPct.Value / 100.0
            : null;

        return tempC is null && effectiveMhz is null && loadPct is null && perfLimitPct is null
            ? null
            : new CpuThermalSample(tempC, effectiveMhz, baseMhz, perfPct, loadPct, perfLimitPct);
    }

    private static double? QueryAcpiCpuTempC()
    {
        if (_acpiThermalUnsupported || !OperatingSystem.IsWindows())
        {
            return null;
        }

        dynamic? locator = null;
        try
        {
            var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator", throwOnError: false);
            if (type is null)
            {
                _acpiThermalUnsupported = true;
                return null;
            }

            locator = Activator.CreateInstance(type);
            if (locator is null)
            {
                _acpiThermalUnsupported = true;
                return null;
            }

            dynamic service = locator.ConnectServer(".", @"root\WMI");
            dynamic set = service.ExecQuery("SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            int count = set.Count;
            double? maxCelsius = null;
            for (var i = 0; i < count; i++)
            {
                dynamic item = set.ItemIndex(i);
                var rawObj = (object?)item.Properties_.Item("CurrentTemperature").Value;
                if (rawObj is null)
                {
                    continue;
                }

                var raw = Convert.ToUInt64(rawObj);
                var c = GameOptimizer.Diagnostics.TelemetryFormat.KelvinTenthsToCelsius(raw);
                if (c is not null && (maxCelsius is null || c.Value > maxCelsius.Value))
                {
                    maxCelsius = c;
                }
            }

            if (maxCelsius is null)
            {
                _acpiThermalUnsupported = true;
            }

            return maxCelsius;
        }
        catch
        {
            // Motherboard/ACPI does not expose thermal zone temperature via WMI; remember so we don't retry every 5s.
            _acpiThermalUnsupported = true;
            return null;
        }
        finally
        {
            if (locator is not null)
            {
                try
                {
                    Marshal.FinalReleaseComObject(locator);
                }
                catch
                {
                    // Already released.
                }
            }
        }
    }

    public static GpuTelemetry? QueryNvidiaGpu()
    {
        var exe = ProcessRunner.System32("nvidia-smi.exe");
        if (!File.Exists(exe))
        {
            return null;
        }

        try
        {
            var result = new ProcessRunner().Run(
                exe,
                new[]
                {
                    "--query-gpu=temperature.gpu,clocks.gr,power.draw,clocks_throttle_reasons.active,pcie.link.gen.current,pcie.link.gen.max,pcie.link.width.current,pcie.link.width.max,utilization.gpu,memory.used,memory.total",
                    "--format=csv,noheader,nounits",
                },
                TimeSpan.FromSeconds(5));
            return result.Success ? GameOptimizer.Diagnostics.TelemetryFormat.ParseNvidiaSmi(result.StdOut) : null;
        }
        catch
        {
            return null;
        }
    }

    private static double? ReadBaseMhz()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return key?.GetValue("~MHz") is int mhz && mhz > 0 ? mhz : null;
        }
        catch
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PdhFmtCounterValue
    {
        [FieldOffset(0)]
        public uint CStatus;

        [FieldOffset(8)]
        public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhFmtCounterValueItemLarge
    {
        public IntPtr SzName;
        public uint CStatus;
        public long LongValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string counterPath, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PdhFmtCounterValue value);

    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
