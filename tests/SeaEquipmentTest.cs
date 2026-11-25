using Godot;
using System;
using System.Threading.Tasks;
using SeaState = WatchStation.SeaState;

public partial class SeaEquipmentTest : AsyncSceneTest
{
    protected override Task RunTest()
    {
        Verify(SeaState.BlueHour, 3, 4, 1, 3.6f, false, Vector2.Zero);
        Verify(SeaState.Squall, 20, 12, 1, 13, false, Vector2.Right);
        Verify(SeaState.DeadCalm, 0, 0, 0.25f, 0, true, Vector2.Down);
        GD.Print("All three sea equipment responses passed on standalone facilities.");
        Quit();
        return Task.CompletedTask;
    }

    private void Verify(SeaState state, float swing, float twist, float steam, float cupRate, bool salt, Vector2 scattering)
    {
        VerifyHarbour(state, swing, twist, steam, salt);
        VerifyInstruments(state, cupRate, salt);
        var lighthouse = GD.Load<PackedScene>("res://world/lighthouse/lighthouse.tscn").Instantiate<Node3D>();
        var beacon = lighthouse.GetNode<LighthouseBeacon>("Beacon");
        Require(beacon.SetWeather(state) == Error.Ok, "Detached beacon rejected a sea state.");
        Root.AddChild(lighthouse);
        var beam = (ShaderMaterial)beacon.GetNode<MeshInstance3D>("%Beam").MaterialOverride;
        Require(beam.GetShaderParameter("marine_air").AsVector2().IsEqualApprox(scattering), "Beacon lost its initial scattering.");
        Require(beacon.SetWeather((SeaState)(-1)) == Error.InvalidParameter, "Unknown beacon state accepted.");
        lighthouse.Free();
    }

    private void VerifyHarbour(SeaState state, float swing, float twist, float steam, bool salt)
    {
        var harbour = GD.Load<PackedScene>("res://world/harbour/harbour.tscn").Instantiate<Harbour>();
        harbour.SetWeather(state);
        Root.AddChild(harbour);
        var bridge = harbour.GetNode<Bridge>("HydrophoneCantilever");
        var diesel = harbour.GetNode<Station>("DieselStation");
        var lamp = bridge.GetNode<Node3D>("LanternPivot");
        var coat = diesel.GetNode<Node3D>("Clothesline/Oilskin");
        float rest = coat.Rotation.X;
        bridge._Process(bridge.LampPeriodSeconds / 4);
        diesel._Process(diesel.GustPeriodSeconds / 4);
        Require(Mathf.IsEqualApprox(lamp.Rotation.Z, Mathf.DegToRad(swing)), "Unexpected harbour lamp travel.");
        Require(Mathf.IsEqualApprox(coat.Rotation.X - rest, Mathf.DegToRad(twist)), "Unexpected oilskin travel.");
        Require(bridge.GetNode<Node3D>("AnomalySalt").Visible == salt, "Unexpected harbour salt.");
        diesel.EnvironmentRate = 2;
        Require(Mathf.IsEqualApprox(diesel.GetNode<GpuParticles3D>("ExhaustOutlet/Steam").SpeedScale, steam * 2),
            "Steam failed to combine its sea response with the environment clock.");
        harbour.Free();
    }

    private void VerifyInstruments(SeaState state, float cupRate, bool salt)
    {
        var devices = GD.Load<PackedScene>("res://world/instruments/instruments.tscn").Instantiate<Instruments>();
        Require(devices.SetWeather(state) == Error.Ok, "Detached instruments rejected a sea state.");
        Root.AddChild(devices);
        var needle = devices.Needle;
        Require(needle.CurrentWeather == state && devices.Mirror.SaltBloom.Visible == salt, "Instrument state did not propagate.");
        var rest = needle.Cups.Basis;
        const float step = 0.1f;
        needle.AdvanceCups(step);
        Require(needle.Cups.Basis.IsEqualApprox(rest.Rotated(Vector3.Up, cupRate * step)), "Unexpected wind-cup speed.");
        needle.AdvanceCalibration(step);
        float elapsed = needle.FaultTime;
        needle.SetWeather(state);
        Require(elapsed == needle.FaultTime && (elapsed > 0) == salt, "Reapplying the state reset the calibration drive.");
        Require(needle.SetWeather((SeaState)(-1)) == Error.InvalidParameter, "Unknown needle state accepted.");
        devices.Free();
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
