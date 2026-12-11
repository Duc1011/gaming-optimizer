using GameOptimizer.Core.Constants;
using GameOptimizer.Core.Contracts;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Models;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.Tests;

/// <summary>
/// Review fixes: game list vs Gaming Boost separation, persistent "×" exclusions, legacy state.json migration and
/// LastAppliedPreset not overwritten by a run that changed nothing.
/// </summary>
public sealed class ReviewFixTests
{
    private const string Wwm = @"D:\Games\WWM\wwm.exe";
    private const string Obs = @"C:\Program Files\obs-studio\bin\64bit\obs64.exe";
    private const string Chrome = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
    private const string Blender = @"C:\Program Files\Blender\blender.exe";

    private static void SeedHighPerformance(TestEnvironment env, params string[] exes)
    {
        foreach (var exe in exes)
        {
            env.Registry.Seed(RegHive.CurrentUser, RegistryPaths.DirectXUserGpuPreferences, exe, RegValue.Text("GpuPreference=2;"));
        }
    }

    [Test]
    public void UserGpuPreferencesApps_AreListed_ButNeverBoosted()
    {
        using var env = new TestEnvironment();
        SeedHighPerformance(env, Obs, Chrome, Blender);
        var state = new AppState { GameExecutablePaths = { Wwm }, GameListSchema = AppState.CurrentGameListSchema };

        var games = AppStateRecorder.LoadGameLists(state, env.Registry, _ => true);
        Assert.Equal(Wwm, string.Join("|", games.UserGames));
        Assert.Equal(3, games.WindowsGames.Count, "OBS/Chrome/Blender stay visible as Windows GPU entries");
        Assert.Equal("wwm", string.Join("|", AppStateRecorder.BoostProcessNames(games.UserGames)), "only the user's game is boosted");
    }

    [Test]
    public void LegacyStateJson_WithRegistryAppsSavedAsGames_IsMigrated_NotBoosted()
    {
        using var env = new TestEnvironment();
        SeedHighPerformance(env, Obs);
        var legacy = new AppState { GameExecutablePaths = { Wwm, Obs } }; // GameListSchema = 0 (older version)

        var games = AppStateRecorder.LoadGameLists(legacy, env.Registry, _ => true);
        Assert.Equal(Wwm, string.Join("|", games.UserGames), "OBS moved out of the user list");
        Assert.True(games.WindowsGames.Contains(Obs, StringComparer.OrdinalIgnoreCase), "OBS still shown");

        var options = new TweakOptions();
        AppStateRecorder.ApplyGameLists(legacy, options, games);
        AppStateRecorder.CaptureOptions(legacy, options);
        Assert.Equal(Wwm, string.Join("|", legacy.GameExecutablePaths), "state.json now stores user games only");
        Assert.Equal(AppState.CurrentGameListSchema, legacy.GameListSchema, "migrated once");
    }

    [Test]
    public void BoostProcessNames_FiltersNonGames_EvenIfUserAddedThem()
    {
        Assert.Equal("wwm", string.Join("|", AppStateRecorder.BoostProcessNames(new[] { Wwm, Obs, Chrome, @"C:\Windows\explorer.exe" })));
    }

    [Test]
    public void RemovedChip_StaysRemoved_AfterRestart_EvenThoughUserGpuPreferencesStillHasIt()
    {
        using var env = new TestEnvironment();
        SeedHighPerformance(env, Obs);
        var store = new JsonAppStateStore(Path.Combine(env.WorkDir, "state.json"));
        var state = new AppState { GameExecutablePaths = { Wwm }, GameListSchema = AppState.CurrentGameListSchema };

        var options = new TweakOptions();
        AppStateRecorder.ApplyToOptions(state, options, env.Registry, _ => true);
        Assert.Equal(2, options.GameExecutablePaths.Count, "wwm + obs before removal");

        AppStateRecorder.RemoveGame(options, Obs); // user clicks ×
        AppStateRecorder.CaptureOptions(state, options);
        store.Save(state);

        // App restart: registry still says GpuPreference=2 for OBS.
        var reopened = new TweakOptions();
        var games = AppStateRecorder.ApplyToOptions(store.Load(), reopened, env.Registry, _ => true);
        Assert.Equal(Wwm, string.Join("|", games), "removed chip does not come back");
        Assert.True(reopened.ExcludedGameExecutablePaths.Contains(Obs, StringComparer.OrdinalIgnoreCase), "exclusion persisted");

        // Adding it back by hand lifts the exclusion.
        AppStateRecorder.AddUserGame(reopened, Obs);
        Assert.False(reopened.ExcludedGameExecutablePaths.Contains(Obs, StringComparer.OrdinalIgnoreCase), "re-added → no longer excluded");
        Assert.True(reopened.UserGameExecutablePaths.Contains(Obs, StringComparer.OrdinalIgnoreCase), "now a user entry");
    }

    [Test]
    public void RemovingUserGame_AlsoExcludes_SoAutoDiscoveryCannotReAddIt()
    {
        var options = new TweakOptions();
        AppStateRecorder.AddUserGame(options, Wwm);
        AppStateRecorder.RemoveGame(options, Wwm);
        Assert.Equal(0, options.UserGameExecutablePaths.Count + options.GameExecutablePaths.Count, "gone from both lists");
        Assert.True(options.ExcludedGameExecutablePaths.Contains(Wwm, StringComparer.OrdinalIgnoreCase), "excluded");
    }

    [Test]
    public void RecordApply_RunThatChangedNothing_KeepsLastAppliedPreset()
    {
        var t0 = new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);
        var state = new AppState();
        var real = new RunReport();
        real.Results.Add(new TweakResult("cpu.coreparking", TweakOutcome.Applied, "ok"));
        AppStateRecorder.RecordApply(state, real, UserPreset.Competitive, null, new TweakOptions(), t0);

        // User switches to Balanced (already covered by Competitive) and presses optimize: 0 new changes.
        var check = new RunReport();
        check.Results.Add(new TweakResult("cpu.powerplan", TweakOutcome.AlreadyOptimal, "ok"));
        AppStateRecorder.RecordApply(state, check, UserPreset.Balanced, null, new TweakOptions(), t0.AddHours(1));
        Assert.Equal(UserPreset.Competitive, state.LastAppliedPreset, "preset in effect is still Esports");
        Assert.Equal(t0, state.LastAppliedUtc, "timestamp of the real optimization kept");

        // A run that does change something records the new preset.
        var switched = new RunReport();
        switched.Results.Add(new TweakResult("mem.mmcss", TweakOutcome.Applied, "ok"));
        AppStateRecorder.RecordApply(state, switched, UserPreset.Balanced, null, new TweakOptions(), t0.AddHours(2));
        Assert.Equal(UserPreset.Balanced, state.LastAppliedPreset);
    }
}
