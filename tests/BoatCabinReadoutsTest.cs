using Godot;
using System;

public partial class BoatCabinReadoutsTest : SceneTree
{
    private const string CabinPath = "res://game/voyage/instruments/cabin/";
    private const float Tick = 1f / 60f;
    private const float FullSpeedMps = 12f;
    private const float SpeedometerEndMps = 30f * 1852f / 3600f;
    private static readonly Vector3 Level = Vector3.Down * 9.8f;
    private static readonly BoatInstrumentReading MidScale = new(0, 0, SpeedometerEndMps / 2f, 3000, 1, 0.5f, 80, Level, Vector3.Zero);
    private BoatCabinReadouts _cabin;

    public override void _Initialize() => CallDeferred(MethodName.Run);

    private void Run()
    {
        try
        {
            _cabin = GD.Load<PackedScene>(CabinPath + "boat_cabin_readouts.tscn").Instantiate<BoatCabinReadouts>();
            Root.AddChild(_cabin);
            VerifyAtlas();
            VerifyBatchesAndScales();
            VerifyCompass();
            VerifyPendulum();
            VerifyChart();
            VerifyWavePassage();
            _cabin.Free();
            GD.Print("BoatCabinReadoutsTest passed: three color batches, five scales, north crossing, gravity, stops, chart and full-speed wave playback.");
            Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            Quit(1);
        }
    }

    private static void VerifyAtlas()
    {
        using var atlas = GD.Load<Texture2D>(CabinPath + "cabin_atlas.svg").GetImage();
        Require(atlas.GetSize() == new Vector2I(1024, 1024) && atlas.HasMipmaps(), "The shared atlas has sixteen mipmapped swatches.");
        for (int x = 64; x < 1024; x += 256)
            for (int y = 64; y < 1024; y += 256)
                Require(atlas.GetPixel(x, y).A > .9f, $"The imported atlas swatch at {x}, {y} contains pigment.");
    }

    private void VerifyBatchesAndScales()
    {
        var fittings = _cabin.GetNode<MeshInstance3D>("Geometry/Fittings");
        var glass = _cabin.GetNode<MeshInstance3D>("Geometry/CompassGlass");
        var template = _cabin.GetNode<MeshInstance3D>("Geometry/NeedleTemplate");
        var needleBatch = _cabin.GetNode<MultiMeshInstance3D>("Needles");
        Require(fittings.Visible && fittings.Mesh.GetSurfaceCount() == 1 && glass.Visible && glass.Mesh.GetSurfaceCount() == 1,
            "The cabin fittings and compass glass each have one visible surface.");
        Require(!template.Visible && needleBatch.Multimesh.InstanceCount == 5 && needleBatch.Multimesh.Mesh.GetSurfaceCount() == 1
            && fittings.MaterialOverride == needleBatch.MaterialOverride, "The five analog needles use one instanced mesh and the same atlas.");
        var data = fittings.Mesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
        for (int part = 0; part <= 4; part++)
            Require(Array.Exists(data, uv => Mathf.RoundToInt(uv.X) == part), $"The baked UV2 attribute contains part {part}.");
        _cabin.Present(MidScale, 0f);
        RequireNeedleAngles(0f);
        _cabin.Present(MidScale with { WaterSpeedMps = -SpeedometerEndMps * 1.1f, EngineRpm = 7600, VoltageScale = 1.5f, FuelFraction = 1f,
            OilTemperatureC = 160 }, 0f);
        RequireNeedleAngles(Mathf.Pi * 0.75f);
    }

    private void RequireNeedleAngles(float expected)
    {
        string[] names = ["Speed", "Tachometer", "Volts", "Fuel", "Oil"];
        for (int i = 0; i < names.Length; i++)
            RequireNeedleAngle(names[i], i, expected);
    }

    private void RequireNeedleAngle(string name, int index, float expected)
    {
        var mount = _cabin.GetNode<Node3D>($"Geometry/{name}");
        var local = mount.Basis.Inverse() * _cabin.NeedlePose(index).Basis.Y;
        Require(local.IsEqualApprox(new(Mathf.Sin(expected), Mathf.Cos(expected), 0f)),
            $"{name} points to {Mathf.RadToDeg(expected):F1} degrees on its engraved scale.");
    }

    private static void VerifyCompass()
    {
        var compass = new CabinCompass();
        float westOfNorth = Mathf.DegToRad(359f);
        float eastOfNorth = Mathf.DegToRad(1f);
        compass.Follow(westOfNorth, Mathf.DegToRad(2f), Level, 0);
        Require(Mathf.IsEqualApprox(compass.Heading, eastOfNorth), "Signed correction is applied across north.");
        compass.Follow(westOfNorth, 0, Level, 0);
        for (int i = 0; i < 65; i++)
        {
            compass.Follow(eastOfNorth, 0, Level, Tick);
            Require(Mathf.Abs(Mathf.AngleDifference(0f, compass.Heading)) < Mathf.DegToRad(1.1f),
                "Viscous compass rotation takes the short arc through zero.");
        }
        Require(Mathf.Abs(Mathf.AngleDifference(eastOfNorth, compass.Heading)) < Mathf.DegToRad(0.1f),
            "The compass settles to the corrected heading.");
    }

    private static void VerifyPendulum()
    {
        const float limit = Mathf.Pi / 6f;
        const float heel = Mathf.Pi / 9f;
        var pendulum = new CabinPendulum(.125f, 5.4f, limit);
        var incline = new Vector2(Mathf.Sin(heel), -Mathf.Cos(heel)) * 9.8f;
        for (int i = 0; i < 160; i++) pendulum.Follow(incline, Tick);
        Require(Mathf.Abs(pendulum.Angle - heel) < .002f, "Steady apparent gravity inclines the pendulum toward starboard.");
        int contacts = 0;
        for (int i = 0; i < 150; i++)
        {
            if (pendulum.Follow(new(-18f, -5f), Tick) > 0f) contacts++;
            Require(Mathf.Abs(pendulum.Angle) <= limit, "The copper pendulum stays within both physical stops.");
        }
        Require(contacts == 1 && pendulum.Angle == -limit, "An impact is reported once while sustained apparent gravity holds the pendulum on its port stop.");
        pendulum.Follow(Vector2.Zero, 0f);
        Require(pendulum.Angle == 0f, "Resetting in freefall leaves the pendulum level.");
    }

    private static void VerifyChart()
    {
        var chart = new CabinChart();
        Require(chart.Follow(new(0, 0, 17), 0f) == Vector2.Zero, "The windshield shields the chart from axial headwind.");
        var side = chart.Follow(new(17, 0, 0), 0f);
        var aft = chart.Follow(new(0, 0, -17), 0f);
        Require(side.X > 0f && aft.X > 0f, "Both an open side and the aft opening admit wind at the loose edge.");
        var pulse = chart.Follow(new(17, 0, 0), Tick);
        Require(!Mathf.IsZeroApprox(pulse.Y) && pulse.X <= .012f, "Real incoming wind causes bounded curl and flutter.");
        for (int i = 0; i < 150; i++) chart.Follow(Vector3.Zero, Tick);
        Require(chart.Follow(Vector3.Zero, Tick).Length() < .00001f, "The clipped page settles in calm air.");
    }

    private void VerifyWavePassage()
    {
        for (int i = 0; i < 300; i++)
        {
            float t = i * Tick;
            var pitch = .33f * Mathf.Sin(t * 3.1f);
            var roll = .36f * Mathf.Sin(t * 4.6f);
            var frame = Basis.FromEuler(new(pitch, t * -.65f, roll));
            var acceleration = new Vector3(3.1f, 4.2f * Mathf.Sin(t * 6f), -1.35f);
            var gravity = frame.Inverse() * (Level - acceleration);
            var wind = frame.Inverse() * new Vector3(8f, -1f, FullSpeedMps);
            var reading = MidScale with { Heading = t * .65f + 5.7f, WaterSpeedMps = FullSpeedMps,
                EngineRpm = 5200f + 480f * Mathf.Sin(t * 6f), ApparentGravity = gravity, RelativeWind = wind };
            _cabin.Present(reading, Tick);
        }
        float fullSpeedAngle = 1.5f * Mathf.Pi * (FullSpeedMps / SpeedometerEndMps - 0.5f);
        RequireNeedleAngle("Speed", 0, fullSpeedAngle);
        _cabin.Present(MidScale, 0f);
        RequireNeedleAngles(0f);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
