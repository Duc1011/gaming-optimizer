using System.Runtime.Versioning;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Platform;
using GameOptimizer.Core.Safety;
using GameOptimizer.Diagnostics;
using GameOptimizer.Hardware;

namespace GameOptimizer.Core.Engine;

/// <summary>Everything the UI needs, wired with the real Windows implementations.</summary>
public sealed class AppServices : IDisposable
{
    public required SystemServices System { get; init; }

    public required IReadOnlyList<ITweak> Catalog { get; init; }

    public required TweakOrchestrator Orchestrator { get; init; }

    public required IHardwareDetector Hardware { get; init; }

    public required IDiagnosticService Diagnostics { get; init; }

    public required GamingBoostService Boost { get; init; }

    /// <summary>Starts/stops the user's MSI Afterburner + RTSS in-game overlay.</summary>
    public required IAfterburnerController Afterburner { get; init; }

    /// <summary>"Khởi động cùng Windows" logon task (off unless the user turns it on).</summary>
    public required AutoStartTask AutoStart { get; init; }

    public required ILogSink Log { get; init; }

    public required string DataDirectory { get; init; }

    public required string LogDirectory { get; init; }

    /// <summary>Persistent user settings / run history (%ProgramData%\GameOptimizer\state.json).</summary>
    public required IAppStateStore StateStore { get; init; }

    /// <summary>Real-time CPU &amp; GPU thermal throttling monitor.</summary>
    public required ThermalMonitorService ThermalMonitor { get; init; }

    internal IDisposable? ExtraDisposable { get; init; }

    public void Dispose()
    {
        ThermalMonitor.Dispose();
        Boost.Dispose();
        ExtraDisposable?.Dispose();
    }
}

[SupportedOSPlatform("windows")]
public static class ServiceFactory
{
    /// <summary>%ProgramData%\GameOptimizer (backups + logs survive moving the single-file exe).</summary>
    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GameOptimizer");

    public static AppServices CreateWindows(ILogSink uiSink)
    {
        var dataDir = DataDirectory;
        var logDir = Path.Combine(dataDir, "logs");
        var fileLog = new FileLogSink(logDir);
        var log = new CompositeLogSink(fileLog, uiSink);

        var runner = new ProcessRunner();
        var registry = new WindowsRegistryAccess();
        var native = new WindowsNativeSystem();
        var nvApi = new NvApiDrsService();
        var processBoost = new WindowsProcessBoostService();
        var machinePolicy = new WindowsMachinePolicyService(runner);
        var serviceController = new WindowsServiceController();
        var scheduledTasks = new WindowsScheduledTaskService(runner);
        var lsaPrivileges = new WindowsLsaPrivilegeService();
        var systemCommands = new WindowsSystemCommandService(runner);
        var services = new SystemServices(
            registry,
            new WindowsPowerService(),
            new WindowsNetworkService(runner),
            native,
            isReadOnly: false,
            nvApi: nvApi,
            machinePolicy: machinePolicy,
            serviceController: serviceController,
            scheduledTasks: scheduledTasks,
            lsaPrivileges: lsaPrivileges,
            systemCommands: systemCommands);

        var catalog = TweakCatalog.CreateDefault();
        var backup = new JsonBackupStore(Path.Combine(dataDir, "backups"));
        var orchestrator = new TweakOrchestrator(catalog, services, backup, log, new RestorePointService(runner, registry));
        var afterburner = new WindowsAfterburnerController();
        var boost = new GamingBoostService(native, log, processBoost, serviceController, afterburner);
        var thermal = new ThermalMonitorService(native, log);

        return new AppServices
        {
            System = services,
            Catalog = catalog,
            Orchestrator = orchestrator,
            Hardware = new WindowsHardwareDetector(registry, native, log),
            Diagnostics = new DiagnosticService(services, log, boost),
            Boost = boost,
            Afterburner = afterburner,
            AutoStart = new AutoStartTask(runner, dataDir),
            Log = log,
            DataDirectory = dataDir,
            LogDirectory = logDir,
            StateStore = new JsonAppStateStore(Path.Combine(dataDir, "state.json")),
            ThermalMonitor = thermal,
            ExtraDisposable = nvApi,
        };
    }
}
