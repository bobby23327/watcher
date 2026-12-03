using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageSeaContinuity : AsyncSceneTest
{
    private const float ToleranceMeters = 0.002f;
    private const float ReferenceWaveSeconds = 31.375f;
    private const float ScriptedRainRate = 65f;
    private const int CrestObservationFrames = 300;
    private const double CrestObservationStep = 1d / 30d;
    private static readonly Vector2 FarSurvey = new(6144f, -5632f);
    private static readonly Vector2 Shift = new(6144f, -5632f);
    private static readonly Vector2 HullPoint = FarSurvey + new Vector2(15.25f, 6.75f);

    protected override async Task RunTest()
    {
        var station = new Node3D();
        var sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        var observer = new Camera3D { Position = EnginePoint(FarSurvey, 3f) };
        station.AddChild(sea);
        Root.AddChild(station);
        Root.AddChild(observer);
        observer.MakeCurrent();
        sea.SetProcess(false);
        sea.EnableVoyage();
        var chart = VoyageChart.Load();
        sea.ConfigureVoyageSoundings(chart.DepthAt);
        sea.SetTideLevel(0.3f);
        sea.RestoreVoyageWaveTime(ReferenceWaveSeconds);
        sea._Process(0);
        CheckOpenWater(sea);
        CheckVoyageSoundings(sea, chart, Vector2.Zero);
        if (RenderingServer.GetRenderingDevice() != null)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        CheckRebase(station, observer, sea);
        CheckVoyageSoundings(sea, chart, Shift);
        await CheckOffshoreDetail(station, sea, observer);
        observer.Free();
        station.Free();
        CheckWeatherRebase();
        CheckShelfCache();
        GD.Print("Open-water phase, coast suspension, and local weather survive voyage origin shifting.");
        Quit();
    }

    private async Task CheckOffshoreDetail(Node3D station, Ocean sea, Camera3D observer)
    {
        var front = sea.GetNode<CrestFronts>("CrestFronts");
        var spray = sea.GetNode<Spindrift>("Spindrift");
        var surf = sea.GetNode<Surf>("Surf");
        var location = FarSurvey + new Vector2(-1f, 13f);
        observer.Position = EnginePoint(location - Shift, 3f);
        sea.SetSeaState(Vector2.Right);
        sea.SetAirVelocity(Vector2.Right * AirConditions.GaleSpeed);
        int crestCount = 0;
        for (int frame = 0; frame < CrestObservationFrames; frame++)
        {
            sea._Process(CrestObservationStep);
            crestCount = Math.Max(crestCount, front.Multimesh.VisibleInstanceCount);
        }
        Require(crestCount > 0, "A far-away storm never produced local crest geometry.");
        Require(spray.Emitting && spray.AmountRatio < 1f, "Offshore spray did not follow the observer under its reduced budget.");
        Require(!surf.Visible && front.GetNode<MultiMeshInstance3D>("BeachRollers").Multimesh.VisibleInstanceCount == 0,
            "The offshore camera enabled shoreline breakers.");
        var water = (ShaderMaterial)sea.MaterialOverride;
        var domain = water.GetShaderParameter("crest_front_domain").AsVector4();
        Require(new Vector2(domain.X, domain.Y).DistanceTo(location) < 90f, "The crest mask did not cover the offshore observer.");
        CheckLiveCrestRebase(station, sea, observer, front, water);
        if (RenderingServer.GetRenderingDevice() != null) await VerifyCrestMaskOnGpu(water);
        sea.SetSeaState(Vector2.Down);
        sea._Process(CrestObservationStep);
        Require(!spray.Emitting && front.Multimesh.VisibleInstanceCount == 0, "Dead calm left offshore spray or crests active.");
        GD.Print($"Offshore wave detail reached {crestCount} tracked crests beside a rebased observer.");
    }

    private async Task VerifyCrestMaskOnGpu(ShaderMaterial water)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var mask = water.GetShaderParameter("crest_front_field").As<Texture2D>().GetImage();
        Require(Array.Exists(mask.GetData(), value => value != 0), "The offshore crests never reached the GPU mask.");
    }

    private static void CheckLiveCrestRebase(Node3D station, Ocean sea, Camera3D observer, CrestFronts front, ShaderMaterial water)
    {
        var offset = new Vector2(VoyageChart.SectorMeters * 2f, 0f);
        var domain = water.GetShaderParameter("crest_front_domain").AsVector4();
        int visible = front.Multimesh.VisibleInstanceCount;
        Require(visible > 0, "The live rebase did not start with visible sea crests.");
        station.Position -= EnginePoint(offset, 0f);
        observer.Position -= EnginePoint(offset, 0f);
        sea.SetVoyageOrigin(Shift + offset);
        sea._Process(0);
        Require(front.Multimesh.VisibleInstanceCount == visible && front.LastResetReason == CrestFronts.ResetReason.None,
            "Origin shifting reset the active offshore crests.");
        Require(water.GetShaderParameter("crest_front_domain").AsVector4() == domain,
            "Origin shifting moved the active offshore crest mask.");
    }

    private static void CheckShelfCache()
    {
        var chart = VoyageChart.Load();
        var template = chart.Coasts[1];
        var sectors = new VoyageShelfSectors();
        var shelves = new VoyageCoastDepth[VoyageShelfSectors.TextureCapacity + 1];
        for (int i = 0; i < shelves.Length; i++)
        {
            var center = new Vector2(-1024f * i, 0f);
            shelves[i] = new(new VoyageCoastDefinition { Id = $"shelf_{i}", Center = center,
                Shoreline = template.Shoreline, DepthProfile = template.DepthProfile });
            sectors.Register(shelves[i]);
            Require(sectors.TryVisibleShelf(center, out var visible) && ReferenceEquals(visible, shelves[i]), "Shelf sector returned the wrong coast.");
            Near(sectors.DepthAt(center), shelves[i].Sample(center));
        }
        Require(!sectors.TryVisibleShelf(new Vector2(0f, 1000f), out _), "Open sea acquired a shoreline texture.");
        var first = sectors.TextureFor(shelves[0]);
        var second = sectors.TextureFor(shelves[1]);
        for (int i = 2; i < VoyageShelfSectors.TextureCapacity; i++) sectors.TextureFor(shelves[i]);
        Require(ReferenceEquals(first, sectors.TextureFor(shelves[0])), "Revisiting a shelf did not reuse its texture.");
        sectors.TextureFor(shelves[^1]);
        Require(ReferenceEquals(first, sectors.TextureFor(shelves[0])) && !ReferenceEquals(second, sectors.TextureFor(shelves[1])),
            "The shelf cache did not evict the least recently used texture.");
        Require(sectors.CachedTextures == VoyageShelfSectors.TextureCapacity, "The shelf cache exceeded its fixed capacity.");
    }

    private static void CheckOpenWater(Ocean sea)
    {
        var surf = sea.GetNode<Surf>("Surf");
        Require(!surf.Visible, "The distant main-island spray was still active offshore.");
        Near(sea.MeanVoyageDepthAt(HullPoint), CoastalBathymetry.OffshoreDepthM + sea.TideLevel);
        float height = sea.SampleVoyageHeight(HullPoint);
        Require(Mathf.Abs(height - sea.TideLevel) < 5f, "The offshore horizon rise became a physical wall of water.");
        sea.RestoreVoyageWaveTime(ReferenceWaveSeconds + 9f);
        Require(Mathf.Abs(sea.SampleVoyageHeight(HullPoint) - height) > 0.01f, "Seeking did not advance the FFT phase.");
        sea.RestoreVoyageWaveTime(ReferenceWaveSeconds);
        Near(sea.SampleVoyageHeight(HullPoint), height);
        CheckLongRunningWaveClock(sea);
    }

    private static void CheckLongRunningWaveClock(Ocean sea)
    {
        const int FrameRate = 60;
        const int DurationSeconds = 2;
        const float DaySeconds = 86400f;
        const float FirstFrozenSecondAt60Hz = 1 << 19;
        float initial = sea.VoyageWaveSeconds;
        foreach (float start in new[] { DaySeconds, FirstFrozenSecondAt60Hz })
        {
            sea.RestoreVoyageWaveTime(start);
            for (int frame = 0; frame < DurationSeconds * FrameRate; frame++)
                sea._Process(1d / FrameRate);
            float elapsed = sea.VoyageWaveSeconds - start;
            GD.Print($"Voyage wave clock at {start:F0} s advanced {elapsed:F4} s over {DurationSeconds} s.");
            Require(elapsed == DurationSeconds, "Accumulated wave time did not match the simulated duration.");
        }
        sea.RestoreVoyageWaveTime(initial);
    }

    private static void CheckRebase(Node3D station, Camera3D observer, Ocean sea)
    {
        var before = sea.SampleVoyageDrift(HullPoint);
        float rendered = sea.SampleRenderedHeight(HullPoint);
        station.Position -= EnginePoint(Shift, 0f);
        observer.Position -= EnginePoint(Shift, 0f);
        sea.SetVoyageOrigin(Shift);
        sea._Process(0);
        var after = sea.SampleVoyageDrift(HullPoint - Shift);
        Near(after.Height, before.Height);
        Near(after.Velocity.DistanceTo(before.Velocity), 0f);
        Near(sea.SampleRenderedHeight(HullPoint - Shift), rendered);
        observer.Position = EnginePoint(-Shift, 3f);
        sea._Process(0);
        Require(sea.GetNode<Surf>("Surf").Visible, "Returning to the main coast did not restore its spray.");
    }

    private static void CheckVoyageSoundings(Ocean sea, VoyageChart chart, Vector2 origin)
    {
        var home = chart.HomeBerth.Boat;
        var localHome = sea.ToCoastXZ(new Vector2(home.X, home.Z) - origin);
        Near(sea.SampleWadingColumn(localHome).Bed, -sea.TerrainSurvey.ShoreProfile(localHome, 0f).Depth);
        var kittiwake = chart.Coasts.Single(coast => coast.Id == "kittiwake");
        Require(sea.MeanVoyageDepthAt(kittiwake.Center - origin) < 0f, "A dry remote island was treated as sea.");
        foreach (var berth in chart.Berths)
        {
            if (berth.Id == chart.HomeBerth.Id) continue;
            var chartPoint = new Vector2(berth.Boat.X, berth.Boat.Z);
            float depth = chart.DepthAt(chartPoint);
            Require(float.IsFinite(depth), $"The {berth.Id} berth is outside its chart sounding.");
            var point = chartPoint - origin;
            var coast = sea.ToCoastXZ(point);
            Require(!sea.TerrainSurvey.Bounds.HasPoint(coast), $"The {berth.Id} berth is not outside the home survey.");
            float bed = sea.SampleWadingColumn(coast).Bed;
            Require(Mathf.Abs(bed + depth) < ToleranceMeters,
                $"Pressure water at {berth.Id} used bed {bed:F3} m, expected {-depth:F3} m.");
            Near(sea.MeanVoyageDepthAt(point), depth + sea.TideLevel);
        }
    }

    private static Vector3 EnginePoint(Vector2 horizontal, float height) => new(horizontal.X, height, horizontal.Y);

    private void CheckWeatherRebase()
    {
        var weather = GD.Load<PackedScene>("res://world/weather/weather.tscn").Instantiate<Weather>();
        Root.AddChild(weather);
        weather.Sea.EnableVoyage();
        CheckWallFormation(weather);
        using var cell = weather.SpawnStormCell(WeatherCellKind.Thundershower, FarSurvey, 80f, 3175, StormCellStart.Mature);
        var area = WeatherArea.Circle(HullPoint, 12f, 4f);
        using var influence = weather.AddInfluence(new(area, 60f, rain: RainInfluence.Override(ScriptedRainRate), fadeInSeconds: 0));
        var station = EnginePoint(FarSurvey, 3f);
        weather.StartCloudWall(2300f, 8f, 729);
        float wallDistance = weather.CloudWallDistanceAt(station);
        var wallFront = weather.Atmosphere.Clouds.GetShaderParameter("cloud_wall_front").AsVector4();
        float rain = weather.RainRateAt(station);
        Require(rain > 0f, "The test storm has no rain at its centre.");
        Near(weather.RainRateAt(EnginePoint(HullPoint, 3f)), ScriptedRainRate);
        weather.Position -= EnginePoint(Shift, 0f);
        weather.SetVoyageOrigin(Shift);
        Near(weather.CloudWallDistanceAt(station - EnginePoint(Shift, 0f)), wallDistance);
        var rebasedWall = weather.Atmosphere.Clouds.GetShaderParameter("cloud_wall_front").AsVector4();
        Near((wallFront.Z - rebasedWall.Z) * 1000f, new Vector2(wallFront.X, wallFront.Y).Dot(Shift));
        var motion = weather.Atmosphere.Clouds.GetShaderParameter("cloud_wall_motion").AsVector4();
        Near(motion.X * 1000f, Shift.X);
        Near(motion.Y * 1000f, Shift.Y);
        Near(weather.RainRateAt(EnginePoint(FarSurvey - Shift, 3f)), rain);
        Near(weather.RainRateAt(EnginePoint(HullPoint - Shift, 3f)), ScriptedRainRate);
        weather.Free();
    }

    private static void CheckWallFormation(Weather weather)
    {
        var behind = weather.GlobalPosition - EnginePoint(weather.Conditions.Heading * 5000f, 0);
        var initialAir = weather.SampleAt(behind);
        weather.StartCloudWall(2200f, 8f, 73);
        Require(weather.CloudWallDistanceAt(behind) < -1000f && weather.CloudWallStrength == 0f,
            "A positive-distance wall must start clear even inside its future offshore footprint.");
        Near(weather.CloudWallCoverAt(behind), 0f);
        Require(weather.SampleAt(behind) == initialAir, "The offshore probe received the full gale the moment the wall started.");
        var saved = weather.CaptureCloudWall();
        CheckWallChargeBuilds(weather);
        weather.RestoreCloudWall(saved with { AgeSeconds = saved.FormationSeconds * 0.5 });
        Near(weather.CloudWallStrength, 0.5f);
        Near(weather.CloudWallCoverAt(behind), 0.5f);
        Near(weather.Atmosphere.Clouds.GetShaderParameter("cloud_wall_front").AsVector4().W, 0.5f);
        var half = weather.CaptureCloudWall();
        weather.RestoreCloudWall(half);
        Near(weather.CloudWallCoverAt(behind), 0.5f);
        weather.RestoreCloudWall(half with { FormationSeconds = 0d });
        Near(weather.CloudWallCoverAt(behind), 1f);
        weather.ClearCloudWall();
    }

    private static void CheckWallChargeBuilds(Weather weather)
    {
        int strikes = 0;
        void CountStrike(Vector3 source, int sequence) => strikes++;
        weather.LightningDischarged += CountStrike;
        weather._Process(25d);
        weather.LightningDischarged -= CountStrike;
        Require(strikes == 0 && weather.CloudWallStrength is > 0 and < 0.5f,
            "The first offshore rain veil discharged before its convective charge built up.");
    }

    private static void Near(float actual, float expected) =>
        Require(float.IsFinite(actual) && Mathf.Abs(actual - expected) <= ToleranceMeters, $"Expected {expected} m, got {actual} m.");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
