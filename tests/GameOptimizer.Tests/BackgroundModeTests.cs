using System.Text;
using System.Xml.Linq;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.Tests;

/// <summary>Chạy ngầm dưới khay + "Khởi động cùng Windows" (Task Scheduler logon task, off by default).</summary>
public sealed class BackgroundModeTests
{
    private const string Exe = @"C:\Program Files\1-Click Gaming Optimizer\GameOptimizer.exe";
    private const string User = @"LAPTOP-DUC\duc";

    private sealed class FakeSchtasks : ICommandRunner
    {
        public readonly List<string[]> Calls = new();
        public string? RegisteredXml;
        public string? LastXmlFileContent;
        public bool FailCreate;

        public CommandResult Run(string executable, IEnumerable<string> arguments, TimeSpan timeout)
        {
            var args = arguments.ToArray();
            Calls.Add(args);
            switch (args[0])
            {
                case "/Query":
                    return RegisteredXml is null
                        ? new CommandResult(1, string.Empty, "ERROR: The system cannot find the file specified.", false)
                        : new CommandResult(0, RegisteredXml, string.Empty, false);
                case "/Create":
                    var xmlPath = args[Array.IndexOf(args, "/XML") + 1];
                    LastXmlFileContent = File.ReadAllText(xmlPath, Encoding.Unicode);
                    if (FailCreate)
                    {
                        return new CommandResult(1, string.Empty, "ERROR: Access is denied.", false);
                    }

                    RegisteredXml = LastXmlFileContent;
                    return new CommandResult(0, "SUCCESS", string.Empty, false);
                case "/Delete":
                    RegisteredXml = null;
                    return new CommandResult(0, "SUCCESS", string.Empty, false);
                default:
                    return new CommandResult(1, string.Empty, "unexpected", false);
            }
        }
    }

    private static (AutoStartTask Task, FakeSchtasks Runner, string Dir) Make()
    {
        var dir = Path.Combine(Path.GetTempPath(), "go-autostart-" + Guid.NewGuid().ToString("N"));
        var runner = new FakeSchtasks();
        return (new AutoStartTask(runner, dir, "schtasks.exe"), runner, dir);
    }

    private static XElement Settings(XDocument doc, string name)
    {
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        return doc.Root!.Element(ns + "Settings")!.Element(ns + name)!;
    }

    [Test]
    public void TaskXml_StartsElevatedAtLogon_InTray_AndRunsOnBatteryAtNormalPriority()
    {
        var doc = XDocument.Parse(AutoStartTask.BuildXml(Exe, User));
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var root = doc.Root!;

        var trigger = root.Element(ns + "Triggers")!.Element(ns + "LogonTrigger")!;
        Assert.Equal(User, trigger.Element(ns + "UserId")!.Value, "only this user's logon");
        Assert.Equal(AutoStartTask.LogonDelay, trigger.Element(ns + "Delay")!.Value, "short delay after logon");

        var principal = root.Element(ns + "Principals")!.Element(ns + "Principal")!;
        Assert.Equal("HighestAvailable", principal.Element(ns + "RunLevel")!.Value, "admin without a UAC prompt");
        Assert.Equal("InteractiveToken", principal.Element(ns + "LogonType")!.Value, "runs on the user's desktop (tray icon)");

        var exec = root.Element(ns + "Actions")!.Element(ns + "Exec")!;
        Assert.Equal(Exe, exec.Element(ns + "Command")!.Value);
        Assert.Equal(AutoStartTask.TrayArgument, exec.Element(ns + "Arguments")!.Value, "starts hidden in the tray");

        Assert.Equal("false", Settings(doc, "DisallowStartIfOnBatteries").Value, "laptop on battery must still start");
        Assert.Equal("false", Settings(doc, "StopIfGoingOnBatteries").Value, "unplugging must not kill the app");
        Assert.Equal("PT0S", Settings(doc, "ExecutionTimeLimit").Value, "no 3-day kill limit");
        Assert.Equal("5", Settings(doc, "Priority").Value, "normal process priority (default 7 = below normal)");
        Assert.Equal("IgnoreNew", Settings(doc, "MultipleInstancesPolicy").Value);
    }

    [Test]
    public void TaskXml_EscapesPathsAndParsesBack()
    {
        const string odd = @"C:\Games & Tools\<Opt>\GameOptimizer.exe";
        var xml = AutoStartTask.BuildXml(odd, User);
        Assert.True(XDocument.Parse(xml).Root is not null, "still valid XML");
        Assert.Equal(odd, AutoStartTask.ParseCommand(xml), "round-trips");
        Assert.Equal(Exe, AutoStartTask.ParseCommand($"<Exec><Command>\"{Exe}\"</Command></Exec>"), "quoted command");
        Assert.True(AutoStartTask.ParseCommand("<Task />") is null, "no command");
    }

    [Test]
    public void TrayLaunch_DetectedOnlyFromTheFlag()
    {
        Assert.True(AutoStartTask.IsTrayLaunch(new[] { "--TRAY" }), "case-insensitive");
        Assert.False(AutoStartTask.IsTrayLaunch(Array.Empty<string>()), "normal launch opens the window");
        Assert.False(AutoStartTask.IsTrayLaunch(new[] { "--trayx" }), "exact flag only");
    }

    [Test]
    public void RegisterQueryUnregister_RoundTrip_AndTempFileRemoved()
    {
        var (task, runner, dir) = Make();
        try
        {
            Assert.True(task.RegisteredCommand() is null, "off by default");
            Assert.True(task.Register(Exe, User, out var error), error);
            Assert.True(runner.LastXmlFileContent!.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-16\"?>"), "UTF-16 file for schtasks /XML");
            Assert.Equal(Exe, task.RegisteredCommand());
            Assert.Equal(0, Directory.EnumerateFiles(dir, "autostart-task-*.xml").Count(), "temp XML deleted");

            Assert.True(task.Unregister(out error), error);
            Assert.True(task.RegisteredCommand() is null, "switch off leaves nothing behind");
            Assert.True(task.Unregister(out _), "unregister when absent is a no-op success");
            Assert.Equal(1, runner.Calls.Count(c => c[0] == "/Delete"), "no delete call when already absent");
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Test]
    public void FailedCreate_ReportsError_AndRegistersNothing()
    {
        var (task, runner, dir) = Make();
        try
        {
            runner.FailCreate = true;
            Assert.False(task.Register(Exe, User, out var error), "create failed");
            Assert.True(error.Contains("Access is denied"), "schtasks error surfaced: " + error);
            Assert.True(task.RegisteredCommand() is null, "nothing registered");
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Test]
    public void RepairIfMoved_RePointsOnlyWhenTheExeMoved()
    {
        var (task, runner, dir) = Make();
        try
        {
            Assert.False(task.RepairIfMoved(null, Exe, User, out _), "not registered → never creates one by itself");
            Assert.Equal(0, runner.Calls.Count(c => c[0] == "/Create"));

            task.Register(@"D:\old\GameOptimizer.exe", User, out _);
            Assert.False(task.RepairIfMoved(@"d:\OLD\gameoptimizer.exe", @"D:\old\GameOptimizer.exe", User, out _), "same path, other case");

            var installedCopy = Path.Combine(dir, "GameOptimizer.exe");
            File.WriteAllText(installedCopy, string.Empty);
            Assert.False(task.RepairIfMoved(installedCopy, Exe, User, out _), "leave a working installed copy selected");

            Assert.True(task.RepairIfMoved(task.RegisteredCommand(), Exe, User, out var error), error);
            Assert.Equal(Exe, task.RegisteredCommand(), "re-pointed at the installed copy");
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Test]
    public void State_CloseToTrayOnByDefault_StartWithWindowsNotStored()
    {
        var fresh = new AppState();
        Assert.True(fresh.CloseToTray, "X hides to tray by default");
        Assert.False(fresh.TrayHintShown);
        Assert.True(typeof(AppState).GetProperty("StartWithWindows") is null,
            "autostart's source of truth is the task itself, never a flag that can drift");

        var old = System.Text.Json.JsonSerializer.Deserialize<AppState>("{\"SchemaVersion\":1,\"AutoStartGamingBoost\":true}")!;
        Assert.True(old.CloseToTray, "existing state.json without the field → default on");
    }
}
