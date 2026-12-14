using GameOptimizer.Core.Models;

namespace GameOptimizer.Core.Engine;

/// <summary>
/// Pure, unit-testable process classification rules for the runtime Gaming Boost service.
/// Strictly protects Windows system processes and ALL anti-cheat processes (AI.md §2.4).
/// </summary>
public static class ProcessBoostRules
{
    public const uint NormalPriorityClass = 0x00000020;
    public const uint BelowNormalPriorityClass = 0x00004000;
    public const uint AboveNormalPriorityClass = 0x00008000;
    public const uint HighPriorityClass = 0x00000080;
    public const uint RealtimePriorityClass = 0x00000100;

    public const int IoPriorityVeryLow = 0;
    public const int IoPriorityNormal = 2;
    public const int PagePriorityVeryLow = 1;
    public const int PagePriorityNormal = 5;

    /// <summary>Core Windows processes that must NEVER have their priority or EcoQoS touched.</summary>
    public static readonly IReadOnlySet<string> ProtectedSystemProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "memory compression",
        "smss", "csrss", "wininit", "services", "lsass", "lsm", "winlogon",
        "dwm", "fontdrvhost", "audiodg", "svchost", "explorer",
        "sihost", "taskhostw", "ctfmon", "conhost", "runtimebroker",
        "dllhost", "spoolsv", "wudfhost", "dashost", "lsaiso",
        "msmpeng", "nissrv", "securityhealthservice", "securityhealthsystray", "smartscreen",
        "trustedinstaller", "tiworker", "werfault", "taskmgr", "perfmon",
        "gameoptimizer", "gameoptimizer.app",
    };

    /// <summary>Anti-cheat services and processes that must NEVER be touched (AI.md §2.4).</summary>
    public static readonly IReadOnlySet<string> AntiCheatProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "vgc", "vgk", "vgtray", "riotclientservices", "riotclientux",
        "beservice", "bedaisy",
        "easyanticheat", "easyanticheat_eos", "eac_launcher",
        "faceit", "faceitclient", "faceitservice",
        "pnkbstr", "pnkbstra", "pnkbstrb",
        "sguard64", "sguardsvc64",
        "xhunter1", "nprotect", "gamemon", "gamemon64",
        "mhyprot", "mhyprot2", "hoyokprotect", "ricochet", "equ8", "wellbia", "xigncode",
    };

    /// <summary>Known non-game background resource hogs safe to throttle (BELOW_NORMAL + EcoQoS + Low I/O) while gaming.</summary>
    public static readonly IReadOnlySet<string> BackgroundResourceHogs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi",
        "wallpaper32", "wallpaper64",
        "onedrive", "teams", "ms-teams", "spotify",
        "epicwebhelper", "steamwebhelper",
        "searchhost", "widgets", "widgetservice",
        "shapr3d",
        "icue", "armourycrate", "armourycrate.usersessionhelper",
        "lghub", "lghub_agent", "razersynapse", "razercentral",
        "creative cloud", "adobeipcbroker", "ccxprocess",
        "phoneexperiencehost",
    };

    /// <summary>
    /// Voice/communication apps: throttled ONLY with BELOW_NORMAL_PRIORITY_CLASS (never EcoQoS, never
    /// lowered I/O or Page priority, never pinned away) to prevent robotic audio or call dropouts.
    /// </summary>
    public static readonly IReadOnlySet<string> VoiceApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "discord", "telegram", "slack",
    };

    /// <summary>Non-game fullscreen apps (media players, browsers, IDEs, capture tools) excluded from game boosting.</summary>
    private static readonly HashSet<string> NonGameFullscreenApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "arc",
        "vlc", "mpv", "mpc-hc64", "mpc-be64", "potplayermini64", "wmplayer", "video.ui",
        "obs64", "obs32", "streamlabs obs", "discord",
        "code", "devenv", "rider64", "idea64", "windowsterminal", "powershell", "pwsh", "cmd",
        "mstsc", "anydesk", "teamviewer", "parsec",
        "powerpnt", "winword", "excel", "acrobat", "photoshop", "premiere", "blender", "shapr3d",
        "snippingtool", "screenclippinghost", "lockapp", "shellexperiencehost", "startmenuexperiencehost",
        "steam", "epicgameslauncher", "battlenet", "eadesktop", "upc", "galaxyclient",
    };

    /// <summary>Well-known game executables (without .exe) recognized even in borderless/windowed mode.</summary>
    public static readonly IReadOnlySet<string> KnownGameProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "cs2", "csgo", "valorant-win64-shipping", "league of legends", "dota2",
        "fortniteclient-win64-shipping", "r5apex", "r5apex_dx12", "overwatch",
        "tslgame", "eldenring", "cyberpunk2077", "gta5", "gta5_enhanced", "playgtav",
        "cod", "modernwarfare", "bf2042", "helldivers2", "marvel-win64-shipping",
        "deadlock", "narakabladepoint", "genshinimpact", "starrail", "client-win64-shipping",
        "robloxplayerbeta", "destiny2", "warframe.x64",
        "pathofexile", "pathofexile_x64", "pathofexilesteam", "diablo iv",
        "bg3", "bg3_dx11", "wow", "wowclassic", "ffxiv_dx11",
        "rainbowsix", "rainbowsix_vulkan", "rocketleague", "fc24", "fc25",
        "palworld-win64-shipping", "b1-win64-shipping", "escapefromtarkov",
        "rustclient", "dayz_x64", "arma3_x64", "warthunder", "aces", "worldoftanks",
        "monsterhunterwilds", "re4", "hogwartslegacy", "starfield", "witcher3", "rdr2", "wwm", "yysls",
    };

    private static readonly string[] GameLibraryPathHints =
    {
        @"\steamapps\common\",
        @"\epic games\",
        @"\riot games\",
        @"\xboxgames\",
        @"\ubisoft\ubisoft game launcher\games\",
        @"\ea games\",
        @"\origin games\",
        @"\gog galaxy\games\",
        @"\battle.net\",
        @"\mihoyo\",
        @"\hoyoverse\",
    };

    public static string NormalizeName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return string.Empty;
        }

        var name = Path.GetFileName(processName.Trim());
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    public static bool IsProtectedSystemProcess(string? processName)
    {
        var name = NormalizeName(processName);
        return string.IsNullOrEmpty(name) || ProtectedSystemProcesses.Contains(name);
    }

    public static bool IsAntiCheatProcess(string? processName)
    {
        var name = NormalizeName(processName);
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        if (AntiCheatProcesses.Contains(name))
        {
            return true;
        }

        return name.Contains("anticheat", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("pnkbstr", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("faceit", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("sguard", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Browsers, capture/creative tools, launchers, background hogs, voice apps: never boosted as a "game".</summary>
    public static bool IsKnownNonGameApp(string? processName)
    {
        var name = NormalizeName(processName);
        return !string.IsNullOrEmpty(name)
            && (NonGameFullscreenApps.Contains(name) || BackgroundResourceHogs.Contains(name) || VoiceApps.Contains(name));
    }

    public static bool IsProtectedProcess(string? processName) =>
        IsProtectedSystemProcess(processName) || IsAntiCheatProcess(processName);

    public static bool IsBackgroundHog(string? processName)
    {
        var name = NormalizeName(processName);
        if (string.IsNullOrEmpty(name) || IsProtectedProcess(name))
        {
            return false;
        }

        return BackgroundResourceHogs.Contains(name);
    }

    public static bool IsVoiceApp(string? processName)
    {
        var name = NormalizeName(processName);
        if (string.IsNullOrEmpty(name) || IsProtectedProcess(name))
        {
            return false;
        }

        return VoiceApps.Contains(name);
    }

    public static bool IsThrottleCandidate(string? processName) =>
        IsBackgroundHog(processName) || IsVoiceApp(processName);

    /// <summary>
    /// Determines whether the foreground process is an active game safe to boost.
    /// Never matches protected system, anti-cheat, browser, voice, or media/IDE processes.
    /// </summary>
    public static bool IsLikelyGame(ForegroundProcessInfo fg, IReadOnlySet<string>? userConfiguredGames = null)
    {
        var name = NormalizeName(fg.ProcessName);
        if (string.IsNullOrEmpty(name) || IsProtectedProcess(name) || BackgroundResourceHogs.Contains(name) || VoiceApps.Contains(name))
        {
            return false;
        }

        if (userConfiguredGames is not null && userConfiguredGames.Contains(name))
        {
            return true;
        }

        if (KnownGameProcesses.Contains(name))
        {
            return true;
        }

        if (NonGameFullscreenApps.Contains(name))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(fg.ExecutablePath))
        {
            var path = fg.ExecutablePath;
            if (GameLibraryPathHints.Any(h => path.Contains(h, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        // Fullscreen heuristic: covers the entire monitor and uses substantial memory (> 150 MB).
        return fg.IsFullscreen && fg.WorkingSetMb >= 150;
    }
}
