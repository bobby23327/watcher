using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class WeatherDirectorTest : AsyncSceneTest
{
    private static readonly string[] Assets =
    {
        "sea_breeze", "storm_landfall", "storm_offshore", "global_mammatus", "coastal_shower", "dead_calm"
    };

    protected override Task RunTest()
    {
        var catalog = Assets.Select(name => GD.Load<WeatherProcess>(
            $"res://world/weather/processes/{name}.tres")).ToArray();
        var landfall = catalog[1];
        var offshore = catalog[2];
        Require(landfall.CrossTrackKm == 0 && Math.Abs(offshore.CrossTrackKm) > 20,
            "Landfall and offshore tracks are not spatially distinct.");
        Require(landfall.Stages.Any(stage => stage.Cell == WeatherCellKind.Supercell &&
            stage.Mammatus == MammatusScope.Cell), "Landfall lost its cell-attached cloud deck.");
        Require(catalog[3].Stages.Any(stage => stage.Mammatus == MammatusScope.Global),
            "Missing global mammatus process.");
        VerifyReplay(catalog);
        VerifyClock(catalog);
        VerifyAutomatic(catalog);
        VerifyInterruptedSchedule(catalog);
        VerifySwellFallbacks(catalog);
        VerifyInvalid(catalog);
        GD.Print("Weather resource loading, timing, takeover, replay, and automatic scheduling passed.");
        Quit();
        return Task.CompletedTask;
    }

    private static void VerifyReplay(WeatherProcess[] catalog)
    {
        var director = new WeatherDirector(catalog, 83);
        director.StartAutomatic();
        var storm = catalog[1];
        var boundaries = new List<int>();
        director.StageChanged += () => boundaries.Add(director.StageIndex);
        director.Play(storm, 927);
        director.Advance(storm.Stages[0].DurationSeconds, _ => { });
        Require(director.StageIndex == 1 && director.PlacementSeed == 927, "The cell seed changed mid-process.");
        director.Play(storm, 927);
        Require(director.StageElapsedSeconds == 0 && director.PlacementSeed == 927 &&
            boundaries.SequenceEqual(new[] { 0, 1, 0 }), "Reselecting a process did not replay its first stage.");
        director.Play(storm);
        Require(director.PlacementSeed == 83, "The director's default replay seed was ignored.");
        director.ResumeAutomatic();
        Require(director.Mode == WeatherControlMode.Automatic, "The director kept an interrupted process active.");
        var selected = director.CurrentProcess;
        director.ResumeAutomatic();
        Require(selected == director.CurrentProcess, "Resuming automatic twice restarted playback.");
    }

    private static void VerifyClock(WeatherProcess[] catalog)
    {
        var director = new WeatherDirector(catalog, 21);
        director.Play(catalog[1]);
        director.Advance(0, _ => throw new InvalidOperationException("The paused process advanced."));
        var timings = new List<(int Stage, double Slice, double Elapsed)>();
        void Record(double seconds) => timings.Add((director.StageIndex, seconds, director.StageElapsedSeconds));
        double first = catalog[1].Stages[0].DurationSeconds;
        double second = catalog[1].Stages[1].DurationSeconds;
        director.Advance(first + second + 0.75, Record);
        Require(timings.SequenceEqual(new[] { (0, first, first), (1, second, second), (2, 0.75, 0.75) }),
            "A large clock tick skipped a stage or reported a wrong slice end.");
        double duration = catalog[1].Stages.Sum(stage => stage.DurationSeconds);
        director.Advance(duration - first - second - 0.75, _ => { });
        Require(director.Mode == WeatherControlMode.Automatic && director.StageElapsedSeconds == 0 &&
            director.CurrentProcess == catalog[0], "The final directed stage did not hand off at its exact boundary.");
    }

    private static void VerifyAutomatic(WeatherProcess[] catalog)
    {
        static List<(WeatherProcess, int, int)> Run(WeatherProcess[] assets, int seed, int chunk)
        {
            var director = new WeatherDirector(assets, seed);
            var events = new List<(WeatherProcess, int, int)>();
            director.StageChanged += () => events.Add((director.CurrentProcess, director.StageIndex, director.PlacementSeed));
            director.StartAutomatic();
            Require(director.CurrentProcess == assets[0], "Automatic weather must open with the first asset.");
            const int elapsed = 12000;
            for (int offset = 0; offset < elapsed; offset += chunk)
                director.Advance(Math.Min(chunk, elapsed - offset), _ => { });
            return events;
        }
        var first = Run(catalog, 725, 12000);
        var replay = Run(catalog, 725, 7);
        Require(first.Count > catalog.Length && first.SequenceEqual(replay), "Seeded automatic selection depends on frame size.");
        Require(!first.SequenceEqual(Run(catalog, 396, 12000)), "Different seeds produced identical runs.");
    }

    private static void VerifyInterruptedSchedule(WeatherProcess[] catalog)
    {
        var reference = new WeatherDirector(catalog, 91);
        var interrupted = new WeatherDirector(catalog, 91);
        reference.StartAutomatic();
        interrupted.StartAutomatic();
        reference.Advance(catalog[0].Stages[0].DurationSeconds, _ => { });
        interrupted.Play(catalog[4], 912);
        interrupted.Advance(45, _ => { });
        interrupted.Play(catalog[2], 839);
        interrupted.ResumeAutomatic();
        Require(reference.CurrentProcess == interrupted.CurrentProcess &&
            reference.PlacementSeed == interrupted.PlacementSeed, "Directed playback consumed automatic selection state.");
        var solo = new WeatherDirector(new[] { catalog[0] }, 91);
        solo.StartAutomatic();
        solo.Advance(catalog[0].Stages[0].DurationSeconds + 0.5, _ => { });
        Require(solo.StageElapsedSeconds == 0.5, "A single-entry catalog failed to cycle.");
    }

    private static void VerifySwellFallbacks(WeatherProcess[] catalog)
    {
        var director = new WeatherDirector(catalog, 1);
        var landfall = catalog[1];
        director.Play(landfall);
        Require(landfall.Stages[0].Swell == null && director.Stage.Swell == OffshoreSwellState.Fair,
            "An unconfigured fair stage lost its default offshore swell.");
        director.Advance(landfall.Stages[0].DurationSeconds + landfall.Stages[1].DurationSeconds, _ => { });
        Require(landfall.Stages[2].Swell == null && director.Stage.Swell == OffshoreSwellState.Storm,
            "An unconfigured squall lost its default offshore swell.");
        director.Play(catalog[5]);
        Require(director.Stage.Swell == OffshoreSwellState.Fair,
            "Anomaly suppression changed the default offshore source.");
    }

    private static void VerifyInvalid(WeatherProcess[] catalog)
    {
        var director = new WeatherDirector(catalog, 1);
        director.Play(catalog[0]);
        using var invalid = new WeatherProcess { DisplayName = "Test" };
        using var stage = new WeatherStage { DisplayName = "Test", Mammatus = MammatusScope.Cell };
        invalid.Stages.Add(stage);
        void CheckRejected()
        {
            try { director.Play(invalid); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("Invalid stage configuration entered playback.");
        }
        CheckRejected();
        stage.Mammatus = MammatusScope.None;
        stage.Effects.Add(null);
        CheckRejected();
        using var invalidRain = new WeatherRainAreaEffect { RadiusMeters = 4, FeatherMeters = 5 };
        stage.Effects[0] = invalidRain;
        CheckRejected();
        stage.Effects.Clear();
        stage.CoverageTransitionSeconds = -1;
        CheckRejected();
        stage.CoverageTransitionSeconds = 0;
        using var swell = new OffshoreSwellProfile { SecondarySignificantHeightMeters = 0f, SecondaryPeakPeriodSeconds = float.NaN };
        stage.Swell = swell;
        CheckRejected();
        Require(director.CurrentProcess == catalog[0], "An invalid stage replaced the active process.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
