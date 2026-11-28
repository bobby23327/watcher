using Godot;
using System;
using System.Threading.Tasks;

public partial class StormRainIntegrationTest : AsyncSceneTest
{
    protected override async Task RunTest()
    {
        var game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        Root.AddChild(game);
        var station = game.Station;
        var puddle = station.GetNode<PorchPuddle>("LighthouseSite/PorchPuddle");
        var curtain = station.GetNode<RunoffCurtain>("LighthouseSite/LanternEave");
        station.Ocean.SetConditions(new AirConditions(270, 20, 65));
        curtain._Process(1);
        var sheet = (ShaderMaterial)curtain.MaterialOverride;
        Require(curtain.Visible && sheet.GetShaderParameter("runoff_volume").AsSingle() > 0.9f, "Rain did not spill from the copper eave.");
        CheckWavefront(station, game.Player.Lens, puddle);
        station.Ocean.SetConditions(new AirConditions(270, 20, 0));
        curtain._Process(1);
        Require(!curtain.Visible, "The eave still shed water during dry wind.");
        game.QueueFree();
        await ToSignal(game, Node.SignalName.TreeExited);
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print("Storm runoff, time of arrival, rain shelter and pressure decay passed.");
        Quit();
    }

    private static void CheckWavefront(WatchStation station, Camera3D camera, PorchPuddle puddle)
    {
        var thunder = station.GetNode<StormThunder>("Soundscape/Thunder");
        var material = (ShaderMaterial)puddle.MaterialOverride;
        puddle.SetRainwater(1, 0);
        thunder.OnDischarge(camera.GetCameraTransform().Origin + Vector3.Right * 171.5f, 10000);
        thunder._Process(0.48);
        Require(material.GetShaderParameter("pressure_strength").AsSingle() == 0, "A sheltered pool shook before thunder arrived.");
        thunder._Process(0.03);
        Require(material.GetShaderParameter("pressure_strength").AsSingle() > 0, "Thunder did not reach the standing water.");
        Require(material.GetShaderParameter("rain_mm_h").AsSingle() == 0, "Thunder introduced rain into a covered pool.");
        puddle.EnvironmentRate = 0;
        puddle._Process(0.8);
        Require(material.GetShaderParameter("pressure_age").AsSingle() == 0, "The pressure pulse advanced while paused.");
        puddle.EnvironmentRate = 1;
        puddle._Process(0.6);
        Require(material.GetShaderParameter("pressure_age").AsSingle() >= 0.38f, "The pressure pulse did not decay.");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
