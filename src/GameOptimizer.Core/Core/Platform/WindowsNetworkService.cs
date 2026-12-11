using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameOptimizer.Core.Contracts;

namespace GameOptimizer.Core.Platform;

[SupportedOSPlatform("windows")]
public sealed class WindowsNetworkService : INetworkService
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private static readonly HashSet<string> AutoTuningLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        "normal", "disabled", "highlyrestricted", "restricted", "experimental",
    };

    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(15);

    private readonly ProcessRunner _runner;
    private readonly object _cacheGate = new();
    private (DateTime At, string? Level)? _autoTuningCache;
    private (DateTime At, bool? Enabled)? _rssCache;

    public WindowsNetworkService(ProcessRunner runner) => _runner = runner;

    // Cache netsh/PowerShell reads briefly and drop the cache on every write.
    private void InvalidateCache()
    {
        lock (_cacheGate)
        {
            _autoTuningCache = null;
            _rssCache = null;
        }
    }

    private static string Netsh => ProcessRunner.System32("netsh.exe");

    public string? GetTcpAutoTuningLevel()
    {
        lock (_cacheGate)
        {
            if (_autoTuningCache is { } c && DateTime.UtcNow - c.At < CacheTtl)
            {
                return c.Level;
            }
        }

        RefreshTcpGlobalCache();
        lock (_cacheGate)
        {
            return _autoTuningCache?.Level;
        }
    }

    public bool SetTcpAutoTuningLevel(string level)
    {
        if (!AutoTuningLevels.Contains(level))
        {
            throw new ArgumentException($"Mức Auto-Tuning không hợp lệ: {level}", nameof(level));
        }

        InvalidateCache();
        return _runner.Run(Netsh, new[] { "int", "tcp", "set", "global", $"autotuninglevel={level.ToLowerInvariant()}" }, Timeout).Success;
    }

    public bool? GetRssEnabled()
    {
        lock (_cacheGate)
        {
            if (_rssCache is { } c && DateTime.UtcNow - c.At < CacheTtl)
            {
                return c.Enabled;
            }
        }

        RefreshTcpGlobalCache();
        lock (_cacheGate)
        {
            return _rssCache?.Enabled;
        }
    }

    /// <summary>
    /// Reads both Auto-Tuning Level and RSS state via a single lightweight "netsh int tcp show global"
    /// (~30 ms) instead of spawning two cold PowerShell instances on startup.
    /// </summary>
    private void RefreshTcpGlobalCache()
    {
        var netsh = _runner.Run(Netsh, new[] { "int", "tcp", "show", "global" }, TimeSpan.FromSeconds(5));
        var (level, rss) = netsh.Success ? ParseNetshTcpGlobal(netsh.StdOut) : (null, (bool?)null);

        var now = DateTime.UtcNow;
        lock (_cacheGate)
        {
            _autoTuningCache = (now, level);
            _rssCache = (now, rss);
        }
    }

    /// <summary>Parses "netsh int tcp show global" output for Auto-Tuning Level and RSS state.</summary>
    public static (string? AutoTuningLevel, bool? RssEnabled) ParseNetshTcpGlobal(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return (null, null);
        }

        string? level = null;
        bool? rss = null;

        foreach (var rawLine in output.Split('\n'))
        {
            var colon = rawLine.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var key = rawLine[..colon].Trim();
            var value = rawLine[(colon + 1)..].Trim().ToLowerInvariant();

            if (key.Contains("Auto-Tuning", StringComparison.OrdinalIgnoreCase)
                || key.Contains("Receive Window", StringComparison.OrdinalIgnoreCase))
            {
                if (AutoTuningLevels.Contains(value))
                {
                    level = value;
                }
            }
            else if (key.Contains("Receive-Side Scaling", StringComparison.OrdinalIgnoreCase)
                || key.Contains("RSS", StringComparison.OrdinalIgnoreCase))
            {
                if (value == "enabled")
                {
                    rss = true;
                }
                else if (value == "disabled")
                {
                    rss = false;
                }
            }
        }

        return (level, rss);
    }

    public bool SetRssEnabled(bool enabled)
    {
        InvalidateCache();
        return _runner.Run(Netsh, new[] { "int", "tcp", "set", "global", enabled ? "rss=enabled" : "rss=disabled" }, Timeout).Success;
    }

    public bool SetDnsStatic(int interfaceIndex, IReadOnlyList<string> servers)
    {
        if (servers.Count == 0)
        {
            return SetDnsDhcp(interfaceIndex);
        }

        foreach (var s in servers)
        {
            if (!IPAddress.TryParse(s, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            {
                throw new ArgumentException($"Địa chỉ DNS không hợp lệ: {s}");
            }
        }

        var idx = interfaceIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var first = _runner.Run(
            Netsh,
            new[] { "interface", "ipv4", "set", "dnsservers", $"name={idx}", "source=static", $"address={servers[0]}", "register=primary", "validate=no" },
            Timeout);
        if (!first.Success)
        {
            return false;
        }

        for (var i = 1; i < servers.Count; i++)
        {
            var r = _runner.Run(
                Netsh,
                new[] { "interface", "ipv4", "add", "dnsservers", $"name={idx}", $"address={servers[i]}", $"index={i + 1}", "validate=no" },
                Timeout);
            if (!r.Success)
            {
                return false;
            }
        }

        return true;
    }

    public bool SetDnsDhcp(int interfaceIndex) =>
        _runner.Run(
            Netsh,
            new[] { "interface", "ipv4", "set", "dnsservers", $"name={interfaceIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)}", "source=dhcp" },
            Timeout).Success;

    public bool FlushDnsCache()
    {
        try
        {
            if (DnsFlushResolverCache())
            {
                return true;
            }
        }
        catch (EntryPointNotFoundException)
        {
            // Fall back to the documented tool below.
        }

        return _runner.Run(ProcessRunner.System32("ipconfig.exe"), new[] { "/flushdns" }, Timeout).Success;
    }

    public bool FlushArpCache(int interfaceIndex) => FlushIpNetTable((uint)interfaceIndex) == 0;

    public int? ResolveInterfaceIndex(string adapterId)
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!string.Equals(nic.Id, adapterId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                return nic.GetIPProperties().GetIPv4Properties()?.Index;
            }
            catch (NetworkInformationException)
            {
                return null;
            }
        }

        return null;
    }

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    private static extern bool DnsFlushResolverCache();

    [DllImport("iphlpapi.dll")]
    private static extern int FlushIpNetTable(uint dwIfIndex);
}
