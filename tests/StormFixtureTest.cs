using Godot;
using System;
using System.Threading.Tasks;

public partial class StormFixtureTest : AsyncSceneTest
{
    protected override async Task RunTest()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        var eye = new Camera3D { Position = new(0,31,4) };
        Root.AddChild(eye);
        station.InitialPreset = WeatherPreset.Squall;
        Root.AddChild(station);
        var fixtures = station.GetNode<StormFixtures>("StormFixtures");
        var lamp = station.GetNode<Light3D>("LighthouseSite/Lighthouse/EntryPorch/PorchLamp");
        var needle = station.GetNode<NeedleMotion>("Instruments/CalibrationNeedle");
        float rest = lamp.LightEnergy, minimum = rest, charge = 0;
        var weather = station.Ocean;
        weather.Discharges.Reseed(27,new OpeningStrike(2,LightningTerminal.Sea,Vector2.Zero,new(140,140)));
        for (int i = 0; i < 240; i++)
        {
            weather._Process(1.0/60);
            fixtures._Process(1.0/60);
            if (i < 119) charge = Mathf.Max(charge,needle.StormCharge);
            minimum = Mathf.Min(minimum,lamp.LightEnergy);
        }
        if (charge < 0.45f || minimum >= rest*0.45f || !Mathf.IsEqualApprox(lamp.LightEnergy,rest))
            throw new InvalidOperationException($"Expected corona, sag and recovery, got {charge}, {minimum}, {lamp.LightEnergy}.");
        if (RenderingServer.GetRenderingDevice() != null) await VerifyRig(fixtures);
        station.QueueFree(); eye.QueueFree();
        await ToSignal(this,SignalName.ProcessFrame);
        await ToSignal(this,SignalName.ProcessFrame);
        GD.Print($"Fixture corona {charge:F2}, lamp minimum {minimum:F2}, restored to {rest:F2}.");
        Quit();
    }

    private async Task VerifyRig(StormFixtures fixtures)
    {
        var mesh = fixtures.GetNode<MeshInstance3D>("WindRigging");
        var material = (ShaderMaterial)mesh.MaterialOverride;
        if (!material.GetShaderParameter("solving").AsBool()) throw new InvalidOperationException("Nearby storm rig is asleep.");
        await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
        var texture = (Texture2Drd)material.GetShaderParameter("node_positions");
        using var positions = texture.GetImage();
        if (positions == null || positions.GetWidth() != 32) throw new InvalidOperationException("Missing solved fixture positions.");
        var socket = Read(positions,0);
        var tip = Read(positions,15);
        if (socket.DistanceTo(tip) < 3 || !tip.IsFinite() || !Read(positions,7).IsFinite())
            throw new InvalidOperationException("Invalid constrained cable positions.");
    }

    private static Vector3 Read(Image image, int x)
    {
        var value = image.GetPixel(x,0);
        return new(value.R,value.G,value.B);
    }
}
