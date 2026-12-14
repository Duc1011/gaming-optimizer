using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.Tests;

public static class Profiles
{
    public const string NicId = "{11111111-2222-3333-4444-555555555555}";
    public const string GpuPnp = @"PCI\VEN_10DE&DEV_2684&SUBSYS_00000000&REV_A1\4&1234ABCD&0&0008";
    public const string NicPnp = @"PCI\VEN_10EC&DEV_8125&SUBSYS_00000000&REV_05\01000000684CE00000";

    public static GpuInfo Rtx4070 => new("NVIDIA GeForce RTX 4070", GpuVendor.Nvidia, GpuPnp, "32.0.15.6094", false, VramMb: 12288);

    public static GpuInfo Rtx4060_8Gb => new("NVIDIA GeForce RTX 4060", GpuVendor.Nvidia, @"PCI\VEN_10DE&DEV_2882&SUBSYS_00000000&REV_A1\4&1234ABCD&0&0008", "32.0.15.6094", false, VramMb: 8192);

    public static GpuInfo Rtx3060Ti_8Gb => new("NVIDIA GeForce RTX 3060 Ti", GpuVendor.Nvidia, @"PCI\VEN_10DE&DEV_2486&SUBSYS_00000000&REV_A1\4&1234ABCD&0&0008", "32.0.15.6094", false, VramMb: 8192);

    public static GpuInfo Rx6700Xt => new("AMD Radeon RX 6700 XT", GpuVendor.Amd, @"PCI\VEN_1002&DEV_73DF&SUBSYS_00000000&REV_C1\4&1234ABCD&0&0008", "31.0", false, VramMb: 12288);

    public static GpuInfo Rx7800Xt => new("AMD Radeon RX 7800 XT", GpuVendor.Amd, @"PCI\VEN_1002&DEV_747E&SUBSYS_00000000&REV_C8\4&1234ABCD&0&0008", "32.0", false, VramMb: 16384);

    public static GpuInfo RadeonIgpu => new("AMD Radeon(TM) Graphics", GpuVendor.Amd, @"PCI\VEN_1002&DEV_1681", "31.0", true, VramMb: 512);

    public static NetworkAdapterInfo Ethernet => new(NicId, "Ethernet", "Realtek PCIe 2.5GbE", NicType.Ethernet, 12, 1000, "192.168.1.1", NicPnp);

    public static NetworkAdapterInfo Wifi => new(NicId, "Wi-Fi", "Intel Wi-Fi 6E AX211", NicType.Wifi, 12, 866, "192.168.1.1", null);

    public static HardwareProfile Desktop(
        GpuInfo? gpu = null,
        DiskMediaType disk = DiskMediaType.Nvme,
        NetworkAdapterInfo? nic = null,
        string cpu = "AMD Ryzen 7 7700X 8-Core Processor",
        bool hybrid = false,
        int build = 26100,
        bool? currentHagsEnabled = null) => new()
    {
        Cpu = new CpuInfo(cpu, cpu.Contains("Intel") ? CpuVendor.Intel : CpuVendor.Amd, 8, 16, hybrid,
            GameOptimizer.Hardware.HardwareRules.IsX3D(cpu), GameOptimizer.Hardware.HardwareRules.IsDualCcdX3D(cpu)),
        Gpus = new[] { gpu ?? Rtx4070 },
        RamTotalMb = 32768,
        Disks = new[] { new DiskInfo("Samsung 990 PRO", disk, true) },
        FormFactor = FormFactor.Desktop,
        PowerSource = PowerSource.Ac,
        Os = new OsInfo("Windows 11 Pro", "24H2", build),
        ActiveNetwork = nic ?? Ethernet,
        CurrentHagsEnabled = currentHagsEnabled,
    };

    /// <summary>Like the user's machine: Ryzen 7 6800H (not hybrid) + Radeon iGPU + RTX 3050 Laptop 4 GB.</summary>
    public static HardwareProfile RyzenLaptop(bool onBattery) => new()
    {
        Cpu = new CpuInfo("AMD Ryzen 7 6800H with Radeon Graphics", CpuVendor.Amd, 8, 16, false, false, false),
        Gpus = new[] { new GpuInfo("AMD Radeon(TM) Graphics", GpuVendor.Amd, @"PCI\VEN_1002&DEV_1681", "31", true), Rtx4070 },
        RamTotalMb = 15616,
        Disks = new[] { new DiskInfo("NVMe", DiskMediaType.Nvme, true) },
        FormFactor = FormFactor.Laptop,
        PowerSource = onBattery ? PowerSource.Battery : PowerSource.Ac,
        Os = new OsInfo("Windows 11 Home", "26H2", 26300),
        ActiveNetwork = Wifi,
    };

    public static HardwareProfile Laptop(bool onBattery, NetworkAdapterInfo? nic = null) => new()
    {
        Cpu = new CpuInfo("13th Gen Intel(R) Core(TM) i7-13700H", CpuVendor.Intel, 14, 20, true, false, false),
        Gpus = new[] { new GpuInfo("Intel(R) Iris(R) Xe Graphics", GpuVendor.Intel, @"PCI\VEN_8086&DEV_A7A0", "31", true), Rtx4070 },
        RamTotalMb = 16384,
        Disks = new[] { new DiskInfo("NVMe", DiskMediaType.Nvme, true) },
        FormFactor = FormFactor.Laptop,
        PowerSource = onBattery ? PowerSource.Battery : PowerSource.Ac,
        Os = new OsInfo("Windows 11 Home", "23H2", 22631),
        ActiveNetwork = nic ?? Wifi,
    };
}

/// <summary>A realistic fake machine: Windows defaults seeded into the fake registry.</summary>
public sealed class TestEnvironment : IDisposable
{
    public TestEnvironment(HardwareProfile? profile = null)
    {
        Profile = profile ?? Profiles.Desktop();
        Registry = new FakeRegistry();
        Power = new FakePower();
        Network = new FakeNetwork(Registry) { AutoTuning = "disabled", Rss = false };
        Native = new FakeNative();
        NvApi = new FakeNvApi();
        ServiceController = new FakeServiceController();
        ScheduledTasks = new FakeScheduledTaskService();
        LsaPrivileges = new FakeLsaPrivilegeService();
        SystemCommands = new FakeSystemCommandService();
        RestorePoint = new FakeRestorePoint();
        Log = new MemoryLogSink();

        WorkDir = Path.Combine(Path.GetTempPath(), "GoTestTemp_" + Guid.NewGuid().ToString("N"));
        BackupDir = Path.Combine(WorkDir, "backups");
        TempRoot = Path.Combine(WorkDir, "user-temp");
        ShaderRoot = Path.Combine(WorkDir, "shader-cache");
        Directory.CreateDirectory(TempRoot);
        Directory.CreateDirectory(ShaderRoot);

        SeedWindowsDefaults();
        Network.MapAdapter(Profile.ActiveNetwork?.IfIndex ?? 12, Profiles.NicId);

        MachinePolicy = new FakeMachinePolicy(Registry);
        Services = new SystemServices(
            Registry,
            Power,
            Network,
            Native,
            isReadOnly: false,
            nvApi: NvApi,
            machinePolicy: MachinePolicy,
            serviceController: ServiceController,
            scheduledTasks: ScheduledTasks,
            lsaPrivileges: LsaPrivileges,
            systemCommands: SystemCommands);
        Backup = new JsonBackupStore(BackupDir);
        Catalog = TweakCatalog.CreateDefault();
        Orchestrator = new TweakOrchestrator(Catalog, Services, Backup, Log, RestorePoint);
        Options = new TweakOptions
        {
            TempRootsOverride = new[] { TempRoot },
            ShaderRootsOverride = new[] { ShaderRoot },
            Dns = DnsProvider.Cloudflare,
            GameExecutablePaths = new List<string> { @"C:\Games\Valorant\VALORANT-Win64-Shipping.exe" },
        };
    }

    public HardwareProfile Profile { get; }

    public FakeRegistry Registry { get; }

    public FakePower Power { get; }

    public FakeNetwork Network { get; }

    public FakeNative Native { get; }

    public FakeNvApi NvApi { get; }

    public FakeMachinePolicy MachinePolicy { get; }

    public FakeServiceController ServiceController { get; }

    public FakeScheduledTaskService ScheduledTasks { get; }

    public FakeLsaPrivilegeService LsaPrivileges { get; }

    public FakeSystemCommandService SystemCommands { get; }

    public FakeRestorePoint RestorePoint { get; }

    public MemoryLogSink Log { get; }

    public SystemServices Services { get; }

    public JsonBackupStore Backup { get; }

    public IReadOnlyList<ITweak> Catalog { get; }

    public TweakOrchestrator Orchestrator { get; }

    public TweakOptions Options { get; }

    public string WorkDir { get; }

    public string BackupDir { get; }

    public string TempRoot { get; }

    public string ShaderRoot { get; }

    public IReadOnlyList<string> AllIds => Catalog.Select(t => t.Id).ToList();

    public RunReport Run(UserPreset preset, bool dryRun, IReadOnlyCollection<string>? custom = null)
    {
        var plan = Orchestrator.BuildPlan(Profile, preset, custom);
        return Orchestrator.Apply(Profile, preset, plan, new ApplyOptions { DryRun = dryRun, TweakOptions = Options });
    }

    public string CreateOldFile(string dir, string name, int ageHours = 48)
    {
        var path = Path.Combine(dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, new string('x', 2048));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-ageHours));
        return path;
    }

    private void SeedWindowsDefaults()
    {
        const RegHive lm = RegHive.LocalMachine;
        const RegHive cu = RegHive.CurrentUser;

        Registry.Seed(lm, RegistryPaths.PriorityControl, RegistryPaths.Win32PrioritySeparation, RegValue.DWord(0x18)); // "Background services"
        Registry.Seed(lm, RegistryPaths.MultimediaSystemProfile, RegistryPaths.SystemResponsiveness, RegValue.DWord(20));
        Registry.Seed(lm, RegistryPaths.MultimediaSystemProfile, RegistryPaths.NetworkThrottlingIndex, RegValue.DWord(10));
        Registry.Seed(lm, RegistryPaths.MmcssGamesTask, RegistryPaths.GpuPriority, RegValue.DWord(8));
        Registry.Seed(lm, RegistryPaths.MmcssGamesTask, RegistryPaths.Priority, RegValue.DWord(2));
        Registry.Seed(lm, RegistryPaths.MmcssGamesTask, RegistryPaths.SchedulingCategory, RegValue.Text("Medium"));
        Registry.Seed(lm, RegistryPaths.MmcssGamesTask, RegistryPaths.SfioPriority, RegValue.Text("Normal"));
        Registry.Seed(lm, RegistryPaths.GraphicsDrivers, RegistryPaths.HwSchMode, RegValue.DWord(1));
        Registry.SeedKey(lm, RegistryPaths.Dwm);
        Registry.SeedKey(lm, RegistryPaths.SessionManagerKernel);
        Registry.SeedKey(lm, @"SYSTEM\CurrentControlSet\Control\Power"); // PowerThrottling sub-key absent.
        Registry.Seed(lm, RegistryPaths.FileSystem, RegistryPaths.DisableDeleteNotification, RegValue.DWord(1));
        Registry.Seed(cu, RegistryPaths.GameConfigStore, RegistryPaths.GameDvrEnabled, RegValue.DWord(1));
        Registry.Seed(cu, RegistryPaths.GameDvrUser, RegistryPaths.AppCaptureEnabled, RegValue.DWord(1));
        Registry.SeedKey(cu, RegistryPaths.GameBar);
        Registry.Seed(cu, RegistryPaths.ThemesPersonalize, RegistryPaths.EnableTransparency, RegValue.DWord(1));
        Registry.Seed(cu, RegistryPaths.ControlPanelDesktopWindowMetrics, RegistryPaths.MinAnimate, RegValue.Text("1"));
        Registry.Seed(cu, RegistryPaths.DirectXUserGpuPreferences, RegistryPaths.DirectXUserGlobalSettings, RegValue.Text("VRROptimizeEnable=1;"));

        // Active NIC: TCP/IP interface key with DHCP DNS, driver class key with EEE on.
        Registry.Seed(lm, $@"{RegistryPaths.TcpipInterfaces}\{Profiles.NicId}", RegistryPaths.NameServer, RegValue.Text(string.Empty));
        Registry.Seed(lm, $@"{RegistryPaths.NetAdapterClass}\0000", RegistryPaths.NetCfgInstanceId, RegValue.Text("{99999999-0000-0000-0000-000000000000}"));
        Registry.Seed(lm, $@"{RegistryPaths.NetAdapterClass}\0001", RegistryPaths.NetCfgInstanceId, RegValue.Text(Profiles.NicId));
        Registry.Seed(lm, $@"{RegistryPaths.NetAdapterClass}\0001", NicPowerKeywords.Eee, RegValue.Text("1"));
        Registry.Seed(lm, $@"{RegistryPaths.NetAdapterClass}\0001", "EnableGreenEthernet", RegValue.Text("1"));

        // GPU declares MSI support (key exists) but it is off; NIC has no MSI key → must not be created.
        Registry.Seed(lm, $@"{RegistryPaths.EnumRoot}\{Profiles.GpuPnp}\{RegistryPaths.MsiPropertiesSubKey}", RegistryPaths.MsiSupported, RegValue.DWord(0));
        Registry.SeedKey(lm, $@"{RegistryPaths.EnumRoot}\{Profiles.NicPnp}\Device Parameters");

        // Windows telemetry/background services & scheduled tasks defaults.
        ServiceController
            .Seed("DiagTrack", WindowsServiceStartType.Automatic, running: true)
            .Seed("WerSvc", WindowsServiceStartType.Manual, running: false)
            .Seed("PcaSvc", WindowsServiceStartType.Automatic, running: true)
            .Seed("DusmSvc", WindowsServiceStartType.Automatic, running: true)
            .Seed("MapsBroker", WindowsServiceStartType.Automatic, running: false)
            .Seed("NvTelemetryContainer", WindowsServiceStartType.Automatic, running: true)
            .Seed("SysMain", WindowsServiceStartType.Automatic, running: true)
            .Seed("WSearch", WindowsServiceStartType.Automatic, running: true);

        foreach (var task in GameOptimizer.Tweaks.SystemOps.ScheduledTasksTweak.TargetTasks)
        {
            ScheduledTasks.Seed(task, enabled: true);
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(WorkDir, recursive: true);
        }
        catch
        {
            // best effort
        }
    }
}
