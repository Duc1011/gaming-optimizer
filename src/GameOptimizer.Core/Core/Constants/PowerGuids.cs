namespace GameOptimizer.Core.Constants;

/// <summary>
/// Power scheme / setting GUIDs. Source: "powercfg /list", "powercfg /query" and the
/// Windows SDK header winnt.h (GUID_TYPICAL_POWER_SAVINGS, GUID_MIN_POWER_SAVINGS...).
/// </summary>
public static class PowerGuids
{
    /// <summary>Balanced (GUID_TYPICAL_POWER_SAVINGS).</summary>
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");

    /// <summary>High performance (GUID_MIN_POWER_SAVINGS).</summary>
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    /// <summary>Ultimate Performance template (hidden; created via duplicate, Windows 10 1803+).</summary>
    public static readonly Guid UltimatePerformance = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

    // Optimizer-owned destination GUIDs, independent of the Windows template GUIDs above.
    public static readonly Guid AppHighPerformance = new("336e4d54-062a-4ba9-989f-581486b4ca70");
    public static readonly Guid AppUltimatePerformance = new("3c8ebe40-a640-4521-a5a4-ea80852c85d2");

    /// <summary>Windows 10/11 Modern Standby Power Overlay: Better Battery.</summary>
    public static readonly Guid OverlayBetterBattery = new("961cc777-2547-4f9d-8174-7d86181b8a7a");

    /// <summary>Windows 10/11 Modern Standby Power Overlay: Balanced / Better Performance (default).</summary>
    public static readonly Guid OverlayBalanced = Guid.Empty;

    /// <summary>Windows 10/11 Modern Standby Power Overlay: Best Performance (EPP = 0).</summary>
    public static readonly Guid OverlayBestPerformance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    /// <summary>Sub-group "Processor power management" (SUB_PROCESSOR).</summary>
    public static readonly Guid SubProcessor = new("54533251-82be-4824-96c1-47b60b740d00");

    /// <summary>"Processor performance core parking min cores" (CPMINCORES): 0–100 (%).</summary>
    public static readonly Guid ProcessorCoreParkingMinCores = new("0cc5b647-c1df-4637-891a-dec35c318583");

    /// <summary>"Processor performance boost mode" (PERFBOOSTMODE): 0 = Disabled, 1 = Enabled, 2 = Aggressive.</summary>
    public static readonly Guid ProcessorPerformanceBoostMode = new("be337238-0d82-4146-a960-4f3749d470c7");

    /// <summary>"Maximum processor state" (PROCTHROTTLEMAX): 0–100 (%).</summary>
    public static readonly Guid ProcessorMaxState = new("bc5038f7-23e0-4960-96da-33abaf5935ec");

    /// <summary>"Processor energy performance preference policy" (PERFEPP): 0 = Max Performance .. 100 = Max Efficiency.</summary>
    public static readonly Guid ProcessorPerfEpp = new("36687f9e-e3a5-4dbf-b1dc-15eb381c6863");

    /// <summary>"Heterogeneous policy in effect" (HETEROPOLICY): scheduler policy for hybrid P/E-core CPUs.</summary>
    public static readonly Guid ProcessorHeteroPolicy = new("7f2f5cfa-f10c-4823-b5e1-e93ae85f46b5");

    /// <summary>Sub-group "Hard disk" (SUB_DISK).</summary>
    public static readonly Guid SubDisk = new("0012ee47-9041-4b5d-9b77-535fba8b1442");

    /// <summary>"NVMe NOPPME" (Non-Operational Power State Permissive Mode Enable): 0 = Off, 1 = On.</summary>
    public static readonly Guid NvmeNoppme = new("fc7372b6-ab2d-43ee-8797-15e9841f2cca");

    /// <summary>"Primary NVMe Idle Timeout" (ms; 0 disables APST idle transition on AC).</summary>
    public static readonly Guid NvmeIdleTimeout = new("d639518a-e56d-4345-8af2-b9f32fb26109");

    /// <summary>Sub-group "PCI Express".</summary>
    public static readonly Guid SubPciExpress = new("501a4d13-42af-4429-9fd1-a8218c268e20");

    /// <summary>"Link State Power Management": 0 = Off, 1 = Moderate, 2 = Maximum savings.</summary>
    public static readonly Guid PciExpressAspm = new("ee12f906-d277-404b-b6da-e5fa1a576df5");

    /// <summary>Sub-group "Wireless Adapter Settings".</summary>
    public static readonly Guid SubWirelessAdapter = new("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1");

    /// <summary>"Power Saving Mode": 0 = Maximum Performance ... 3 = Maximum Power Saving.</summary>
    public static readonly Guid WirelessPowerSaving = new("12bbebe6-58d6-4636-95bb-3217ef867c1a");
}

/// <summary>Native constants (sources: phnt / Windows SDK headers).</summary>
public static class NativeConstants
{
    /// <summary>SYSTEM_INFORMATION_CLASS.SystemMemoryListInformation.</summary>
    public const int SystemMemoryListInformation = 80;

    /// <summary>SYSTEM_MEMORY_LIST_COMMAND.MemoryPurgeStandbyList.</summary>
    public const int MemoryPurgeStandbyList = 4;

    public const string SeProfileSingleProcessPrivilege = "SeProfileSingleProcessPrivilege";

    /// <summary>powrprof ACCESS_SCHEME for PowerEnumerate.</summary>
    public const uint AccessScheme = 16;

    public const uint ErrorNoMoreItems = 259;

    /// <summary>0.5 ms expressed in 100-ns units.</summary>
    public const uint TimerResolutionHalfMs = 5000;
}

/// <summary>NVIDIA NVAPI Driver Settings (DRS) constants from NvApiDriverSettings.h.</summary>
public static class NvApiConstants
{
    // NvApiDriverSettings.h: FRL_FPS_ID.
    public const uint FrameRateLimiterId = 0x10835002;

    /// <summary>Power Management Mode (PREFERRED_PSTATE_ID).</summary>
    public const uint PreferredPStateId = 0x1057EB71;

    /// <summary>Power Management Mode: Adaptive (0x0).</summary>
    public const uint PreferredPStateAdaptive = 0x00000000;

    /// <summary>Power Management Mode: Prefer Maximum Performance (0x1).</summary>
    public const uint PreferredPStateMaxPerf = 0x00000001;

    /// <summary>Power Management Mode: Normal / Optimal Power (0x5).</summary>
    public const uint PreferredPStateNormal = 0x00000005;

    /// <summary>Shader Disk Cache toggle (PS_SHADERDISKCACHE_ID): 0 = Off, 1 = On.</summary>
    public const uint ShaderDiskCacheId = 0x00198FFF;

    /// <summary>Shader Disk Cache Max Size in MB (PS_SHADERDISKCACHE_MAX_SIZE_ID): 0 = Driver Default, 10240 = 10 GB, 0xFFFFFFFF = Unlimited.</summary>
    public const uint ShaderDiskCacheMaxSizeId = 0x00AC8497;

    public const uint ShaderCacheDriverDefault = 0x00000000;
    public const uint ShaderCache10Gb = 10240;
    public const uint ShaderCacheUnlimited = 0xFFFFFFFF;

    /// <summary>Texture Filtering - Quality (QUALITY_ENHANCEMENTS_ID): HighQuality=-10, Quality=0, Performance=10, HighPerformance=20.</summary>
    public const uint QualityEnhancementsId = 0x00CE2691;
    public const uint QualityEnhancementsQuality = 0x00000000;
    public const uint QualityEnhancementsPerformance = 0x0000000A;
    public const uint QualityEnhancementsHighPerformance = 0x00000014;

    /// <summary>Texture Filtering - Anisotropic sample optimization (PS_TEXFILTER_ANISO_OPTS2_ID): 0 = Off, 1 = On.</summary>
    public const uint TexFilterAnisoOpts2Id = 0x00E73211;

    /// <summary>Texture Filtering - Anisotropic filter optimization (PS_TEXFILTER_BILINEAR_IN_ANISO_ID): 0 = Off, 1 = On.</summary>
    public const uint TexFilterBilinearInAnisoId = 0x0084CD70;

    /// <summary>Backward-compatible alias for <see cref="TexFilterBilinearInAnisoId"/>.</summary>
    public const uint TexFilterTrilinearOptId = TexFilterBilinearInAnisoId;

    /// <summary>Texture Filtering - Trilinear optimization (PS_TEXFILTER_DISABLE_TRILIN_SLOPE_ID): inverted (0 = On, 1 = Off).</summary>
    public const uint TexFilterDisableTrilinSlopeId = 0x002ECAF2;

    /// <summary>Texture Filtering - Negative LOD bias (PS_TEXFILTER_NO_NEG_LODBIAS_ID): 0 = Allow, 1 = Clamp.</summary>
    public const uint TexFilterNoNegLodBiasId = 0x0019BB68;

    /// <summary>Threaded Optimization (OGL_THREAD_CONTROL_ID): 0 = Auto, 1 = Enable, 2 = Disable.</summary>
    public const uint OglThreadControlId = 0x20C1221E;

    /// <summary>Low Latency Mode / Maximum pre-rendered frames (PRERENDERLIMIT_ID): 0 = App, 1 = On (1 frame).</summary>
    public const uint PreRenderLimitId = 0x007BA09E;

    /// <summary>CUDA - Force P2 State (0x50166C5E): 0 = Off (keep P0 clocks), 1 = On (default).</summary>
    public const uint CudaForceP2StateId = 0x50166C5E;

    /// <summary>Resizable BAR per-game enable (0x000F00BA): 0 = Disabled, 1 = Enabled.</summary>
    public const uint ReBarEnableId = 0x000F00BA;

    /// <summary>Resizable BAR per-game options (0x000F00BB): 0 = Default, 1 = Enabled.</summary>
    public const uint ReBarOptionsId = 0x000F00BB;

    /// <summary>Resizable BAR per-game size limit (0x000F00FF): 0x40000000 = 1 GB.</summary>
    public const uint ReBarSizeLimitId = 0x000F00FF;
    public const uint ReBarSizeLimit1Gb = 0x40000000;
}
