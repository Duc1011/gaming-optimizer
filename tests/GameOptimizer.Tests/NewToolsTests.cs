using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Platform;
using GameOptimizer.Core.Safety;
using GameOptimizer.Diagnostics;
using GameOptimizer.Tweaks.Cpu;

namespace GameOptimizer.Tests;

/// <summary>
/// Features added after the WinTuner comparison: "Laptop mát" (CPU boost off on AC), real CPU clock / NVIDIA telemetry,
/// power-setting drift detection, and the MSI Afterburner locator.
/// </summary>
public sealed class NewToolsTests
{
    private static TweakContext Ctx(TestEnvironment env, UserPreset preset = UserPreset.Custom) =>
        new(env.Profile, env.Services, preset, env.Options, env.Log);

    private static uint? BoostAc(TestEnvironment env, Guid scheme) =>
        env.Power.ReadAcValueIndex(scheme, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode);

    // ------------------------------------------------------------------ Laptop mát

    [Test]
    public void LaptopCool_OnlyLaptops_AndOnlyInCustom()
    {
        var tweak = new LaptopCoolTweak();
        Assert.False(tweak.IsSupported(Profiles.Desktop()).Supported, "desktop → not supported");
        Assert.True(tweak.IsSupported(Profiles.Laptop(onBattery: false)).Supported, "laptop → supported");
        Assert.Equal(PresetLevel.CustomOnly, tweak.MinPreset, "never part of Cân bằng / Esports");
    }

    [Test]
    public void LaptopCool_DisablesBoostOnAc_LeavesDcAlone_AndRestoresExactValue()
    {
        using var env = new TestEnvironment(Profiles.Laptop(onBattery: false));
        var scheme = env.Power.Active;
        env.Power.AcValues[(scheme, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode)] = 2; // Aggressive

        var tweak = new LaptopCoolTweak();
        var ctx = Ctx(env);
        var snap = tweak.CaptureSnapshot(ctx)!;
        Assert.Equal(TweakOutcome.Applied, tweak.Apply(ctx, false).Outcome);
        Assert.Equal(0u, BoostAc(env, scheme), "boost disabled on AC");
        Assert.True(tweak.Verify(ctx), "verified");

        tweak.Revert(ctx, snap);
        Assert.Equal(2u, BoostAc(env, scheme), "original Aggressive restored, not a guessed default");
    }

    [Test]
    public void LaptopCool_DryRun_WritesNothing()
    {
        using var env = new TestEnvironment(Profiles.Laptop(onBattery: false));
        var mutations = env.Power.Mutations;
        var res = new LaptopCoolTweak().Apply(new TweakContext(env.Profile, env.Services.AsReadOnly(), UserPreset.Custom, env.Options, env.Log), true);
        Assert.Equal(TweakOutcome.WouldApply, res.Outcome);
        Assert.Equal(mutations, env.Power.Mutations, "no power writes in dry-run");
    }

    [Test]
    public void LaptopCool_FullCustomRun_ThenRestore_PowerStateExactlyAsBefore()
    {
        using var env = new TestEnvironment(Profiles.Laptop(onBattery: false));
        env.Power.AcValues[(env.Power.Active, PowerGuids.SubProcessor, PowerGuids.ProcessorPerformanceBoostMode)] = 2;
        var before = string.Join("|", env.Power.AcValues.OrderBy(k => k.Key.ToString()).Select(k => $"{k.Key}={k.Value}")) + "|" + env.Power.Active;

        var report = env.Run(UserPreset.Custom, dryRun: false, custom: new[] { LaptopCoolTweak.TweakId });
        Assert.Equal(TweakOutcome.Applied, report.Results.Single(r => r.TweakId == LaptopCoolTweak.TweakId).Outcome);

        env.Orchestrator.Restore(env.Profile, options: env.Options);
        var after = string.Join("|", env.Power.AcValues.OrderBy(k => k.Key.ToString()).Select(k => $"{k.Key}={k.Value}")) + "|" + env.Power.Active;
        Assert.Equal(before, after, "power settings exactly as before");
    }

    // ------------------------------------------------------------------ telemetry

    [Test]
    public void NvidiaSmi_Parsing_HandlesNumbersAndNotAvailable()
    {
        var full = TelemetryFormat.ParseNvidiaSmi("61, 1530, 42.17\r\n");
        Assert.Equal(61d, full!.TemperatureC);
        Assert.Equal(1530d, full.GraphicsClockMhz);
        Assert.Equal(42.17, full.PowerWatts);

        var noPower = TelemetryFormat.ParseNvidiaSmi("45, 210, [N/A]");
        Assert.True(noPower!.PowerWatts is null, "laptop GPUs may not report power");
        Assert.Equal("45°C · 210 MHz", TelemetryFormat.FormatGpu(noPower, string.Empty));

        Assert.True(TelemetryFormat.ParseNvidiaSmi("") is null, "empty → null");
        Assert.True(TelemetryFormat.ParseNvidiaSmi("NVIDIA-SMI has failed") is null, "error text → null");
        Assert.Equal("Không có GPU NVIDIA", TelemetryFormat.FormatGpu(null, "Không có GPU NVIDIA"));
    }

    [Test]
    public void CpuClock_Format_ShowsPercentOfBase()
    {
        Assert.Equal("2.88 GHz (90% xung gốc 3.20 GHz)", TelemetryFormat.FormatCpu(2880, 3200));
        Assert.Equal("—", TelemetryFormat.FormatCpu(null, 3200));
    }

    [Test]
    public void CpuLoadProbe_ReportsPeakAndAverage_AndDetectsBoostOff()
    {
        var native = new FakeNative
        {
            CpuReadings = new() { new(3150, 3200, 98.4), new(3200, 3200, 100), new(3180, 3200, 99.4) },
        };
        var off = CpuLoadProbe.Run(native, TimeSpan.FromMilliseconds(120), workerCount: 2)!;
        Assert.Equal(3200d, off.PeakMhz);
        Assert.True(off.BoostLooksDisabled, "peak ≈ base → boost off");
        Assert.True(TelemetryFormat.DescribeLoadTest(off).Contains("Turbo Boost đang TẮT", StringComparison.Ordinal));

        var on = CpuLoadProbe.Run(new FakeNative { CpuReadings = new() { new(4650, 3200, 145) } }, TimeSpan.FromMilliseconds(60), 1)!;
        Assert.False(on.BoostLooksDisabled, "4.65 GHz on a 3.2 GHz base → boost on");

        Assert.True(CpuLoadProbe.Run(new FakeNative { CpuReadings = null }, TimeSpan.FromMilliseconds(60), 1) is null, "counter unavailable → null, threads stopped");
    }

    [Test]
    public void Diagnostics_LaptopOnBattery_DoesNotWakeDgpu_OnAcMeasures()
    {
        using var env = new TestEnvironment(Profiles.Laptop(onBattery: true));
        env.Native.CurrentPowerSource = PowerSource.Battery;
        var plan = env.Orchestrator.BuildPlan(env.Profile, UserPreset.Balanced);
        var diag = new DiagnosticService(env.Services, env.Log);

        var onBattery = diag.CaptureAsync(env.Profile, plan, UserPreset.Balanced, env.Options).GetAwaiter().GetResult();
        Assert.Equal(0, env.Native.GpuQueries, "nvidia-smi not run on battery");
        Assert.True(onBattery.GpuNote.Contains("pin", StringComparison.Ordinal), onBattery.GpuNote);
        Assert.Equal(2900d, onBattery.CpuEffectiveMhz, "CPU clock captured");

        env.Native.CurrentPowerSource = PowerSource.Ac;
        var onAc = diag.CaptureAsync(env.Profile, plan, UserPreset.Balanced, env.Options).GetAwaiter().GetResult();
        Assert.Equal(1, env.Native.GpuQueries, "measured on AC");
        var rows = DiagnosticComparer.Compare(onBattery, onAc);
        Assert.Equal("52°C · 1395 MHz · 19 W", rows.Single(r => r.Key == "gpu").AfterText);
        Assert.True(rows.Any(r => r.Key == "cpuclk"), "CPU clock row present");
    }

    // ------------------------------------------------------------------ power drift

    private static PowerFingerprint Fp(Guid scheme, uint boost, uint max = 100, Guid? overlay = null, PowerSource src = PowerSource.Ac) =>
        new(scheme, overlay ?? PowerGuids.OverlayBestPerformance, boost, max, src);

    [Test]
    public void PowerDrift_DetectsBoostAndMaxStateChanges_LikeWinTunerCoolMode()
    {
        var expected = Fp(PowerGuids.Balanced, boost: 2);
        var winTunerCool = Fp(PowerGuids.Balanced, boost: 0, max: 80, overlay: PowerGuids.OverlayBetterBattery);
        var changes = PowerDrift.Describe(expected, winTunerCool, _ => "Balanced");
        Assert.Equal(3, changes.Count, string.Join(" | ", changes));
        var warning = PowerDrift.BuildWarning(changes, PowerDrift.FindRunningPowerTools(new[] { "explorer", "WinTuner", "Discord" }))!;
        Assert.True(warning.Contains("WinTuner", StringComparison.Ordinal), "names the running tool");
        Assert.True(warning.Contains("Turbo Boost CPU: Aggressive → Tắt", StringComparison.Ordinal), warning);
    }

    [Test]
    public void PowerDrift_OverlayChangeFromUnplugging_IsNotReported()
    {
        var onAc = Fp(PowerGuids.Balanced, 2, overlay: PowerGuids.OverlayBestPerformance, src: PowerSource.Ac);
        var onBattery = Fp(PowerGuids.Balanced, 2, overlay: PowerGuids.OverlayBetterBattery, src: PowerSource.Battery);
        Assert.Equal(0, PowerDrift.Describe(onAc, onBattery, _ => "x").Count, "Windows keeps a separate overlay per power source");
        Assert.True(PowerDrift.BuildWarning(Array.Empty<string>(), Array.Empty<string>()) is null, "no change → no banner");
    }

    [Test]
    public void PowerDrift_PlanSwitch_IsReported_WithSchemeNames()
    {
        var changes = PowerDrift.Describe(
            Fp(PowerGuids.HighPerformance, 2),
            Fp(PowerGuids.Balanced, 2),
            id => id == PowerGuids.Balanced ? "Balanced" : "High performance");
        Assert.Equal("Power Plan: High performance → Balanced", string.Join("|", changes));
    }

    [Test]
    public void PowerFingerprint_RecordedOnlyForPowerTweakRuns_ClearedOnRestore_SurvivesJson()
    {
        using var env = new TestEnvironment(Profiles.Laptop(onBattery: false));
        var state = new AppState();
        var fp = PowerDrift.Capture(env.Power, env.Native)!;

        var none = Array.Empty<string>();
        AppStateRecorder.RecordPowerFingerprint(state, new[] { "sys.visualfx" }, none, none, fp, dryRun: false);
        Assert.True(state.PowerAfterApply is null, "no power tweak in the run → nothing recorded");
        AppStateRecorder.RecordPowerFingerprint(state, new[] { LaptopCoolTweak.TweakId }, none, none, fp, dryRun: true);
        Assert.True(state.PowerAfterApply is null, "dry-run → nothing recorded");
        AppStateRecorder.RecordPowerFingerprint(state, new[] { LaptopCoolTweak.TweakId }, none, none, fp, dryRun: false);
        Assert.True(state.PowerAfterApply is not null, "recorded");

        var store = new JsonAppStateStore(Path.Combine(env.WorkDir, "state.json"));
        store.Save(state);
        var loaded = store.Load().PowerAfterApply!;
        Assert.Equal(fp, loaded, "fingerprint round-trips through state.json");

        AppStateRecorder.RecordRestore(state, new RunReport(), backupRemains: false, env.Catalog, env.Options, DateTime.UtcNow);
        Assert.True(state.PowerAfterApply is null, "restore → nothing to compare against");
    }

    // ------------------------------------------------------------------ Afterburner locator

    [Test]
    public void AfterburnerLocator_NormalizesFoldersQuotesAndIconRefs()
    {
        const string exe = @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe";
        Assert.Equal(exe, AfterburnerLocator.Normalize(@"C:\Program Files (x86)\MSI Afterburner"));
        Assert.Equal(exe, AfterburnerLocator.Normalize(@"C:\Program Files (x86)\MSI Afterburner\"));
        Assert.Equal(exe, AfterburnerLocator.Normalize("\"" + exe + "\",0"));
        Assert.Equal(exe, AfterburnerLocator.Normalize(exe + " /s"));
        Assert.True(AfterburnerLocator.Normalize(@"C:\Tools\notepad.exe") is null, "other exe rejected");
        Assert.True(AfterburnerLocator.Normalize("  ") is null, "blank rejected");
    }

    [Test]
    public void AfterburnerLocator_PicksFirstExistingCandidate_UserPathFirst()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"D:\Portable\AB\MSIAfterburner.exe",
            @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe",
        };
        var found = AfterburnerLocator.Locate(
            new[] { @"D:\Portable\AB\MSIAfterburner.exe", null, @"C:\Program Files (x86)\MSI Afterburner" },
            existing.Contains);
        Assert.Equal(@"D:\Portable\AB\MSIAfterburner.exe", found, "user-chosen path wins");

        var fallback = AfterburnerLocator.Locate(new[] { @"E:\gone\MSIAfterburner.exe", @"C:\Program Files (x86)\MSI Afterburner" }, existing.Contains);
        Assert.Equal(@"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe", fallback, "stale path skipped");
        Assert.True(AfterburnerLocator.Locate(new string?[] { null }, existing.Contains) is null, "not installed → null");
        Assert.True(AfterburnerLocator.IsRtssPath(@"C:\Program Files (x86)\RivaTuner Statistics Server\EncoderServer64.exe"), "RTSS helper");
        Assert.False(AfterburnerLocator.IsRtssPath(@"C:\OtherApp\EncoderServer64.exe"), "same name elsewhere is not touched");
    }

    [Test]
    public void PowerFingerprint_OwnUndoWhileAnotherPowerTweakStaysApplied_IsReRecorded()
    {
        using var env = new TestEnvironment(Profiles.Laptop(onBattery: false));
        var state = new AppState();
        var before = PowerDrift.Capture(env.Power, env.Native)! with { BoostModeAc = 0 };
        state.PowerAfterApply = before;
        var after = before with { BoostModeAc = 2 };

        // Custom run: undid Turbo-off, Core Parking (applied earlier) stays in the backup, nothing power-related planned.
        AppStateRecorder.RecordPowerFingerprint(state, new[] { "sys.visualfx" }, new[] { LaptopCoolTweak.TweakId },
            new[] { CoreParkingTweak.TweakId }, after, dryRun: false);
        Assert.Equal(after, state.PowerAfterApply, "own undo re-recorded, not left to look like drift");

        // A run that touches no power setting keeps the record as is.
        AppStateRecorder.RecordPowerFingerprint(state, new[] { "sys.visualfx" }, Array.Empty<string>(),
            new[] { CoreParkingTweak.TweakId }, before, dryRun: false);
        Assert.Equal(after, state.PowerAfterApply, "unrelated run keeps the record");
    }

    // ------------------------------------------------------------------ background VRAM & PresentMon CSV

    [Test]
    public void BackgroundVram_ParsesPdhInstancePid_AndPropagatesThroughDiagnostics()
    {
        Assert.True(TelemetryFormat.TryParsePidFromGpuInstance("pid_18420_luid_0x00000000_0x00010234_phys_0", out var pid1));
        Assert.Equal(18420, pid1);
        Assert.True(TelemetryFormat.TryParsePidFromGpuInstance("PID_904_luid_0x0", out var pid2));
        Assert.Equal(904, pid2);
        Assert.False(TelemetryFormat.TryParsePidFromGpuInstance("_Total", out _));
        Assert.False(TelemetryFormat.TryParsePidFromGpuInstance("pid_abc_luid", out _));

        using var env = new TestEnvironment(Profiles.Desktop(gpu: Profiles.Rtx4070));
        env.Native.LoadInfo = new SystemLoadInfo(
            BackgroundProcessCount: 55,
            BackgroundHogCount: 2,
            BackgroundHogRamMb: 1800,
            ActiveHogNames: new[] { "opera", "discord" },
            BackgroundHogVramMb: 420,
            ActiveVramHogNames: new[] { "opera (340 MiB)", "discord (80 MiB)" });

        var plan = env.Orchestrator.BuildPlan(env.Profile, UserPreset.Balanced);
        var snap = new DiagnosticService(env.Services, env.Log)
            .CaptureAsync(env.Profile, plan, UserPreset.Balanced, env.Options)
            .GetAwaiter()
            .GetResult();
        Assert.Equal(420L, snap.BackgroundHogVramMb);
        Assert.Equal("opera (340 MiB)|discord (80 MiB)", string.Join("|", snap.ActiveVramHogNames));
    }

    [Test]
    public void PresentMonAnalyzer_ParsesV1AndV2Csv_ClassifiesBottleneck_AndComparesAB()
    {
        // PresentMon v1 style (msBetweenPresents + msGPUActive): GPU-bound (~9.5 ms GPU busy / ~10.0 ms frame = 95%).
        const string csvBefore = """
            Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msBetweenPresents,msGPUActive
            wwm.exe,1234,0x00,D3D12,0,0,0,0.10,10.0,9.5
            wwm.exe,1234,0x00,D3D12,0,0,0,0.11,10.0,9.5
            wwm.exe,1234,0x00,D3D12,0,0,0,0.12,10.0,9.5
            wwm.exe,1234,0x00,D3D12,0,0,0,0.13,10.0,9.5
            wwm.exe,1234,0x00,D3D12,0,0,0,0.14,10.0,9.5
            wwm.exe,1234,0x00,D3D12,0,0,0,0.15,10.0,9.5
            wwm.exe,1234,0x00,D3D12,0,0,0,0.16,10.0,9.5
            wwm.exe,1234,0x00,D3D12,0,0,0,0.17,10.0,9.5
            wwm.exe,1234,0x00,D3D12,0,0,0,0.18,10.0,9.5
            wwm.exe,1234,0x00,D3D12,0,0,0,0.19,20.0,9.5
            """;

        // PresentMon v2 style (FrameTime + GPUBusy): CPU-bound (4.0 ms GPU busy / 8.0 ms frame = 50%), higher FPS.
        const string csvAfter = """
            Application,ProcessID,TimeInSeconds,FrameTime,GPUBusy
            wwm.exe,1234,0.10,8.0,4.0
            wwm.exe,1234,0.11,8.0,4.0
            wwm.exe,1234,0.12,8.0,4.0
            wwm.exe,1234,0.13,8.0,4.0
            wwm.exe,1234,0.14,8.0,4.0
            wwm.exe,1234,0.15,8.0,4.0
            wwm.exe,1234,0.16,8.0,4.0
            wwm.exe,1234,0.17,8.0,4.0
            wwm.exe,1234,0.18,8.0,4.0
            wwm.exe,1234,0.19,10.0,4.0
            """;

        var (before, errA) = PresentMonAnalyzer.ParseCsv(new StringReader(csvBefore), "before.csv");
        Assert.True(errA is null, errA ?? string.Empty);
        Assert.Equal("wwm.exe", before!.Application);
        Assert.Equal(10, before.FrameCount);
        Assert.Equal(50.0, Math.Round(before.OnePercentLowFps, 1)); // 1000 / 20.0 ms
        Assert.True(before.BottleneckLabel.Contains("Nghẽn GPU", StringComparison.Ordinal), before.BottleneckLabel);

        var (after, errB) = PresentMonAnalyzer.ParseCsv(new StringReader(csvAfter), "after.csv");
        Assert.True(errB is null, errB ?? string.Empty);
        Assert.Equal(100.0, Math.Round(after!.OnePercentLowFps, 1)); // 1000 / 10.0 ms
        Assert.True(after.BottleneckLabel.Contains("Nghẽn CPU", StringComparison.Ordinal), after.BottleneckLabel);

        var cmp = PresentMonAnalyzer.Compare(before, after);
        Assert.True(cmp.AvgFpsDelta > 20.0);
        Assert.Equal(50.0, Math.Round(cmp.OnePercentLowDelta, 1));
        Assert.Equal(100.0, Math.Round(cmp.OnePercentLowDeltaPercent, 1));
        Assert.True(cmp.SummaryText.Contains("So sánh A → B", StringComparison.Ordinal), cmp.SummaryText);

        // Short / malformed CSV must return error cleanly.
        var (bad, badErr) = PresentMonAnalyzer.ParseCsv(new StringReader("ColA,ColB\n1,2\n"), "bad.csv");
        Assert.True(bad is null);
        Assert.True(!string.IsNullOrWhiteSpace(badErr));
    }
}
