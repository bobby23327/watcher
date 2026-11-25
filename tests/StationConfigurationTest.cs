using Godot;
using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using Watcher.Domain.Routes;
using Point = System.Numerics.Vector3;
using System.Threading.Tasks;

public partial class StationConfigurationTest : AsyncSceneTest
{
    private partial class Receiver : Node3D, IWindReceiver, IEnvironmentPlayback
    {
        public int WindChanges { get; private set; }
        public float EnvironmentRate { get; set; }
        public void SetWind(HorizontalWind wind) => WindChanges++;
    }

    protected override async Task RunTest()
    {
        CheckRoutes();
        var scene = GD.Load<PackedScene>("res://world/watch_station.tscn");
        var first = scene.Instantiate<WatchStation>();
        var second = scene.Instantiate<WatchStation>();
        second.Coast.WeatherSystem.GetNode<IslandClock>("Clock").ArrivalHour = 9;
        second.Transform = new Transform3D(new Basis(Vector3.Up, 0.63f), new Vector3(320, 8, -170));
        Root.AddChild(first);
        Root.AddChild(second);
        CheckDryArrival(second);
        CheckBindings(first, second);
        await CheckReceiverTransfer(first, second);
        await CheckWindSources(first, second);
        CheckTidalCoasts(first, second);
        CheckStationReentry(first);
        first.Free();
        Require(second.RequireFixture(second.Coast.BeaconFixture).IsInsideTree(), "Unloading a station invalidated its neighbour.");
        second.Free();
        GD.Print("Station configuration, route junctions and two-station isolation passed.");
        Quit();
    }

    private static void CheckDryArrival(WatchStation station)
    {
        var sea = station.Ocean.Sea;
        var pit = new Vector2(-15.375f, 30.625f);
        var point = station.ToGlobal(new(pit.X, 0, pit.Y));
        var grid = sea.Survey.TidalGrid;
        var cell = (Vector2I)((pit - grid.Bounds.Position) / grid.CellMeters).Floor();
        float floor = sea.Survey.TidalTerrain.GetPixelv(cell).R;
        Require(sea.WaveEnvelope < sea.Survey.TidalBarriers.GetPixelv(cell).R &&
            Mathf.IsEqualApprox(sea.SampleHeight(new(point.X, point.Z)), point.Y + floor),
            "A low-tide arrival must expose the dry pool floor in its first frame.");
    }

    private static void CheckTidalCoasts(WatchStation first, WatchStation second)
    {
        var a = first.Ocean.Sea;
        var b = second.Ocean.Sea;
        var local = new Vector2(12, 26);
        var world = second.ToGlobal(new Vector3(local.X, 0, local.Y));
        Require(Mathf.IsEqualApprox(a.MeanDepthAt(local) - a.TideLevel, b.MeanDepthAt(new(world.X, world.Z)) - b.TideLevel),
            "Independent station tides must share the surveyed seabed after transformation.");
        a.SetTideLevel(1);
        b.SetTideLevel(1);
        b.SetTideLevel(-2);
        Require(a.TideLevel == 1 && b.TideLevel == -2, "The two stations shared a tidal override.");
        var pit = new Vector2(-15.375f, 30.625f);
        var framed = second.ToGlobal(new(pit.X, 0, pit.Y));
        a.SetTideLevel(-2);
        var retained = b.SampleDrift(new(framed.X, framed.Z));
        Require(retained.Velocity == Vector2.Zero && Mathf.IsEqualApprox(retained.Height - framed.Y, a.SampleHeight(pit)),
            "The transformed station displaced a disconnected pool or sampled another reservoir.");
    }

    private void CheckStationReentry(WatchStation station)
    {
        int calls = 0;
        void Count(WatchStation.SeaState state) => calls++;
        station.WeatherChanged += Count;
        Root.RemoveChild(station);
        station.SetWeatherPreset(WeatherPreset.DeadCalm);
        Require(calls == 0, "A detached station published a pending weather request.");
        Root.AddChild(station);
        Require(station.Ocean.Preset == WeatherPreset.DeadCalm, "A weather request made while detached was lost.");
        int atReentry = calls;
        station.Ocean.ReplayPreview(WeatherPreset.Squall);
        Require(calls == atReentry + 1, "A reattached station did not forward exactly one signal.");
        station.WeatherChanged -= Count;
    }

    private static void CheckRoutes()
    {
        var routes = SiteLayout.Routes;
        var north = routes.Single(route => route.Station == "north");
        var west = routes.Single(route => route.Station == "west");
        var original = north.Compile();
        var old = original.WalkingLine[3];
        Require(old == west.Compile().WalkingLine[0], "West and north disagree on their fork.");
        var copy = (RouteProfile)north.Duplicate();
        copy.Gates = (ServiceGates)north.Gates.Duplicate(true);
        var relocated = new Vector3(5, 10, 8);
        copy.Gates.Junctions["west_fork"] = relocated;
        copy.Station = "renamed";
        var plan = copy.Compile();
        var moved = ServiceGates.PointAt(relocated);
        Require(plan.WalkingLine[3] == moved && plan.Sill == original.Sill, "Renaming the route or moving its fork changed the sill.");
        Require(plan.Clearance.IsOpen(moved, moved) && !plan.Clearance.IsOpen(old, old), "Railing did not move its opening.");
        Require(original.Clearance.IsOpen(old, old) && !original.Clearance.IsOpen(moved, moved), "Editing a route changed its previous snapshot.");
        CheckSurveySamples();
    }

    private static void CheckSurveySamples()
    {
        var baseline = new Dictionary<string, (string Hash, int Spans, bool Sill)>
        {
            ["north"] = ("925EC62B1FE5E963C66A0E03928A4D8692BC3B769E6203E3C5444723D1E16660", 5, true),
            ["west"]  = ("4C2558087BCE9DA43558E3036647FA52F3DC89017D2C81A18989E5A16D32AF43", 5, false),
            ["east"]  = ("BCD5E03D8C76DE2C4FC65B58989515E7B737845B491F5A90B81F58B4C67C24A1", 5, true),
            ["south"] = ("4369319DBEED18839447030043E7568DFB851775232358B230067F8A53C425AB", 10, true),
            ["dock"]  = ("4C0EA1F1122B506D237D9DCDDFA080BA2060DEAE2D4C054A908B3C60B0A3525E", 9, false)
        };
        foreach (var (name, expected) in baseline)
        {
            var plan = SiteLayout.Plans.Single(route => route.Station == name);
            var (hash, spans, sill) = expected;
            Require(SurveyHash(plan.WalkingLine) == hash, $"Walking survey changed for {plan.Station}.");
            Require((plan.Sill != null) == sill && Linework.ChainSpans(plan).Count() == spans,
                $"Sill treatment or chain-span count changed for {plan.Station}.");
            var cut = plan.Station == "south" ? "C2EB7404D950E22EC995D39F035A6439B4161207E3ED6BB07370D07161A0C567" : hash;
            Require(SurveyHash(plan.ExcavationLine) == cut, $"Excavation survey changed for {plan.Station}.");
        }
    }

    private static string SurveyHash(IReadOnlyList<Point> line)
    {
        using var bytes = new MemoryStream();
        using var coordinates = new BinaryWriter(bytes);
        foreach (var point in line)
        {
            coordinates.Write(point.X);
            coordinates.Write(point.Y);
            coordinates.Write(point.Z);
        }
        return Convert.ToHexString(SHA256.HashData(bytes.ToArray()));
    }

    private static void CheckBindings(WatchStation first, WatchStation second)
    {
        var coast = first.Coast;
        Require(first.RequireFixture(coast.BeaconFixture) != second.RequireFixture(coast.BeaconFixture),
            "The two stations share a live fixture.");
        var image = coast.WindSurvey.Heights;
        Require(image.GetPixel(image.GetWidth() / 2, image.GetHeight() / 2).R >= 35,
            "The lamp island clearance survey missed the tower roof.");
        Require(first.Ocean.Sea.MaterialOverride != second.Ocean.Sea.MaterialOverride, "The two oceans share a mutable material.");
        first.Clock.SetRateMultiplier(0);
        second.Clock.SetRateMultiplier(3);
        Require(first.Clock.RateMultiplier == 0, "Pausing one clock affected the other.");
    }

    private async Task CheckWindSources(WatchStation station, WatchStation neighbour)
    {
        var wind = station.Ocean.Wind;
        var source = new Marker3D();
        station.AddChild(source);
        wind.BindIsland(station, null, 1, 1, [source]);
        var particles = wind.GetNode<GpuParticles3D>("GrassAndFeathers");
        var motion = (ShaderMaterial)particles.ProcessMaterial;
        Require(motion.GetShaderParameter("litter_source_count").AsInt32() == 1, "Wind missed the configured litter source.");
        source.Reparent(neighbour);
        await Frames();
        Require(motion.GetShaderParameter("litter_source_count").AsInt32() == 0 && !particles.Emitting,
            "A source moved to another station continued to emit litter.");
        source.Reparent(station);
        await Frames();
        Require(motion.GetShaderParameter("litter_source_count").AsInt32() == 1, "Wind missed a reattached source.");
        source.Free();
        await Frames();
        Require(!particles.Emitting, "Wind continued using a freed source.");
    }

    private async Task CheckReceiverTransfer(WatchStation first, WatchStation second)
    {
        first.Ocean.SetWindOverride(180, 6);
        second.Ocean.SetWindOverride(260, 12);
        var receiver = new Receiver();
        first.AddChild(receiver);
        await Frames();
        Require(receiver.WindChanges == 1 && receiver.EnvironmentRate == 0, "First station missed its new receiver.");
        receiver.Reparent(second);
        await Frames();
        Require(receiver.WindChanges == 2 && receiver.EnvironmentRate == 3, "Moved receiver did not adopt the new station.");
        first.Ocean.SetWindOverride(310, 21);
        first.Clock.SetRateMultiplier(7);
        Require(receiver.WindChanges == 2 && receiver.EnvironmentRate == 3, "Old station still owns the receiver.");
    }

    private async Task Frames()
    {
        for (int i = 0; i < 3; i++) await ToSignal(this, SignalName.ProcessFrame);
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
