namespace GameOptimizer.Core.Constants;

/// <summary>
/// Every registry location the app touches, in one place (AI.md §6.5 "No magic strings").
/// Paths are relative to the hive noted in each comment.
/// </summary>
public static class RegistryPaths
{
    // ---- CPU / scheduler ---------------------------------------------------------------------

    /// <summary>HKLM. Global switch for Power Throttling / EcoQoS (Windows 10 1709+).</summary>
    public const string PowerThrottling = @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling";
    public const string PowerThrottlingOff = "PowerThrottlingOff";

    /// <summary>HKLM. Quantum length/variability/foreground boost bit-field (Windows Internals, "Quantum").</summary>
    public const string PriorityControl = @"SYSTEM\CurrentControlSet\Control\PriorityControl";
    public const string Win32PrioritySeparation = "Win32PrioritySeparation";

    /// <summary>HKCU. Game Mode toggle shown in Settings > Gaming > Game Mode.</summary>
    public const string GameBar = @"Software\Microsoft\GameBar";
    public const string AutoGameModeEnabled = "AutoGameModeEnabled";
    public const string AllowAutoGameMode = "AllowAutoGameMode";

    /// <summary>HKLM. Windows 11 / Server 2022+: restores system-wide timer resolution requests.</summary>
    public const string SessionManagerKernel = @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel";
    public const string GlobalTimerResolutionRequests = "GlobalTimerResolutionRequests";

    /// <summary>HKLM. Kernel Memory Management (CPU Spectre/Meltdown mitigation overrides).</summary>
    public const string MemoryManagement = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
    public const string FeatureSettingsOverride = "FeatureSettingsOverride";
    public const string FeatureSettingsOverrideMask = "FeatureSettingsOverrideMask";

    /// <summary>HKLM. Device Guard / VBS &amp; Memory Integrity (opt-in Advanced only).</summary>
    public const string DeviceGuard = @"SYSTEM\CurrentControlSet\Control\DeviceGuard";
    public const string DeviceGuardPolicy = @"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard";
    public const string DeviceGuardVbsValue = "EnableVirtualizationBasedSecurity";
    public const string HvciScenario = @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity";
    public const string HvciEnabledValue = "Enabled";

    // ---- GPU ---------------------------------------------------------------------------------

    /// <summary>HKCU. Xbox Game Bar background recording (Game DVR).</summary>
    public const string GameConfigStore = @"System\GameConfigStore";
    public const string GameDvrEnabled = "GameDVR_Enabled";

    /// <summary>HKCU. Settings > Gaming > Captures.</summary>
    public const string GameDvrUser = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    public const string AppCaptureEnabled = "AppCaptureEnabled";
    public const string HistoricalCaptureEnabled = "HistoricalCaptureEnabled";

    /// <summary>HKLM. Group Policy key for GameDVR recording.</summary>
    public const string GameDvrPolicy = @"SOFTWARE\Policies\Microsoft\Windows\GameDVR";
    public const string AllowGameDvr = "AllowGameDVR";

    /// <summary>HKLM. Hardware-accelerated GPU scheduling: 2 = on, 1 = off.</summary>
    public const string GraphicsDrivers = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    public const string HwSchMode = "HwSchMode";

    /// <summary>HKLM. OverlayTestMode = 5 disables MPO (NVIDIA KB 5157 workaround for flicker/stutter).</summary>
    public const string Dwm = @"SOFTWARE\Microsoft\Windows\Dwm";
    public const string OverlayTestMode = "OverlayTestMode";

    /// <summary>HKLM. PnP device instances; MSI and Interrupt Affinity Policy live under each PCI instance.</summary>
    public const string EnumRoot = @"SYSTEM\CurrentControlSet\Enum";
    public const string MsiPropertiesSubKey = @"Device Parameters\Interrupt Management\MessageSignaledInterruptProperties";
    public const string MsiSupported = "MSISupported";
    public const string InterruptAffinityPolicy = @"Device Parameters\Interrupt Management\Affinity Policy";
    public const string DevicePolicy = "DevicePolicy";
    public const string AssignmentSetOverride = "AssignmentSetOverride";

    /// <summary>HKLM. Display adapter device class (0000, 0001...): VRAM, AMD ULPS, AMD UMD ShaderCache, AMD LargePage.</summary>
    public const string DisplayAdapterClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
    public const string DriverDesc = "DriverDesc";
    public const string MatchingDeviceId = "MatchingDeviceId";
    public const string HardwareInfoQwMemorySize = "HardwareInformation.qwMemorySize";
    public const string HardwareInfoMemorySize = "HardwareInformation.MemorySize";
    public const string AmdEnableUlps = "EnableUlps";
    public const string AmdEnableUlpsNa = "EnableUlps_NA";
    public const string AmdUmdSubKey = "UMD";
    public const string AmdShaderCache = "ShaderCache";
    public const string KmdEnableInternalLargePage = "KMD_EnableInternalLargePage";

    /// <summary>HKCU. DirectX per-game GPU preference and Win11 Optimizations for Windowed Games.</summary>
    public const string DirectXUserGpuPreferences = @"Software\Microsoft\DirectX\UserGpuPreferences";
    public const string DirectXUserGlobalSettings = "DirectXUserGlobalSettings";
    public const string SwapEffectUpgradeKey = "SwapEffectUpgradeEnable";
    public const string GpuPreferenceHighPerf = "GpuPreference=2;";

    // ---- Memory / MMCSS ----------------------------------------------------------------------

    /// <summary>HKLM. Multimedia Class Scheduler Service (MMCSS) configuration.</summary>
    public const string MultimediaSystemProfile = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    public const string SystemResponsiveness = "SystemResponsiveness";
    public const string NetworkThrottlingIndex = "NetworkThrottlingIndex";
    public const string MmcssGamesTask = MultimediaSystemProfile + @"\Tasks\Games";
    public const string GpuPriority = "GPU Priority";
    public const string Priority = "Priority";
    public const string SchedulingCategory = "Scheduling Category";
    public const string SfioPriority = "SFIO Priority";

    // ---- Network -----------------------------------------------------------------------------

    /// <summary>HKLM. Per-adapter TCP/IP parameters, sub-key = adapter GUID.</summary>
    public const string TcpipInterfaces = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
    public const string TcpAckFrequency = "TcpAckFrequency";
    public const string TcpNoDelay = "TCPNoDelay";
    public const string NameServer = "NameServer";

    /// <summary>HKLM. Network adapter device class (driver advanced properties live in 0000, 0001...).</summary>
    public const string NetAdapterClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
    public const string NetCfgInstanceId = "NetCfgInstanceId";

    /// <summary>HKLM. 0x18 = clear "Allow the computer to turn off this device to save power" (Microsoft KB).</summary>
    public const string PnPCapabilities = "PnPCapabilities";

    /// <summary>HKLM. Maps adapter GUID → PnP instance id (sub-key "{GUID}\Connection").</summary>
    public const string NetworkConnections = @"SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}";
    public const string PnPInstanceId = "PnPInstanceId";

    // ---- Storage -----------------------------------------------------------------------------

    /// <summary>HKLM. NTFS TRIM switch, same value "fsutil behavior set DisableDeleteNotify" writes.</summary>
    public const string FileSystem = @"SYSTEM\CurrentControlSet\Control\FileSystem";
    public const string DisableDeleteNotification = "DisableDeleteNotification";

    // ---- Visual Effects & Background Bloat ---------------------------------------------------

    /// <summary>HKCU. Windows transparency (Acrylic/Mica) toggle.</summary>
    public const string ThemesPersonalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    public const string EnableTransparency = "EnableTransparency";

    /// <summary>HKCU. Performance Options visual effects setting (2 = Adjust for best performance, 3 = Custom).</summary>
    public const string ExplorerVisualEffects = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects";
    public const string VisualFxSetting = "VisualFXSetting";

    /// <summary>HKCU. Taskbar animations (0 = off). Same value WinUtil "Visual Effects" and Atlas OS set.</summary>
    public const string ExplorerAdvanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    public const string TaskbarAnimations = "TaskbarAnimations";

    /// <summary>HKCU. Aero Peek desktop preview (0 = off).</summary>
    public const string DwmUser = @"Software\Microsoft\Windows\DWM";
    public const string EnableAeroPeek = "EnableAeroPeek";

    /// <summary>HKCU. Window minimize/maximize animation ("0" = Off, "1" = On).</summary>
    public const string ControlPanelDesktopWindowMetrics = @"Control Panel\Desktop\WindowMetrics";
    public const string MinAnimate = "MinAnimate";

    /// <summary>HKCU. Background UWP Apps global disable (1 = disabled).</summary>
    public const string BackgroundAccessApplications = @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications";
    public const string GlobalUserDisabled = "GlobalUserDisabled";

    /// <summary>HKLM. Windows Widgets / News and Interests policy (0 = disabled).</summary>
    public const string DshPolicy = @"SOFTWARE\Policies\Microsoft\Dsh";
    public const string AllowNewsAndInterests = "AllowNewsAndInterests";

    /// <summary>HKCU. Search Highlights toggle (0 = disabled).</summary>
    public const string SearchSettings = @"Software\Microsoft\Windows\CurrentVersion\SearchSettings";
    public const string IsDynamicSearchBoxEnabled = "IsDynamicSearchBoxEnabled";

    /// <summary>HKCU. Windows background content / tips / suggestions delivery.</summary>
    public const string ContentDeliveryManager = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    public const string SystemPaneSuggestionsEnabled = "SystemPaneSuggestionsEnabled";
    public const string SoftLandingEnabled = "SoftLandingEnabled";

    // ---- Misc --------------------------------------------------------------------------------

    /// <summary>HKLM. Restore-point throttle (minutes); documented for SystemRestore.CreateRestorePoint.</summary>
    public const string SystemRestore = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
    public const string RestorePointCreationFrequency = "SystemRestorePointCreationFrequency";

    /// <summary>HKLM. OS product information.</summary>
    public const string WindowsCurrentVersion = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    /// <summary>HKLM. CPU brand string / vendor.</summary>
    public const string CentralProcessor0 = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0";
}

/// <summary>NDIS standardized / common vendor keywords for NIC power saving (only edited when present).</summary>
public static class NicPowerKeywords
{
    /// <summary>Standardized NDIS keyword for Energy-Efficient Ethernet (802.3az).</summary>
    public const string Eee = "*EEE";

    /// <summary>NDIS standardized keyword for USB selective suspend.</summary>
    public const string SelectiveSuspend = "*SelectiveSuspend";

    /// <summary>Vendor keywords (Realtek / Intel INF) — never created, only flipped when the driver exposes them.</summary>
    public static readonly string[] VendorKeywords =
    {
        "AdvancedEEE",
        "EnableGreenEthernet",
        "GigaLite",
        "PowerSavingMode",
        "ULPMode",
    };

    public const long PnPCapabilitiesNoPowerOff = 0x18;
}

public static class DnsServers
{
    public static readonly string[] Cloudflare = { "1.1.1.1", "1.0.0.1" };
    public static readonly string[] Google = { "8.8.8.8", "8.8.4.4" };
}
