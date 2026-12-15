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
    public void ExpandedBackgroundHogs_VoiceAppsAndNvBroadcastRules()
    {
        Assert.True(ProcessBoostRules.IsBackgroundHog("shapr3d"), "shapr3d recognized as background hog");
        Assert.True(ProcessBoostRules.IsBackgroundHog("Shapr3D.exe"), "case/extension normalized");
        Assert.False(ProcessBoostRules.IsBackgroundHog("vgc"), "anti-cheat never treated as hog");

        // M4: nvbroadcast must NOT be throttled (neither hog nor voice app).
        Assert.False(ProcessBoostRules.IsBackgroundHog("nvbroadcast"), "nvbroadcast excluded from hogs");
        Assert.False(ProcessBoostRules.IsVoiceApp("nvbroadcast"), "nvbroadcast excluded from voice apps");
        Assert.False(ProcessBoostRules.IsThrottleCandidate("nvbroadcast"), "nvbroadcast never throttled");

        // M4: discord, telegram, slack are VoiceApps (not full hogs).
        foreach (var voice in new[] { "discord", "telegram", "slack" })
        {
            Assert.False(ProcessBoostRules.IsBackgroundHog(voice), $"{voice} not in full hogs");
            Assert.True(ProcessBoostRules.IsVoiceApp(voice), $"{voice} in VoiceApps");
            Assert.True(ProcessBoostRules.IsThrottleCandidate(voice), $"{voice} eligible for light priority-only throttle");
        }
    }

    [Test]
    public void VoiceApps_ReceiveOnlyBelowNormalPriority_NeverEcoQosIoOrPage_AndRestoreCleanly()
    {
        var processes = new FakeProcessBoost
        {
            Foreground = new ForegroundProcessInfo(10, "wwm", null, false, 2048),
            CpuSetTopology = new CpuSetTopology(new uint[] { 0x100, 0x101 }, new uint[] { 0x110 }, "Hybrid"),
        };
        processes.Running.Add(new BackgroundCpuSample(30, "discord", Identity: 30, CpuTicks: 0));
        processes.Running.Add(new BackgroundCpuSample(31, "nvbroadcast", Identity: 31, CpuTicks: 0));
        processes.IoPriorities[30] = ProcessBoostRules.IoPriorityNormal;
        processes.PagePriorities[30] = ProcessBoostRules.PagePriorityNormal;

        using var boost = new GamingBoostService(new FakeNative(), NullLogSink.Instance, processes)
        {
            EnableBackgroundThrottle = true,
            EnableCpuSetPinning = true,
        };
        var now = DateTime.UtcNow;
        boost.Start();
        boost.CheckOnce(now);

        processes.Running[0] = processes.Running[0] with { CpuTicks = TimeSpan.FromSeconds(2).Ticks };
        processes.Running[1] = processes.Running[1] with { CpuTicks = TimeSpan.FromSeconds(2).Ticks };
        boost.CheckOnce(now.AddSeconds(3));

        // Discord gets ONLY BELOW_NORMAL — never EcoQoS, never I/O VeryLow, never Page VeryLow, never E-Core pin.
        Assert.Equal(ProcessBoostRules.BelowNormalPriorityClass, processes.Priorities[30], "discord priority lowered to BelowNormal");
        Assert.Equal<bool?>(null, processes.EcoQos.GetValueOrDefault(30), "discord EcoQoS untouched");
        Assert.Equal(ProcessBoostRules.IoPriorityNormal, processes.IoPriorities[30], "discord I/O priority untouched");
        Assert.Equal(ProcessBoostRules.PagePriorityNormal, processes.PagePriorities[30], "discord Page priority untouched");
        Assert.False(processes.DefaultCpuSets.ContainsKey(30), "discord CPU Sets untouched");

        // nvbroadcast is completely untouched.
        Assert.False(processes.Priorities.ContainsKey(31), "nvbroadcast untouched");

        // Restore on Stop.
        boost.Stop();
        Assert.Equal(ProcessBoostRules.NormalPriorityClass, processes.Priorities[30], "discord priority restored on Stop");
    }

    [Test]
    public void WSearchStopFailure_DoesNotRetryEveryTick_AndAppStatePersistsFlag()
    {
        var processes = CreateProcesses();
        var services = new FakeServiceController { FailStop = true }
            .Seed("WSearch", GameOptimizer.Core.Contracts.WindowsServiceStartType.Automatic, running: true);
        using var boost = new GamingBoostService(new FakeNative(), NullLogSink.Instance, processes, services)
        {
            EnableServicePause = true,
        };

        var now = DateTime.UtcNow;
        boost.Start();
        boost.CheckOnce(now);
        boost.CheckOnce(now.AddSeconds(3));
        boost.CheckOnce(now.AddSeconds(6));
        Assert.Equal(1, services.StopCalls, "failed WSearch stop must not retry every 3s in the same session");
        Assert.False(boost.IsSearchServicePaused);

        // AppState.WSearchPausedByApp round-trips via JSON.
        var dir = Path.Combine(Path.GetTempPath(), "GoWSearchTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonAppStateStore(Path.Combine(dir, "state.json"));
            store.Save(new AppState { WSearchPausedByApp = true });
            var reloaded = store.Load();
            Assert.True(reloaded.WSearchPausedByApp, "WSearchPausedByApp survives JSON round-trip");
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
    public void AfterburnerAutoProfile_AppliesOnGameEnter_RestoresOnGraceExpiryAndStop_AndRoundTripsState()
    {
        var processes = CreateProcesses();
        var afterburner = new FakeAfterburnerController();
        using var boost = new GamingBoostService(new FakeNative(), NullLogSink.Instance, processes, afterburner: afterburner)
        {
            EnableAfterburnerAutoProfile = true,
            AfterburnerExePath = @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe",
            AfterburnerGameProfile = 2,
            AfterburnerIdleProfile = 1,
        };

        var now = DateTime.UtcNow;
        boost.Start();
        boost.CheckOnce(now);
        Assert.Equal(2, boost.ActiveAfterburnerProfile);
        Assert.Equal("2", string.Join(",", afterburner.AppliedProfiles));

        // Next poll stays on Profile 2 without re-invoking Afterburner.exe.
        boost.CheckOnce(now.AddSeconds(3));
        Assert.Equal("2", string.Join(",", afterburner.AppliedProfiles));

        // Brief alt-tab keeps game profile during 8s grace.
        processes.Foreground = new ForegroundProcessInfo(90, "notepad", null, false, 100);
        boost.CheckOnce(now.AddSeconds(5));
        Assert.Equal(2, boost.ActiveAfterburnerProfile);

        // Once grace expires, restores idle profile (1).
        boost.CheckOnce(now.AddSeconds(15));
        Assert.True(boost.ActiveAfterburnerProfile is null);
        Assert.Equal("2,1", string.Join(",", afterburner.AppliedProfiles));

        // Re-entering game applies Profile 2 again, and Stop() restores idle Profile 1.
        processes.Foreground = new ForegroundProcessInfo(10, "wwm", null, false, 2048);
        boost.CheckOnce(now.AddSeconds(18));
        Assert.Equal(2, boost.ActiveAfterburnerProfile);
        boost.Stop();
        Assert.True(boost.ActiveAfterburnerProfile is null);
        Assert.Equal("2,1,2,1", string.Join(",", afterburner.AppliedProfiles));

        // AfterburnerIdleProfile = 0 skips restoring when leaving game.
        afterburner.AppliedProfiles.Clear();
        boost.AfterburnerIdleProfile = 0;
        boost.Start();
        boost.CheckOnce(now.AddSeconds(21));
        Assert.Equal(2, boost.ActiveAfterburnerProfile);
        boost.Stop();
        Assert.Equal("2", string.Join(",", afterburner.AppliedProfiles));

        // AppState persists Afterburner Auto-Profile settings via JSON.
        var dir = Path.Combine(Path.GetTempPath(), "GoAbProfileTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonAppStateStore(Path.Combine(dir, "state.json"));
            store.Save(new AppState
            {
                EnableAfterburnerAutoProfile = true,
                AfterburnerGameProfile = 3,
                AfterburnerIdleProfile = 1,
            });
            var reloaded = store.Load();
            Assert.True(reloaded.EnableAfterburnerAutoProfile);
            Assert.Equal(3, reloaded.AfterburnerGameProfile);
            Assert.Equal(1, reloaded.AfterburnerIdleProfile);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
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
