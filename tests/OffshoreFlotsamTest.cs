using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreFlotsamTest : AsyncSceneTest, IDriftSea
{
    private const int StormCohorts = 6, StormObservationSeconds = 100;
    private readonly List<DriftItem.Passage> _events = new();
    private OffshoreFlotsam _source;
    private float _height;
    private Vector2 _flow;
    public float WaveRmsMeters { get; private set; }
    public float MeanDepthAt(Vector2 _) => 4;
    public float SampleHeight(Vector2 _) => _height;
    public DriftWater SampleDrift(Vector2 p) => new(SampleHeight(p), _flow);

    protected override async Task RunTest()
    {
        if (OS.GetCmdlineUserArgs().Contains("--observe-storm"))
        {
            await ObserveStorm();
            Quit();
            return;
        }
        await LiveSquall();
        var beach = new StaticBody3D { Position = new Vector3(0, -0.25f, -1), Rotation = Vector3.Right * 0.13f };
        beach.SetMeta(GroundSurface.Metadata, new GroundSurface { SupportsStranding = true });
        beach.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(16, 0.5f, 9) } });
        Root.AddChild(beach);
        await LandAndRefloat();
        await DriftPast();
        beach.Free();
        Quit();
    }

    private async Task ObserveStorm()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        station.InitialPreset = WeatherPreset.Squall;
        Root.AddChild(station);
        var sea = station.Ocean.GetNode<Ocean>("Sea");
        var launched = new HashSet<(int, long)>();
        var grounded = new HashSet<(int, long)>();
        int departed = 0;
        for (int seed = 0; seed < StormCohorts; seed++)
        {
            int cohort = seed;
            var source = GD.Load<PackedScene>("res://world/island/flotsam/flotsam.tscn").Instantiate<OffshoreFlotsam>();
            source.Supply = (FlotsamSupply)source.Supply.Duplicate();
            source.Supply.Seed += seed;
            source.Supply.IntervalSeconds = new(3, 6);
            source.PassageChanged += (id, _, passage, _) =>
            {
                if (passage == DriftItem.Passage.Afloat) launched.Add((cohort, id));
                if (passage == DriftItem.Passage.Stranded) grounded.Add((cohort, id));
                if (passage == DriftItem.Passage.LeftWaters) departed++;
            };
            station.AddChild(source);
            source.BindOcean(sea);
        }
        await Frames(StormObservationSeconds * Engine.PhysicsTicksPerSecond);
        GD.Print($"Natural storm paths: {StormCohorts} cohorts, {StormObservationSeconds}s, {launched.Count} released, {grounded.Count} ever grounded, {departed} left the survey.");
        station.Free();
    }

    private async Task LiveSquall()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        station.InitialPreset = WeatherPreset.Squall;
        var source = station.GetNode<OffshoreFlotsam>("OffshoreFlotsam");
        source.Supply = (FlotsamSupply)source.Supply.Duplicate();
        source.Supply.IntervalSeconds = new(1, 1);
        Root.AddChild(station);
        station.Clock.SetRateMultiplier(3);
        for (int i = 0; i < 600 && source.ActiveItems.Count == 0; i++) await Frames(1);
        Require(source.ActiveItems.Count == 1, "The real storm never supplied floating cargo.");
        var item = source.ActiveItems[0];
        var initial = item.Position;
        await Frames(60);
        Require(item.Position.DistanceTo(initial) > 0.1f, "The storm cargo did not move.");
        GD.Print($"Live squall released {item.TypeId} at {initial}; reached {item.Position} after 60 physics ticks.");
        station.Free();
    }

    private void OpenSource(float z, Rect2? waters = null)
    {
        _source = GD.Load<PackedScene>("res://world/island/flotsam/flotsam.tscn").Instantiate<OffshoreFlotsam>();
        _source.Supply = new FlotsamSupply { Seed = 73, Capacity = 1, IntervalSeconds = new(0.25f, 0.25f),
            OperatingArea = waters ?? new Rect2(-160, -160, 320, 320), SourceArea = new(-0.05f, z, 0.10f, 0.10f), Cargo = [GD.Load<PackedScene>("res://world/island/flotsam/cargo_board.tscn")] };
        _events.Clear();
        _source.PassageChanged += (_, _, state, _) => _events.Add(state);
        Root.AddChild(_source);
        _source.BindOcean(this);
    }

    private async Task LandAndRefloat()
    {
        _height = 0.48f;
        _flow = new(0, -1.8f);
        OpenSource(6);
        await Frames(45);
        Require(_events.Count == 0, "Calm water supplied cargo.");
        WaveRmsMeters = 1.6f;
        await Frames(24);
        var item = _source.ActiveItems.Single();
        for (int i = 0; i < 420 && item.Position.Z > 0; i++) await Frames(1);
        Require(item.Position.Z <= 0, $"Board never crossed into the beach shallows: {item.Position}.");
        _height = -1;
        _flow = Vector2.Zero;
        await Frames(240);
        Require(_events.SequenceEqual(new[] { DriftItem.Passage.Afloat, DriftItem.Passage.Stranded }),
            $"Expected one grounding: {string.Join(", ", _events)}, position {item.Position}.");
        _height = 1;
        _flow = new(0, 1.8f);
        await Frames(270);
        Require(_events.Count == 3 && _events[^1] == DriftItem.Passage.Afloat && _source.ActiveItems.Single() == item,
            $"Refloat states {string.Join(", ", _events)}, position {item.Position}, support {item.FloatSupport:F2}, sleeping {item.Sleeping}, velocity {item.LinearVelocity}.");
        GD.Print($"Arrival {item.ArrivalId} grounded and refloated with the same identity.");
        _source.Free();
    }

    private async Task DriftPast()
    {
        OpenSource(6);
        await Frames(250);
        var item = _source.ActiveItems.Single();
        Require(item.Position.Z > 10 && _events.SequenceEqual(new[] { DriftItem.Passage.Afloat }),
            $"Opposite flow should carry the same board offshore: {item.Position}.");
        GD.Print($"Same source and seed with outgoing flow: floating at {item.Position}.");
        _source.Free();
        var waters = new Rect2(-4, -2, 8, 12);
        OpenSource(waters.End.Y - 0.8f, waters);
        _source.Transform = new Transform3D(new Basis(Vector3.Up, 0.7f), new Vector3(430, 0, -270));
        var outgoing = _source.Basis * new Vector3(0, 0, 1.8f);
        _flow = new Vector2(outgoing.X, outgoing.Z);
        await Frames(26);
        Require(_source.ActiveItems.Count == 1 && _events.SequenceEqual(new[] { DriftItem.Passage.Afloat }),
            "The translated station retired a board still inside its local waters.");
        WaveRmsMeters = 0;
        await Frames(120);
        Require(_source.ActiveItems.Count == 0 && _events.SequenceEqual(new[] { DriftItem.Passage.Afloat, DriftItem.Passage.LeftWaters }),
            "A departing arrival did not release its slot once.");
        _source.Free();
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
