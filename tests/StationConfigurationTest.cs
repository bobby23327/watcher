using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Watcher.Domain.Routes;
using Point = System.Numerics.Vector3;
using SeaState = WatchStation.SeaState;

public partial class StationConfigurationTest : AsyncSceneTest
{
    private const string ScenePath = "res://world/watch_station.tscn";
    private const float FirstArrivalHour = 9, SecondArrivalHour = 15;
    private const float PausedRate = 0, SecondClockRate = 3, MovedReceiverRate = 2;
    private const float HighTide = 1, LowTide = -2;
    private const float SecondStationYaw = 0.63f;
    private const float BerthDepthToleranceMeters = 0.0005f;
    private const int ScopeUpdateFrames = 3;
    private static readonly Transform3D SecondStationPose = new(new Basis(Vector3.Up, SecondStationYaw), new(320, 8, -170));
    private static readonly Vector3 SupplyBerthSounding = new(-42, 0, 55.2f);
    private static readonly HorizontalWind FirstWind = new(180, 6), SecondWind = new(260, 12);
    private static readonly HorizontalWind ChangedWind = new(310, 21);

    private partial class Receiver : Node3D, IWindReceiver, IEnvironmentPlayback
    {
        public int WindChanges { get; private set; }
        public int RateChanges { get; private set; }
        public HorizontalWind Wind { get; private set; }
        private float _environmentRate;
        public float EnvironmentRate
        {
            get => _environmentRate;
            set
            {
                _environmentRate = value;
                RateChanges++;
            }
        }

        public void SetWind(HorizontalWind wind)
        {
            Wind = wind;
            WindChanges++;
        }
    }

    protected override async Task RunTest()
    {
        await CheckTwoStations();
        GD.Print("Two WATCH stations passed fixture, material, clock, receiver transfer, unload and reentry checks.");
        CheckRoutes();
        GD.Print("Former WATCH patrol route junctions and surveys passed.");
        Quit();
    }

    private async Task CheckTwoStations()
    {
        var scene = GD.Load<PackedScene>(ScenePath) ?? throw new FileNotFoundException("Missing WATCH station scene.", ScenePath);
        var first = CreateStation(scene, FirstArrivalHour, Transform3D.Identity);
        var second = CreateStation(scene, SecondArrivalHour, SecondStationPose);
        try
        {
            Root.AddChild(first);
            Root.AddChild(second);
            CheckCloudWallBeacon(first);
            CheckFixtures(first, second);
            CheckMaterialsAndTides(first, second);
            await CheckClocks(first.Clock, second.Clock);
            var receiver = await CheckReceiverTransfer(first, second);
            await CheckWindSources(first, second);
            CheckStationReentry(first, second);
            var beacon = second.RequireFixture<LighthouseBeacon>(second.Coast.BeaconFixture);
            first.Free();
            await CheckAfterUnload(second, receiver, beacon);
        }
        finally
        {
            if (IsInstanceValid(first)) first.Free();
            second.Free();
        }
    }

    private static WatchStation CreateStation(PackedScene scene, float arrivalHour, Transform3D placement)
    {
        var station = scene.Instantiate<WatchStation>();
        station.InitialPreset = WeatherPreset.SeaBreeze;
        station.Transform = placement;
        station.Coast.WeatherSystem.GetNode<IslandClock>("Clock").ArrivalHour = arrivalHour;
        return station;
    }

    private static void CheckCloudWallBeacon(WatchStation station)
    {
        var lamp = station.RequireFixture<LighthouseBeacon>(station.Coast.BeaconFixture);
        var wall = station.Ocean;
        station.Clock.PreviewDaylightAt(new TimeOnly(12, 0));
        var sun = station.Clock.Daylight;
        var clear = ReadBeacon(lamp);
        wall.StartCloudWall();
        Require(ReadBeacon(lamp) == clear, "A distant wall changed the sunlit lamp.");
        wall.ClearCloudWall();
        wall.StartCloudWall(0f);
        var edge = ReadBeacon(lamp);
        float transmission = 1f - wall.CloudWallCoverAt(lamp.GlobalPosition);
        Require(transmission is > 0f and < 1f && Mathf.IsEqualApprox(edge.Beam, clear.Beam * transmission) &&
            edge.Beam == edge.Aperture, "The lamp lip and near beam must follow cover at the lens.");
        wall.ClearCloudWall();
        wall.StartCloudWall(-2000f);
        var covered = ReadBeacon(lamp);
        Require(covered.Beam == 0 && covered.Aperture == 0 && covered.Spill > clear.Spill &&
            covered.Offshore > clear.Offshore * 5, "The covered lamp kept its daytime spill or offshore attenuation.");
        lamp.Powered = false;
        Require(!lamp.CaptureOffshore(0).Active && !lamp.GetNode<SpotLight3D>("%LowerSpill").IsVisibleInTree(),
            "Removing power must extinguish both the local and offshore light.");
        wall.ClearCloudWall();
        Require(!lamp.Powered && !lamp.CaptureOffshore(0).Active, "Clearing the wall restored keeper-controlled power.");
        lamp.Powered = true;
        Require(ReadBeacon(lamp) == clear && station.Clock.Daylight == sun, "Clearing the wall lost the original noon light.");
        station.Clock.ClearDaylightPreview();
    }

    private static (float Beam, float Aperture, float Spill, float Offshore) ReadBeacon(LighthouseBeacon lamp)
    {
        var aperture = (ShaderMaterial)lamp.GetNode<MeshInstance3D>("%LensAperture").MaterialOverride;
        return (lamp.BeamScattering.GetShaderParameter("daylight").AsSingle(), aperture.GetShaderParameter("daylight").AsSingle(),
            lamp.GetNode<SpotLight3D>("%LowerSpill").LightEnergy, lamp.CaptureOffshore(0).Radiance.X);
    }

    private void CheckStationReentry(WatchStation station, WatchStation neighbour)
    {
        var notices = new List<SeaState>();
        var neighbourNotices = new List<SeaState>();
        station.WeatherChanged += notices.Add;
        neighbour.WeatherChanged += neighbourNotices.Add;
        try
        {
            CheckReentryCycle(station, notices);
            CheckReentryCycle(station, notices);
            Require(neighbourNotices.Count == 0, "Reentering the first station notified the other station.");
        }
        finally
        {
            station.WeatherChanged -= notices.Add;
            neighbour.WeatherChanged -= neighbourNotices.Add;
        }
    }

    private void CheckReentryCycle(WatchStation station, List<SeaState> notices)
    {
        notices.Clear();
        Root.RemoveChild(station);
        Require(station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Detached station refused a pending weather request.");
        Require(notices.Count == 0, "A detached station published a pending weather request.");
        Root.AddChild(station);
        Require(station.Ocean.Preset == WeatherPreset.DeadCalm, "A weather request made while detached was lost.");
        Require(notices.SequenceEqual([SeaState.DeadCalm]),
            $"Reattaching the station must publish its pending weather once, got [{string.Join(", ", notices)}].");
        station.Ocean.ReplayPreview(WeatherPreset.Squall);
        Require(notices.SequenceEqual([SeaState.DeadCalm, SeaState.Squall]),
            $"The reattached station must forward one squall notification, got [{string.Join(", ", notices)}].");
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
            ["west"]  = ("4C2558087BCE9DA43558E3036647FA52F3DC89017D2C81A18989E5A16D32AF43", 4, false),
            ["east"]  = ("BCD5E03D8C76DE2C4FC65B58989515E7B737845B491F5A90B81F58B4C67C24A1", 5, true),
            // The seventh span ends at the restored post outside the west saddle gate.
            ["south"] = ("4369319DBEED18839447030043E7568DFB851775232358B230067F8A53C425AB", 7, true),
            ["dock"]  = ("4C0EA1F1122B506D237D9DCDDFA080BA2060DEAE2D4C054A908B3C60B0A3525E", 6, false)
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

    private static void CheckFixtures(WatchStation first, WatchStation second)
    {
        var coast = first.Coast;
        foreach (var id in new[] { coast.BeaconFixture, coast.BellFixture, coast.EngineFixture })
        {
            var firstFixture = first.RequireFixture(id);
            var secondFixture = second.RequireFixture(id);
            Require(firstFixture != secondFixture, $"The two stations share live fixture '{id}'.");
            Require(first.IsAncestorOf(firstFixture) && second.IsAncestorOf(secondFixture),
                $"Fixture '{id}' resolved outside its owning station.");
        }
        var firstBeacon = first.RequireFixture<LighthouseBeacon>(coast.BeaconFixture);
        var secondBeacon = second.RequireFixture<LighthouseBeacon>(coast.BeaconFixture);
        bool initialPower = secondBeacon.Powered;
        firstBeacon.Powered = !initialPower;
        Require(firstBeacon.Powered != initialPower && secondBeacon.Powered == initialPower,
            "Changing one beacon's power affected its counterpart.");
    }

    private static void CheckMaterialsAndTides(WatchStation first, WatchStation second)
    {
        var firstSea = first.Ocean.Sea;
        var secondSea = second.Ocean.Sea;
        var firstWater = firstSea.MaterialOverride as ShaderMaterial;
        var secondWater = secondSea.MaterialOverride as ShaderMaterial;
        Require(firstWater != null && secondWater != null && firstWater != secondWater,
            "Each WATCH ocean needs its own live shader material.");
        firstSea.SetTideLevel(HighTide);
        secondSea.SetTideLevel(LowTide);
        Require(firstSea.TideLevel == HighTide && secondSea.TideLevel == LowTide, "The two stations shared a tidal override.");
        Require(firstWater.GetShaderParameter("u_TideLevel").AsSingle() == HighTide &&
            secondWater.GetShaderParameter("u_TideLevel").AsSingle() == LowTide,
            "A station's tide updated the wrong shader material.");
        float firstDepth = BerthDepthAtDatum(first), secondDepth = BerthDepthAtDatum(second);
        Require(Mathf.Abs(firstDepth - secondDepth) <= BerthDepthToleranceMeters,
            $"The relocated station sampled berth depth {secondDepth:F6} m, expected {firstDepth:F6} m.");
        firstSea.ResumeClockTide();
        secondSea.ResumeClockTide();
    }

    private static float BerthDepthAtDatum(WatchStation station)
    {
        var world = station.ToGlobal(SupplyBerthSounding);
        var sea = station.Ocean.Sea;
        return sea.MeanDepthAt(new(world.X, world.Z)) - sea.TideLevel;
    }

    private async Task CheckClocks(IslandClock first, IslandClock second)
    {
        Require(first != second && first.Hour == FirstArrivalHour && second.Hour == SecondArrivalHour,
            "Each station must start with its own clock and arrival hour.");
        SetRate(first, PausedRate);
        SetRate(second, SecondClockRate);
        await Frames();
        Require(first.Hour == FirstArrivalHour && first.RateMultiplier == PausedRate &&
            second.Hour > SecondArrivalHour && second.RateMultiplier == SecondClockRate,
            "The paused and running clocks advanced together.");
    }

    private async Task CheckWindSources(WatchStation station, WatchStation neighbour)
    {
        var wind = station.Ocean.Wind;
        var source = new Marker3D();
        station.AddChild(source);
        wind.BindIsland(station, station.Coast.WindObstacle, wind.TowerRadius, wind.TowerHeight, [source]);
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

    private async Task<Receiver> CheckReceiverTransfer(WatchStation first, WatchStation second)
    {
        SetWind(first, FirstWind);
        SetWind(second, SecondWind);
        var receiver = new Receiver();
        first.AddChild(receiver);
        await Frames();
        CheckReceiver(receiver, FirstWind, PausedRate, 1, "Registering with the first station");
        receiver.Reparent(second);
        await Frames();
        CheckReceiver(receiver, SecondWind, SecondClockRate, 2, "Transferring to the second station");
        SetWind(first, ChangedWind);
        SetRate(first.Clock, MovedReceiverRate);
        await Frames();
        CheckReceiver(receiver, SecondWind, SecondClockRate, 2, "Updating the previous station");
        SetWind(second, ChangedWind);
        SetRate(second.Clock, MovedReceiverRate);
        await Frames();
        CheckReceiver(receiver, ChangedWind, MovedReceiverRate, 3, "Updating the owning station");
        return receiver;
    }

    private async Task CheckAfterUnload(WatchStation station, Receiver receiver, LighthouseBeacon beacon)
    {
        Require(beacon.IsInsideTree() && station.RequireFixture<LighthouseBeacon>(station.Coast.BeaconFixture) == beacon,
            "Unloading one station invalidated the other station's fixture.");
        SetWind(station, SecondWind);
        SetRate(station.Clock, SecondClockRate);
        await Frames();
        CheckReceiver(receiver, SecondWind, SecondClockRate, 4, "Updating the surviving station");
    }

    private static void CheckReceiver(Receiver receiver, HorizontalWind wind, float rate, int updates, string action)
    {
        Require(receiver.Wind == wind && receiver.WindChanges == updates &&
            receiver.EnvironmentRate == rate && receiver.RateChanges == updates,
            $"{action} should give wind {wind} and rate {rate:g} with {updates} updates each. " +
            $"Received wind {receiver.Wind} ({receiver.WindChanges}), rate {receiver.EnvironmentRate:g} ({receiver.RateChanges}).");
    }

    private static void SetRate(IslandClock clock, float rate) =>
        Require(clock.SetRateMultiplier(rate) == Error.Ok, $"Station refused playback rate {rate:g}.");

    private static void SetWind(WatchStation station, HorizontalWind wind) =>
        station.Ocean.SetWindOverride(wind.FromDegrees, wind.Speed);

    private async Task Frames()
    {
        for (int i = 0; i < ScopeUpdateFrames; i++) await ToSignal(this, SignalName.ProcessFrame);
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
