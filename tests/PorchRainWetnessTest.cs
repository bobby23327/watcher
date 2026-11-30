using Godot;
using System;
using System.Threading.Tasks;

public partial class PorchRainWetnessTest : AsyncSceneTest
{
    private const float HeavyRain = 65f;
    private const float DrivingWind = 18f;
    private const float OppositeBearing = 180f;
    private const int CenterColumn = 8;
    private const int CoveredRow = 5;
    private const int ExposedRow = 14;
    private WatchStation _station;
    private SurfaceRain _surface;
    private WindowTowerSite _site;
    private MeshInstance3D _pavingMesh;
    private ShaderMaterial _paving;
    private ShaderMaterial _threshold;

    protected override async Task RunTest()
    {
        _station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        _surface = _station.GetNode<SurfaceRain>("SurfaceRain");
        _station.Coast.WeatherSystem.SetRainUpgrade(RainUpgradeFeatures.PorchWetness);
        Root.AddChild(_station);
        _station.Clock.SetProcess(false);
        _surface.SetProcess(false);
        await ToSignal(this, SignalName.ProcessFrame);
        _site = _station.GetNode<WindowTowerSite>(WindowStationRegions.SummitPath);
        Step(0);
        CheckMaterialScope();
        CheckRoofAndDrying();
        CheckDoorAndPause();
        CheckWindReversal();
        CheckStationMove();
        CheckRemoval();
        _station.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print("WATCH porch rain passed: surveyed cover, moving door, saturation, pause, station movement and local materials.");
        Quit();
    }

    private void CheckMaterialScope()
    {
        var island = (WindowStationIsland)_station.Coast.Island;
        _pavingMesh = island.PorchPaving;
        _paving = (ShaderMaterial)_pavingMesh.MaterialOverride;
        var detail = _site.PorchDetail.GetNode<Node3D>(StationDetailModel.ModelName);
        var mesh = PorchRainMaterials.RequireOnlyMesh(detail);
        int slot = PorchRainMaterials.ThresholdSlot(mesh);
        _threshold = (ShaderMaterial)mesh.GetActiveMaterial(slot);
        var map = WetnessMap(_paving) as ImageTexture;
        Require(map != null && map == WetnessMap(_threshold) &&
            map.GetWidth() == PorchRainWetness.Side && map.GetHeight() == PorchRainWetness.Side,
            "The approach and threshold must share one local wetness texture.");
        Require(WetnessMap(GD.Load<ShaderMaterial>("res://world/island/materials/masonry.tres")) == null &&
            WetnessMap(mesh.Mesh.SurfaceGetMaterial(slot)) == null,
            "A porch material uploaded wetness to a shared resource.");
    }

    private void CheckRoofAndDrying()
    {
        _site.PorchDoor.Rotation = Vector3.Zero;
        Rain(0, HeavyRain);
        Step(22);
        var exposed = State(ExposedRow);
        Require(State(CoveredRow) == Vector2I.Zero && exposed.X > 225 && exposed.Y > 128,
            $"Vertical rain did not distinguish the arch from the exposed approach: {State(CoveredRow)}, {exposed}.");
        Rain(0, 0);
        Step(12);
        var draining = State(ExposedRow);
        Require(draining.X > 0 && draining.X < exposed.X && draining.Y > 0 && draining.Y < exposed.Y,
            "Soaked pavers must retain moisture while draining after rain stops.");
        Step(86);
        Require(State(ExposedRow) == Vector2I.Zero, "The exposed approach did not finish drying.");
    }

    private void CheckDoorAndPause()
    {
        Rain(DrivingWind, HeavyRain);
        Step(20);
        Require(State(CoveredRow) == Vector2I.Zero, "The closed door did not intercept wind-driven rain.");
        _site.PorchDoor.Rotation = new Vector3(0, PorchPressureDoor.OpenAngle, 0);
        Step(20);
        var doorway = State(CoveredRow);
        Require(doorway.X > 200 && doorway.Y > 100, $"The open doorway did not admit wind-driven rain: {doorway}.");
        _site.PorchDoor.Rotation = Vector3.Zero;
        SetRate(0);
        Step(50);
        Require(State(CoveredRow) == doorway, "The door moved while clock playback was paused.");
        CheckPresentationToggle();
        SetRate(1);
        Step(15);
        var shadedAgain = State(CoveredRow);
        Require(shadedAgain.X > 0 && shadedAgain.X < doorway.X && shadedAgain.Y < doorway.Y,
            "Turning the leaf must dry the old shadow gradually.");
    }

    private void CheckPresentationToggle()
    {
        var before = _surface.PorchWetness.PackedState.ToArray();
        _surface.SetPorchWetnessEnabled(false);
        _surface.SetPorchWetnessEnabled(false);
        Require(WetnessMap(_paving) == null && WetnessMap(_threshold) == null,
            "Disabling the trial must disconnect both local shader bindings.");
        Require(_pavingMesh.MaterialOverride == null && _pavingMesh.GetActiveMaterial(0) is StandardMaterial3D,
            "Disabling the trial must restore the original approach finish.");
        _surface.SetPorchWetnessEnabled(true);
        _surface.SetPorchWetnessEnabled(true);
        CheckMaterialScope();
        Require(_surface.PorchWetness.PackedState.SequenceEqual(before) && WetnessMap(_paving) != null,
            "Re-enabling the trial while paused must retain the previous map.");
    }

    private void CheckWindReversal()
    {
        _site.PorchDoor.Rotation = new Vector3(0, PorchPressureDoor.OpenAngle, 0);
        Rain(DrivingWind, HeavyRain);
        Step(22);
        var windward = State(CoveredRow);
        Rain(DrivingWind, HeavyRain, OppositeBearing);
        Step(15);
        var leeward = State(CoveredRow);
        Require(windward.X > 200 && leeward.X > 0 && leeward.X < windward.X && leeward.Y < windward.Y,
            $"Reversing the wind with the door open did not let the old wet boundary drain: {windward}, {leeward}.");
        _site.PorchDoor.Rotation = Vector3.Zero;
    }

    private void CheckStationMove()
    {
        SetRate(0);
        var before = _surface.PorchWetness.PackedState.ToArray();
        var mapping = PatchFromPaving();
        _station.GlobalTransform = new Transform3D(new Basis(Vector3.Up, 0.78f), new Vector3(700, 0, 1200));
        Step(30);
        Require(_surface.PorchWetness.PackedState.SequenceEqual(before) && PatchFromPaving() == mapping,
            "Moving the station shifted the frozen paving history.");
        SetRate(1);
        Rain(0, 0);
        Step(90);
        Rain(DrivingWind, HeavyRain);
        Step(22);
        Require(State(CoveredRow) == Vector2I.Zero && State(ExposedRow).X > 225,
            "The wet boundary shifted after moving the station.");
    }

    private void CheckRemoval()
    {
        _station.RemoveChild(_site);
        Require(_surface.PorchWetness == null && WetnessMap(_paving) == null && WetnessMap(_threshold) == null,
            "Removing the summit must release the porch field and both materials.");
        _station.AddChild(_site);
        Step(0);
        CheckMaterialScope();
        Require(_surface.PorchWetness != null && State(ExposedRow) == Vector2I.Zero && WetnessMap(_threshold) != null,
            "Re-entering the summit must start a new empty and correctly bound porch field.");
    }

    private void Rain(float speed, float rate, float bearingOffset = 0f)
    {
        var exterior = _site.PorchRainOrigin.GlobalBasis.Z;
        float bearing = Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(exterior.X, -exterior.Z)) + bearingOffset, 360f);
        _station.Ocean.SetConditions(new AirConditions(bearing, speed, rate));
    }

    private void SetRate(double rate) =>
        Require(_station.Clock.SetRateMultiplier(rate) == Error.Ok, "Cannot set test playback rate.");

    private void Step(double seconds)
    {
        _station.Clock._Process(seconds);
        _surface._Process(0);
    }

    private Vector2I State(int row)
    {
        int offset = (row * PorchRainWetness.Side + CenterColumn) * 2;
        var bytes = _surface.PorchWetness.PackedState;
        return new(bytes[offset], bytes[offset + 1]);
    }

    private Transform3D PatchFromPaving()
    {
        using var value = _paving.GetShaderParameter("porch_from_model");
        return value.AsTransform3D();
    }

    private static GodotObject WetnessMap(Material source)
    {
        if (source is not ShaderMaterial material) return null;
        using var value = material.GetShaderParameter("porch_wetness_map");
        return value.AsGodotObject();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
