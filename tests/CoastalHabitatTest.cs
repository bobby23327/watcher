using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class CoastalHabitatTest : AsyncSceneTest
{
    private enum HabitatSite { FormerWatch, Kittiwake }

    private const string Artifacts = "res://.godot/coastal-habitat";
    private const string KittiwakeReliefMaterial = "res://world/ecology/kittiwake/reef.tres";
    private const double DaylightHour = 9.75, AfternoonPatrolHour = 15.25;
    private readonly Camera3D _camera = new();
    private WatchStation _station;
    private HabitatMotion _dressing;
    private Ocean _sea;
    private Vector3 _colony, _colonyEye, _pier, _pierEye, _sunlit, _sunlitEye;
    private float _sunScore = float.NegativeInfinity;
    private float _nearScore = float.PositiveInfinity, _pierScore = float.PositiveInfinity;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new InvalidOperationException("Use Forward+ to verify instance buffers.");
        Root.HdrOutputRequested = false;
        Root.AddChild(_camera);
        _camera.MakeCurrent();
        LoadFormerVisit();
        SetCaptureHour(DaylightHour);
        await Frames(4);
        VerifyDistribution(_dressing, HabitatSite.FormerWatch);
        VerifyReef();
        if (DirAccess.MakeDirRecursiveAbsolute(Artifacts) != Error.Ok) throw new InvalidOperationException("Cannot create capture directory.");
        await CaptureTides();
        if (OS.GetCmdlineUserArgs().Contains("--profile")) await Profile();
        GD.Print("Coastal habitat regression passed.");
        Quit();
    }

    private void LoadFormerVisit()
    {
        var visit = GD.Load<PackedScene>("res://game/island_visit.tscn").Instantiate<IslandVisit>();
        var currentStation = visit.GetNode<WatchStation>("WatchStation");
        int stationIndex = currentStation.GetIndex();
        currentStation.Free();
        _station = FormerWatchStation.Create();
        _station.InitialPreset = WeatherPreset.SeaBreeze;
        _dressing = _station.GetNodeOrNull<HabitatMotion>("BasaltIsland/CoastalHabitat")
            ?? throw new InvalidOperationException("Former WATCH needs its baked coastal habitat.");
        visit.AddChild(_station);
        visit.MoveChild(_station, stationIndex);
        Root.AddChild(visit);
        _sea = _station.Ocean.Sea;
        _camera.Compositor = visit.BaseCompositor;
    }

    private void VerifyReef()
    {
        var reef = GD.Load<PackedScene>("res://world/voyage/island/kittiwake_coast.tscn").Instantiate<Node3D>();
        try
        {
            reef.Position = new(300, 0, -500);
            var rock = reef.GetNode("BakedCoastalRelief");
            var mesh = rock as MeshInstance3D ?? rock.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>().First();
            // Skylight binds its atlas to a scene-local copy of the imported finish when the reef enters the tree.
            if (mesh.GetActiveMaterial(0) is not ShaderMaterial { Shader: { } shader } source || source.ResourcePath != KittiwakeReliefMaterial)
                throw new InvalidOperationException("Kittiwake relief needs its authored reef material.");
            Root.AddChild(reef);
            VerifyReefClimate(mesh, shader);
            VerifyDistribution(reef.GetNode<HabitatMotion>("CoastalHabitat"), HabitatSite.Kittiwake);
        }
        finally { reef.Free(); }
    }

    private static void VerifyReefClimate(MeshInstance3D mesh, Shader shader)
    {
        if (mesh.GetActiveMaterial(0) is not ShaderMaterial material || material.Shader != shader ||
            material.GetShaderParameter("habitat_climate").As<Texture2D>()?.ResourcePath != "res://world/ecology/kittiwake/climate.png" ||
            material.GetShaderParameter("habitat_moss").As<Texture2D>()?.ResourcePath != "res://world/ecology/kittiwake/moss.png")
            throw new InvalidOperationException("Streamed relief did not bind its island climate and moss fields.");
    }

    private void VerifyDistribution(HabitatMotion root, HabitatSite site)
    {
        var counts = new Dictionary<HabitatSpecies, int>();
        var vegetation = new List<float>();
        foreach (var batch in root.GetChildren().Cast<MultiMeshInstance3D>())
        {
            var kind = Enum.Parse<HabitatSpecies>(batch.Name.ToString().Split('_')[0]);
            var multi = batch.Multimesh;
            counts[kind] = counts.GetValueOrDefault(kind) + multi.InstanceCount;
            for (int i = 0; i < multi.InstanceCount; i++)
            {
                var t = multi.GetInstanceTransform(i);
                var data = multi.GetInstanceCustomData(i);
                if (!t.IsFinite() || t.Basis.Determinant() <= 0 || Math.Abs(data.G - t.Origin.Y) > 0.025f)
                    throw new InvalidOperationException($"Invalid attachment on {batch.Name} at {t.Origin}.");
                if (kind == HabitatSpecies.Grass) vegetation.Add(data.R);
                if (site == HabitatSite.FormerWatch && kind == HabitatSpecies.Barnacle) CheckColony(t, data.B);
                if (site == HabitatSite.FormerWatch && kind is HabitatSpecies.Starfish or HabitatSpecies.Urchin) CheckPool(t.Origin);
            }
        }
        GD.Print($"{root.GetParent().Name} habitat: {string.Join(", ", counts.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}"))}");
        if (site == HabitatSite.FormerWatch && Enum.GetValues<HabitatSpecies>().Any(kind => !counts.ContainsKey(kind)))
            throw new InvalidOperationException("Missing station species: " + string.Join(", ", Enum.GetValues<HabitatSpecies>().Except(counts.Keys)));
        if (vegetation.Count == 0 || vegetation.Max() - vegetation.Min() < 0.25f)
            throw new InvalidOperationException("Vegetation needs both sheltered and wind-exposed sites.");
    }

    private void CheckPool(Vector3 p)
    {
        var grid = _sea.Survey.TidalGrid;
        var cell = (Vector2I)((SiteLayout.Horizontal(p) - grid.Bounds.Position) / grid.CellMeters).Floor();
        var pit = _sea.Survey.TidalBarriers.GetPixelv(cell);
        if (pit.G <= 0 || Mathf.Abs(_sea.Survey.TidalTerrain.GetPixelv(cell).R - p.Y) > 0.01f)
            throw new InvalidOperationException($"Pool animal lost its surveyed bed at {p}.");
    }

    private void CheckColony(Transform3D pose, float lift)
    {
        var p = pose.Origin;
        float relative = p.Y - lift * _sea.OffshoreRiseMeters;
        if (relative < -0.65f || relative > 1.5f) throw new InvalidOperationException($"Shell escaped its local midshore at {p}.");
        var normal = pose.Basis.Y.Normalized();
        if (Mathf.Abs(normal.Y) > 0.47f) return;
        var outwards = new Vector3(normal.X, 0, normal.Z).Normalized();
        var eye = p + outwards * 3.8f + Vector3.Up * 1.9f;
        if (lift > 0.55f)
        {
            float score = p.DistanceTo(new Vector3(-112, 16, -88));
            if (score < _pierScore) { _pierScore = score; _pier = p; _pierEye = eye; }
            return;
        }
        PickDaylightFace(p, normal, eye);
        float distance = p.DistanceTo(new Vector3(26, 0.34f, 12));
        if (distance >= _nearScore || _sea.TerrainSurvey.ShoreProfile(SiteLayout.Horizontal(eye), 0).Depth < 0.90f) return;
        var clear = _sea.TerrainSurvey.ShoreProfile(SiteLayout.Horizontal(p + outwards * 1.35f), 0);
        if (clear.Depth < 0.25f) return;
        _nearScore = distance; _colony = p; _colonyEye = eye;
    }

    private void PickDaylightFace(Vector3 p, Vector3 normal, Vector3 eye)
    {
        var towardSun = _station.Clock.SunDirection();
        float score = normal.Dot(towardSun) - 0.002f * p.DistanceTo(new Vector3(4, 0.40f, 26));
        if (score <= _sunScore || _sea.TerrainSurvey.ShoreProfile(SiteLayout.Horizontal(eye), 0).Depth < 1) return;
        if (_sea.TerrainSurvey.ShoreProfile(SiteLayout.Horizontal(p.Lerp(eye, 0.4f)), 0).Depth < 0.45f) return;
        _sunScore = score; _sunlit = p; _sunlitEye = eye;
    }

    private async Task CaptureTides()
    {
        if (!float.IsFinite(_nearScore) || !float.IsFinite(_pierScore)) throw new InvalidOperationException("Missing a seaward view of the rock or pier waterline.");
        await Capture("breakwater", _pierEye, _pier, -0.9f);
        await Capture("outer-reef-low", _colonyEye, _colony, -0.9f);
        await Capture("outer-reef-high", _camera.Position, _colony, 0.9f);
        if (!float.IsFinite(_sunScore)) throw new InvalidOperationException("Missing a daylit coastal face.");
        await Capture("daylit-basalt", _sunlitEye, _sunlit + Vector3.Up * 0.55f, -0.9f);
        await Capture("harbour-lee", new(5, 2.0f, 29), new(1, 0.4f, 24), -0.65f);
        SetCaptureHour(AfternoonPatrolHour);
        await Capture("coast-patrol", _colony + (_colonyEye - _colony) * 2.4f + Vector3.Up * 1.5f,
            _colony + Vector3.Up * 1.6f, -0.9f);
        SetCaptureHour(DaylightHour);
        await CaptureRockAndSand();
        await Capture("pool-floor", new(-15.5f, 1.84f, 32.5f), new(-15.5f, -0.55f, 30.5f), -0.9f);
        if (_station.SetWeather(WatchStation.SeaState.Squall) != Error.Ok) throw new InvalidOperationException("Cannot select storm.");
        _sea.SetSeaState(Vector2.Right);
        await Capture("outer-reef-squall", _colonyEye, _colony, 0.4f);
    }

    private async Task CaptureRockAndSand()
    {
        var seaward = (_colonyEye - _colony) * new Vector3(1, 0, 1);
        var offshore = _colony + seaward * 5.1f;
        const float boatTideM = -0.50f, eyeAboveSwellM = 3.8f;
        offshore.Y = boatTideM + eyeAboveSwellM + _sea.TerrainSurvey.OffshoreRiseAt(SiteLayout.Horizontal(offshore), _sea.OffshoreRiseMeters);
        await Capture("offshore-moss", offshore, _colony + Vector3.Up * 6.0f, boatTideM);
        await Capture("exposed-sand", new(-12, 2.9f, 28.8f), new(-9, 0.55f, 25.0f), -0.90f);
        var shore = _colony + seaward * 1.45f;
        var bed = -_sea.TerrainSurvey.ShoreProfile(SiteLayout.Horizontal(shore), 0).Depth;
        var target = new Vector3(shore.X, bed, shore.Z);
        var eye = target + seaward * 0.62f;
        eye.Y = Mathf.Min(0.40f, bed + 1.65f);
        await Capture("submerged-shingle", eye, target, 0.95f);
    }

    private void SetCaptureHour(double hour)
    {
        var status = _station.Clock.SetHour(hour);
        if (status != Error.Ok)
            throw new InvalidOperationException($"Cannot set the capture clock to hour {hour}: {status}.");
    }

    private async Task Capture(string name, Vector3 eye, Vector3 target, float tide)
    {
        _camera.LookAtFromPosition(eye, target, Vector3.Up);
        _sea.SetTideLevel(tide);
        await Frames(20);
        using var image = SdrReferenceCapture.Read(Root);
        if (image.IsEmpty() || image.SavePng($"{Artifacts}/{name}.png") != Error.Ok)
            throw new InvalidOperationException($"Missing frame for {name}.");
    }

    private async Task Profile()
    {
        _station.ProcessMode = Node.ProcessModeEnum.Disabled;
        var rid = Root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
        foreach (bool visible in new[] { false, true })
        {
            _dressing.Visible = visible;
            await Frames(18);
            var samples = new double[60];
            for (int i = 0; i < samples.Length; i++)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                samples[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid);
            }
            Array.Sort(samples);
            GD.Print($"Habitat visible={visible}, GPU P50/P95 {samples[30]:F2}/{samples[57]:F2} ms");
        }
    }

    private async Task Frames(int frames)
    {
        for (int i = 0; i < frames; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
