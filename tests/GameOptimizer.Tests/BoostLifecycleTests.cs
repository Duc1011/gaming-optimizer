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
        Assert.Equal(ProcessBoostRules.BelowNormalPriorityClass, processes.Priorities[20], "grace period keeps boost active during brief alt-tab");
        Assert.Equal("wwm", boost.ForegroundGameName);

        // Once the 8-second FocusLossGracePeriod expires, background hogs are restored and focus clears.
        boost.CheckOnce(now.AddSeconds(18));
        Assert.Equal(ProcessBoostRules.NormalPriorityClass, processes.Priorities[20]);
        Assert.Equal<string?>(null, boost.ForegroundGameName);
    }

    [Test]
    public void CpuSetPinning_PinsGameToPrimaryAndHogToSecondary_AndClearsOnStop()
    {
        var processes = CreateProcesses();
        processes.CpuSetTopology = new CpuSetTopology(
            PrimaryGameCpuSetIds: new uint[] { 0x100, 0x101, 0x102, 0x103 },
            SecondaryBackgroundCpuSetIds: new uint[] { 0x110, 0x111 },
            Description: "Intel Hybrid 8P+8E");

        using var boost = new GamingBoostService(new FakeNative(), NullLogSink.Instance, processes)
        {
            EnableProcessBoost = true,
            EnableCpuSetPinning = true,
            EnableBackgroundThrottle = true,
        };
        var now = DateTime.UtcNow;
        boost.Start();
        SampleBusyBrowser(boost, processes, now);

        Assert.True(boost.IsGameCpuSetPinned, "game should be pinned to P-Core CPU Sets");
        Assert.Equal("256,257,258,259", string.Join(",", processes.DefaultCpuSets[10]!));
        Assert.Equal("272,273", string.Join(",", processes.DefaultCpuSets[20]!));

        boost.Stop();
        Assert.False(boost.IsGameCpuSetPinned);
        Assert.True(processes.DefaultCpuSets[10] is null, "game CPU Sets cleared on Stop");
        Assert.True(processes.DefaultCpuSets[20] is null, "hog CPU Sets cleared on Stop");
    }

    [Test]
    public void IoAndPagePriority_DemotesBusyHogsAndRestoresGameAndHogs()
    {
        var processes = CreateProcesses();
        // Simulate game starting with low I/O & page priority and hog at normal.
        processes.IoPriorities[10] = ProcessBoostRules.IoPriorityVeryLow;
        processes.PagePriorities[10] = ProcessBoostRules.PagePriorityVeryLow;
        processes.IoPriorities[20] = ProcessBoostRules.IoPriorityNormal;
        processes.PagePriorities[20] = ProcessBoostRules.PagePriorityNormal;

        using var boost = new GamingBoostService(new FakeNative(), NullLogSink.Instance, processes)
        {
            EnableProcessBoost = true,
            EnableBackgroundThrottle = true,
        };
        var now = DateTime.UtcNow;
        boost.Start();
        SampleBusyBrowser(boost, processes, now);

        Assert.Equal(ProcessBoostRules.IoPriorityNormal, processes.IoPriorities[10], "foreground game I/O raised to Normal");
        Assert.Equal(ProcessBoostRules.PagePriorityNormal, processes.PagePriorities[10], "foreground game Page priority raised to Normal");
        Assert.Equal(ProcessBoostRules.IoPriorityVeryLow, processes.IoPriorities[20], "busy hog I/O demoted to VeryLow");
        Assert.Equal(ProcessBoostRules.PagePriorityVeryLow, processes.PagePriorities[20], "busy hog Page priority demoted to VeryLow");

        boost.Stop();
        Assert.Equal(ProcessBoostRules.IoPriorityVeryLow, processes.IoPriorities[10], "game I/O restored");
        Assert.Equal(ProcessBoostRules.PagePriorityVeryLow, processes.PagePriorities[10], "game Page priority restored");
        Assert.Equal(ProcessBoostRules.IoPriorityNormal, processes.IoPriorities[20], "hog I/O restored");
        Assert.Equal(ProcessBoostRules.PagePriorityNormal, processes.PagePriorities[20], "hog Page priority restored");
    }

    [Test]
    public void OptInTimerResolution_HoldsHalfMsOnAc_ReleasesOnBatteryAndStop()
    {
        var native = new FakeNative { CurrentPowerSource = PowerSource.Ac };
        using var boost = new GamingBoostService(native, NullLogSink.Instance)
        {
            EnableTimerResolution = false,
        };

        var now = DateTime.UtcNow;
        boost.Start();
        Assert.False(boost.IsTimerHeld, "disabled initially");

        // Toggling EnableTimerResolution while Boost is active must sync immediately without waiting for CheckOnce.
        boost.EnableTimerResolution = true;
        Assert.True(boost.IsTimerHeld, "immediate sync acquires 0.5 ms timer on AC");
        Assert.True(native.TimerHeld);

        // Switching to battery must immediately release the timer on next check.
        native.CurrentPowerSource = PowerSource.Battery;
        boost.CheckOnce(now.AddSeconds(3));
        Assert.False(boost.IsTimerHeld, "battery releases timer");
        Assert.False(native.TimerHeld);

        // Plugging AC back in re-acquires timer; toggling off while active immediately releases it.
        native.CurrentPowerSource = PowerSource.Ac;
        boost.CheckOnce(now.AddSeconds(6));
        Assert.True(boost.IsTimerHeld, "AC re-acquires timer");

        boost.EnableTimerResolution = false;
        Assert.False(boost.IsTimerHeld, "immediate sync releases timer when toggled off");
        Assert.False(native.TimerHeld);

        boost.EnableTimerResolution = true;
        Assert.True(boost.IsTimerHeld);
        boost.Stop();
        Assert.False(boost.IsTimerHeld, "Stop releases timer");
        Assert.False(native.TimerHeld);
    }

    [Test]
    public void OptInAutoStandbyPurge_HonorsThresholdAnd30SecondCooldown()
    {
        var native = new FakeNative { Memory = new MemoryStatus(16384, 3000, FreeMb: 512, StandbyMb: 2500) };
        var processes = CreateProcesses();
        processes.Foreground = new ForegroundProcessInfo(90, "notepad", null, false, 100);
        using var boost = new GamingBoostService(native, NullLogSink.Instance, processes)
        {
            EnableAutoStandbyPurge = true,
        };
        var now = DateTime.UtcNow;
        boost.Start();

        // Idle desktop (no active foreground game) -> must NOT purge even if FreeMb < 1024.
        boost.CheckOnce(now);
        Assert.Equal(0, native.Purges, "never purge Standby when no game is active");
        Assert.Equal(0, boost.PurgeCount);

        // Switch to an active game, but with plenty of free RAM (>= 1024 MB) -> must NOT purge.
        processes.Foreground = new ForegroundProcessInfo(10, "wwm", null, false, 2048);
        native.Memory = new MemoryStatus(16384, 5000, FreeMb: 2048, StandbyMb: 3000);
        boost.CheckOnce(now.AddSeconds(3));
        Assert.Equal(0, native.Purges);
        Assert.Equal(0, boost.PurgeCount);

        // Active game + FreeMb < 1024 && StandbyMb >= 1024 -> purges once.
        native.Memory = new MemoryStatus(16384, 3000, FreeMb: 512, StandbyMb: 2500);
        boost.CheckOnce(now.AddSeconds(6));
        Assert.Equal(1, native.Purges);
        Assert.Equal(1, boost.PurgeCount);

        // Still inside 30s cooldown -> skipped even if memory drops again.
        native.Memory = new MemoryStatus(16384, 3000, FreeMb: 400, StandbyMb: 2000);
        boost.CheckOnce(now.AddSeconds(20));
        Assert.Equal(1, native.Purges, "cooldown prevents rapid purges");

        // Past 30s cooldown -> purges again.
        boost.CheckOnce(now.AddSeconds(38));
        Assert.Equal(2, native.Purges);
        Assert.Equal(2, boost.PurgeCount);
    }

    [Test]
    public void OptInServicePause_StopsWSearchDuringGame_AndResumesOnGraceExpiryAndStop()
    {
        var processes = CreateProcesses();
        var services = new FakeServiceController().Seed("WSearch", GameOptimizer.Core.Contracts.WindowsServiceStartType.Automatic, running: true);
        using var boost = new GamingBoostService(new FakeNative(), NullLogSink.Instance, processes, services)
        {
            EnableServicePause = true,
        };
        var now = DateTime.UtcNow;
        boost.Start();

        boost.CheckOnce(now);
        Assert.True(boost.IsSearchServicePaused, "WSearch paused during active game");
        Assert.False(services.IsRunning("WSearch"));

        // Alt-tab for 3s (within 8s grace): WSearch stays paused.
        processes.Foreground = new ForegroundProcessInfo(90, "notepad", null, false, 100);
        boost.CheckOnce(now.AddSeconds(3));
        Assert.True(boost.IsSearchServicePaused, "grace period keeps WSearch paused briefly");

        // Past 8s grace: WSearch resumes automatically.
        boost.CheckOnce(now.AddSeconds(12));
        Assert.False(boost.IsSearchServicePaused, "WSearch resumed after grace period");
        Assert.True(services.IsRunning("WSearch"));

        // Return to game, pause again, then Stop() must also resume WSearch.
        processes.Foreground = new ForegroundProcessInfo(10, "wwm", null, false, 2048);
        boost.CheckOnce(now.AddSeconds(15));
        Assert.True(boost.IsSearchServicePaused);
        boost.Stop();
        Assert.False(boost.IsSearchServicePaused);
        Assert.True(services.IsRunning("WSearch"), "Stop resumes WSearch");
    }

    [Test]
    public void ExpandedBackgroundHogs_IncludesDiscordAndShapr3d()
    {
        Assert.True(ProcessBoostRules.IsBackgroundHog("discord"), "discord recognized as background hog");
        Assert.True(ProcessBoostRules.IsBackgroundHog("shapr3d"), "shapr3d recognized as background hog");
        Assert.True(ProcessBoostRules.IsBackgroundHog("Shapr3D.exe"), "case/extension normalized");
        Assert.False(ProcessBoostRules.IsBackgroundHog("vgc"), "anti-cheat never treated as hog");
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
