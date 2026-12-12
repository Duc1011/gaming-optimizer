using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.Tests;

public sealed class BoostLifecycleTests
{
    [Test]
    public void DisablingIndividualBoostOptions_RestoresOriginalSettingsWithoutStoppingService()
    {
        var processes = CreateProcesses();
        using var boost = new GamingBoostService(new FakeNative(), NullLogSink.Instance, processes) { EnableProcessBoost = true };
        var now = DateTime.UtcNow;
        boost.Start();
        SampleBusyBrowser(boost, processes, now);
        Assert.Equal(ProcessBoostRules.BelowNormalPriorityClass, processes.Priorities[20]);
        Assert.Equal<bool?>(true, processes.EcoQos[20]);

        boost.EnableProcessBoost = false;
        boost.CheckOnce(now.AddSeconds(4));
        Assert.Equal(ProcessBoostRules.NormalPriorityClass, processes.Priorities[10]);
        Assert.Equal<bool?>(true, processes.EcoQos[10], "restore the original explicit setting");
        Assert.Equal(ProcessBoostRules.BelowNormalPriorityClass, processes.Priorities[20], "background switch is independent");

        boost.EnableBackgroundThrottle = false;
        boost.CheckOnce(now.AddSeconds(5));
        Assert.Equal(ProcessBoostRules.NormalPriorityClass, processes.Priorities[20]);
        Assert.Equal<bool?>(null, processes.EcoQos[20], "restore the original Windows-managed QoS");
        Assert.True(boost.IsActive);
        Assert.True(boost.BoostedGamePid is null);
    }

    [Test]
    public void Stop_PreservesExternalChangesAndDoesNotRestoreSettingsIntoReusedPid()
    {
        var processes = CreateProcesses();
        using var boost = new GamingBoostService(new FakeNative(), NullLogSink.Instance, processes) { EnableProcessBoost = true };
        boost.Start();
        SampleBusyBrowser(boost, processes, DateTime.UtcNow);

        // A replacement process inherited the PID with fresh settings; an external tool changed the game's priority.
        processes.Identities[20] = 200;
        processes.Priorities[20] = ProcessBoostRules.BelowNormalPriorityClass;
        processes.Priorities[10] = ProcessBoostRules.BelowNormalPriorityClass;
        boost.Stop();
        Assert.Equal(ProcessBoostRules.BelowNormalPriorityClass, processes.Priorities[20]);
        Assert.Equal<bool?>(true, processes.EcoQos[20]);
        Assert.Equal(ProcessBoostRules.BelowNormalPriorityClass, processes.Priorities[10]);
        Assert.Equal<bool?>(true, processes.EcoQos[10]);
    }

    [Test]
    public void BackgroundThrottling_RequiresMeasuredCpuAndFreshProcessIdentity()
    {
        var processes = CreateProcesses();
        processes.Running.Add(new BackgroundCpuSample(21, "msedge", Identity: 21, CpuTicks: 0));
        using var boost = new GamingBoostService(new FakeNative(), NullLogSink.Instance, processes);
        var now = DateTime.UtcNow;
        boost.Start();
        boost.CheckOnce(now);
        Assert.Equal(0, boost.ThrottledHogCount, "the first sample establishes a baseline");

        processes.Identities[20] = 200;
        processes.Running[0] = processes.Running[0] with { Identity = 200, CpuTicks = TimeSpan.FromSeconds(15).Ticks };
        boost.CheckOnce(now.AddSeconds(3));
        Assert.Equal(0, boost.ThrottledHogCount, "a reused PID and an idle browser are both skipped");

        processes.Running[0] = processes.Running[0] with { CpuTicks = TimeSpan.FromSeconds(16).Ticks };
        boost.CheckOnce(now.AddSeconds(6));
        Assert.Equal(1, boost.ThrottledHogCount);
        Assert.Equal(ProcessBoostRules.BelowNormalPriorityClass, processes.Priorities[20]);
        Assert.False(processes.Priorities.ContainsKey(21));

        processes.Foreground = new ForegroundProcessInfo(90, "notepad", null, false, 100);
        boost.CheckOnce(now.AddSeconds(9));
        Assert.Equal(ProcessBoostRules.NormalPriorityClass, processes.Priorities[20]);
        Assert.Equal<string?>(null, boost.ForegroundGameName);
    }

    private static void SampleBusyBrowser(GamingBoostService boost, FakeProcessBoost processes, DateTime now)
    {
        boost.CheckOnce(now);
        processes.Running[0] = processes.Running[0] with { CpuTicks = TimeSpan.FromSeconds(1).Ticks };
        boost.CheckOnce(now.AddSeconds(3));
    }

    private static FakeProcessBoost CreateProcesses()
    {
        var processes = new FakeProcessBoost { Foreground = new ForegroundProcessInfo(10, "wwm", null, false, 2048) };
        processes.Running.Add(new BackgroundCpuSample(20, "chrome", Identity: 20, CpuTicks: 0));
        processes.EcoQos[10] = true;
        return processes;
    }
}
