using System.Globalization;
using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;

namespace GameOptimizer.Tweaks.Network;

public sealed class NetworkThrottlingTweak : RegistryTweakBase
{
    public const string TweakId = "net.throttling";

    public NetworkThrottlingTweak()
        : base(TweakId, TweakCategory.Network, RiskLevel.Safe, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context) => new[]
    {
        new RegistryTarget(RegHive.LocalMachine, RegistryPaths.MultimediaSystemProfile, RegistryPaths.NetworkThrottlingIndex, RegValue.DWord(0xFFFFFFFF)),
    };
}

/// <summary>Disables TCP delayed ACK (TcpAckFrequency = 1) only on the adapter that actually carries traffic.</summary>
public sealed class NagleTweak : RegistryTweakBase
{
    public const string TweakId = "net.nagle";

    public NagleTweak()
        : base(TweakId, TweakCategory.Network, RiskLevel.Safe, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    protected override string NoTargetsMessage => "Không tìm thấy khóa TCP/IP của card mạng đang dùng.";

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        profile.ActiveNetwork is null ? No("Không có card mạng đang kết nối Internet.") : Ok();

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context)
    {
        var nic = context.Profile.ActiveNetwork;
        if (nic is null || !NetworkPaths.IsGuid(nic.Id))
        {
            return Array.Empty<RegistryTarget>();
        }

        var key = $@"{RegistryPaths.TcpipInterfaces}\{nic.Id}";
        return new[]
        {
            new RegistryTarget(RegHive.LocalMachine, key, RegistryPaths.TcpAckFrequency, RegValue.DWord(1), CreateKeyIfMissing: false),
        };
    }
}

/// <summary>
/// Ethernet power saving: PnPCapabilities (always) + EEE / green / ULP keywords only when the driver exposes them.
/// </summary>
public sealed class NicPowerTweak : RegistryTweakBase
{
    public const string TweakId = "net.nicpower";

    public NicPowerTweak()
        : base(TweakId, TweakCategory.Network, RiskLevel.Moderate, PresetLevel.CustomOnly, requiresReboot: true)
    {
    }

    protected override string NoTargetsMessage => "Không tìm thấy khóa driver của card Ethernet.";

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile)
    {
        if (profile.ActiveNetwork is null)
        {
            return No("Không có card mạng đang kết nối.");
        }

        return profile.ActiveNetwork.Type == NicType.Ethernet
            ? Ok()
            : No("Chỉ áp dụng cho card Ethernet (Wi-Fi dùng mục 'Wi-Fi hiệu năng tối đa').");
    }

    protected override IReadOnlyList<RegistryTarget> GetTargets(TweakContext context)
    {
        var nic = context.Profile.ActiveNetwork;
        if (nic is null)
        {
            return Array.Empty<RegistryTarget>();
        }

        var classKey = NetworkPaths.FindAdapterClassKey(context.Services.Registry, nic.Id);
        if (classKey is null)
        {
            return Array.Empty<RegistryTarget>();
        }

        var registry = context.Services.Registry;
        var targets = new List<RegistryTarget>
        {
            new(RegHive.LocalMachine, classKey, RegistryPaths.PnPCapabilities, RegValue.DWord(NicPowerKeywords.PnPCapabilitiesNoPowerOff), CreateKeyIfMissing: false),
        };

        var keywords = new[] { NicPowerKeywords.Eee, NicPowerKeywords.SelectiveSuspend }.Concat(NicPowerKeywords.VendorKeywords);
        foreach (var keyword in keywords)
        {
            var existing = registry.GetValue(RegHive.LocalMachine, classKey, keyword);
            if (existing is null)
            {
                continue; // Only flip what the driver actually exposes.
            }

            var off = existing.Kind is RegKind.DWord or RegKind.QWord ? new RegValue(existing.Kind, 0L) : RegValue.Text("0");
            targets.Add(new RegistryTarget(RegHive.LocalMachine, classKey, keyword, off, CreateKeyIfMissing: false));
        }

        return targets;
    }
}

public sealed class WifiPowerTweak : PowerSettingTweakBase
{
    public const string TweakId = "net.wifipower";

    public WifiPowerTweak()
        : base(
            TweakId,
            TweakCategory.Network,
            RiskLevel.Safe,
            PresetLevel.CustomOnly,
            PowerGuids.SubWirelessAdapter,
            PowerGuids.WirelessPowerSaving,
            desired: 0,
            label: "Wi-Fi Power Saving Mode")
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        profile.ActiveNetwork?.Type == NicType.Wifi ? Ok() : No("Máy không kết nối bằng Wi-Fi.");

    protected override string Describe(uint? value) => value switch
    {
        0 => "Maximum Performance",
        1 => "Low Power Saving",
        2 => "Medium Power Saving",
        3 => "Maximum Power Saving",
        null => "?",
        _ => value.Value.ToString(CultureInfo.InvariantCulture),
    };
}

/// <summary>Makes sure Auto-Tuning is "normal" and RSS is on. Never disables Auto-Tuning.</summary>
public sealed class TcpGlobalTweak : TweakBase
{
    public const string TweakId = "net.tcpglobal";

    private static readonly HashSet<string> KnownLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        "normal", "disabled", "highlyrestricted", "restricted", "experimental",
    };

    public TcpGlobalTweak()
        : base(TweakId, TweakCategory.Network, RiskLevel.Safe, PresetLevel.CustomOnly, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    public override TweakState GetCurrentState(TweakContext context)
    {
        var net = context.Services.Network;
        var level = net.GetTcpAutoTuningLevel();
        var rss = net.GetRssEnabled();
        var ok = (level is null || level == "normal") && rss != false;
        return new TweakState(ok, $"Auto-Tuning: {level ?? "?"} · RSS: {(rss is null ? "?" : rss.Value ? "bật" : "tắt")}");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var net = context.Services.Network;
        var level = net.GetTcpAutoTuningLevel();
        var rss = net.GetRssEnabled();
        if (level is not null)
        {
            snapshot.Data["AutoTuning"] = level;
        }

        if (rss is not null)
        {
            snapshot.Data["Rss"] = rss.Value ? "true" : "false";
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var net = context.Services.Network;
        var level = net.GetTcpAutoTuningLevel();
        var rss = net.GetRssEnabled();

        var changes = new List<PlannedChange>();
        var fixLevel = level is not null && level != "normal";
        var fixRss = rss == false;
        if (fixLevel)
        {
            changes.Add(new PlannedChange("TCP Auto-Tuning", level, "normal"));
        }

        if (fixRss)
        {
            changes.Add(new PlannedChange("Receive Side Scaling", "tắt", "bật"));
        }

        if (changes.Count == 0)
        {
            return Result(TweakOutcome.AlreadyOptimal, level is null ? "Không đọc được Auto-Tuning — giữ nguyên." : "Auto-Tuning và RSS đã chuẩn.");
        }

        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, "Sẽ chỉnh TCP global.", changes);
        }

        var ok = (!fixLevel || net.SetTcpAutoTuningLevel("normal")) & (!fixRss || net.SetRssEnabled(true));
        return ok
            ? Result(TweakOutcome.Applied, "Đã chỉnh TCP global.", changes)
            : Result(TweakOutcome.Failed, "netsh không áp dụng được một phần thay đổi.", changes);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var net = context.Services.Network;
        var ok = true;
        if (snapshot.Data.TryGetValue("AutoTuning", out var level) && KnownLevels.Contains(level) && net.GetTcpAutoTuningLevel() != level)
        {
            ok &= net.SetTcpAutoTuningLevel(level);
        }

        if (snapshot.Data.TryGetValue("Rss", out var rss) && rss == "false" && net.GetRssEnabled() != false)
        {
            ok &= net.SetRssEnabled(false);
        }

        return ok ? Reverted() : Result(TweakOutcome.Failed, "Không khôi phục được toàn bộ TCP global.");
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

public sealed class DnsTweak : TweakBase
{
    public const string TweakId = "net.dns";

    public DnsTweak()
        : base(TweakId, TweakCategory.Network, RiskLevel.Safe, PresetLevel.CustomOnly, requiresReboot: false)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) =>
        profile.ActiveNetwork is null ? No("Không có card mạng đang kết nối.") : Ok();

    public static IReadOnlyList<string> DesiredServers(DnsProvider provider) => provider switch
    {
        DnsProvider.Cloudflare => DnsServers.Cloudflare,
        DnsProvider.Google => DnsServers.Google,
        _ => Array.Empty<string>(),
    };

    private static string Describe(IReadOnlyList<string> servers) => servers.Count == 0 ? "Tự động (DHCP)" : string.Join(", ", servers);

    private static IReadOnlyList<string> ReadCurrent(TweakContext context, NetworkAdapterInfo nic)
    {
        var raw = context.Services.Registry.GetValue(RegHive.LocalMachine, $@"{RegistryPaths.TcpipInterfaces}\{nic.Id}", RegistryPaths.NameServer)?.AsText;
        return NetworkPaths.SplitServers(raw);
    }

    private static bool SetServers(INetworkService network, int index, IReadOnlyList<string> servers) =>
        servers.Count == 0 ? network.SetDnsDhcp(index) : network.SetDnsStatic(index, servers);

    public override TweakState GetCurrentState(TweakContext context)
    {
        var nic = context.Profile.ActiveNetwork;
        if (nic is null)
        {
            return new TweakState(false, "Không có card mạng");
        }

        var current = ReadCurrent(context, nic);
        var desired = DesiredServers(context.Options.Dns);
        return new TweakState(current.SequenceEqual(desired), $"DNS: {Describe(current)}");
    }

    public override TweakSnapshot? CaptureSnapshot(TweakContext context)
    {
        var snapshot = NewSnapshot();
        var nic = context.Profile.ActiveNetwork;
        if (nic is not null)
        {
            snapshot.Ipv4DnsByAdapter = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [nic.Id] = string.Join(",", ReadCurrent(context, nic)),
            };
        }

        return snapshot;
    }

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var nic = context.Profile.ActiveNetwork;
        if (nic is null)
        {
            return Result(TweakOutcome.Skipped, "Không có card mạng đang kết nối.");
        }

        var current = ReadCurrent(context, nic);
        var desired = DesiredServers(context.Options.Dns);
        if (current.SequenceEqual(desired))
        {
            return Result(TweakOutcome.AlreadyOptimal, $"DNS đang là {Describe(current)}.");
        }

        var change = new PlannedChange($"DNS IPv4 · {nic.Name}", Describe(current), Describe(desired));
        if (dryRun)
        {
            return Result(TweakOutcome.WouldApply, "Sẽ đổi DNS.", change);
        }

        var network = context.Services.Network;
        if (network.ResolveInterfaceIndex(nic.Id) is not { } index)
        {
            return Result(TweakOutcome.Failed, "Không tìm được card mạng đã chọn để đổi DNS.");
        }

        if (!SetServers(network, index, desired))
        {
            return Result(TweakOutcome.Failed, "netsh không đổi được DNS.", change);
        }

        network.FlushDnsCache();
        return Result(TweakOutcome.Applied, "Đã đổi DNS và flush cache.", change);
    }

    public override TweakResult Revert(TweakContext context, TweakSnapshot snapshot)
    {
        var originals = new Dictionary<string, string>(snapshot.Ipv4DnsByAdapter ?? [], StringComparer.OrdinalIgnoreCase);
        if (snapshot.Data.TryGetValue("AdapterId", out var legacyAdapter) && snapshot.Data.TryGetValue("NameServer", out var legacyServers))
        {
            originals[legacyAdapter] = legacyServers;
        }

        var network = context.Services.Network;
        var unresolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var (adapterId, storedServers) in originals)
        {
            // Windows can reuse an old interface index. Always resolve the current index by the saved adapter GUID.
            if (network.ResolveInterfaceIndex(adapterId) is not { } index)
            {
                unresolved.Add(adapterId, storedServers);
                continue;
            }

            var original = NetworkPaths.SplitServers(storedServers);
            var currentRaw = context.Services.Registry.GetValue(RegHive.LocalMachine,
                $@"{RegistryPaths.TcpipInterfaces}\{adapterId}", RegistryPaths.NameServer)?.AsText;
            if (NetworkPaths.SplitServers(currentRaw).SequenceEqual(original))
            {
                continue;
            }

            if (SetServers(network, index, original))
            {
                changed = true;
            }
            else
            {
                unresolved.Add(adapterId, storedServers);
            }
        }

        if (changed)
        {
            network.FlushDnsCache();
        }

        if (unresolved.Count == 0)
        {
            return Reverted("Đã khôi phục DNS gốc.");
        }

        if (unresolved.Count < originals.Count)
        {
            snapshot.Ipv4DnsByAdapter = unresolved;
            snapshot.Data.Remove("AdapterId");
            snapshot.Data.Remove("IfIndex");
            snapshot.Data.Remove("NameServer");
            snapshot.RestoreProgressChanged = true;
        }

        return Result(TweakOutcome.Failed, $"Chưa khôi phục được DNS cho card mạng: {string.Join(", ", unresolved.Keys)}.");
    }

    public override bool Verify(TweakContext context) => GetCurrentState(context).IsOptimal;
}

public sealed class NetFlushTweak : StatelessTweakBase
{
    public const string TweakId = "net.flush";

    public NetFlushTweak()
        : base(TweakId, TweakCategory.Network, RiskLevel.Safe, PresetLevel.CustomOnly)
    {
    }

    public override (bool Supported, string Reason) IsSupported(HardwareProfile profile) => Ok();

    public override TweakResult Apply(TweakContext context, bool dryRun)
    {
        var nic = context.Profile.ActiveNetwork;
        if (dryRun)
        {
            return Result(
                TweakOutcome.WouldApply,
                "Sẽ flush DNS và ARP.",
                new PlannedChange("DNS cache", "hiện tại", "xóa"),
                new PlannedChange("ARP cache" + (nic is null ? string.Empty : $" · {nic.Name}"), "hiện tại", "xóa"));
        }

        var net = context.Services.Network;
        var dns = net.FlushDnsCache();
        var arp = nic is null || net.FlushArpCache(net.ResolveInterfaceIndex(nic.Id) ?? nic.IfIndex);
        return dns && arp
            ? Result(TweakOutcome.Executed, "Đã flush DNS và ARP.")
            : Result(TweakOutcome.Failed, $"Flush chưa trọn vẹn (DNS: {(dns ? "OK" : "lỗi")}, ARP: {(arp ? "OK" : "lỗi")}).");
    }
}

internal static class NetworkPaths
{
    public static bool IsGuid(string id) => Guid.TryParse(id.Trim('{', '}'), out _) && id.StartsWith('{') && id.EndsWith('}');

    public static IReadOnlyList<string> SplitServers(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? Array.Empty<string>()
            : raw.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Finds Control\Class\{net}\NNNN whose NetCfgInstanceId equals the adapter GUID.</summary>
    public static string? FindAdapterClassKey(IRegistryAccess registry, string adapterId)
    {
        foreach (var sub in registry.GetSubKeyNames(RegHive.LocalMachine, RegistryPaths.NetAdapterClass))
        {
            if (sub.Length != 4 || !sub.All(char.IsDigit))
            {
                continue; // Skips "Properties" and other non-instance keys.
            }

            var path = $@"{RegistryPaths.NetAdapterClass}\{sub}";
            var id = registry.GetValue(RegHive.LocalMachine, path, RegistryPaths.NetCfgInstanceId)?.AsText;
            if (string.Equals(id, adapterId, StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }
        }

        return null;
    }
}
