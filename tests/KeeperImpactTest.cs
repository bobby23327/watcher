using Godot;
using System.Threading.Tasks;
using Watcher.Domain.Keeper;

public partial class KeeperImpactTest : WatchStartupTest
{
    private const int FallTicks = 92;
    private const float SafeDrop = 2.8f;
    private const float HighDrop = 5f;

    protected override async Task RunTest()
    {
        var arena = new Node3D();
        var floor = new StaticBody3D { Position = Vector3.Down * .5f };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(12, 1, 12) } });
        arena.AddChild(floor);
        var player = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        arena.AddChild(player);
        Root.AddChild(arena);
        player.VitalityEnabled = true;
        await Drop(player, 0f, .4f);
        Require(player.Vitals.Health == KeeperVitals.FullHealth, "An ordinary step caused injury.");
        await Drop(player, 0f, SafeDrop);
        Require(player.Vitals.Health == KeeperVitals.FullHealth,
            $"A {SafeDrop:F1} m drop injured the keeper ({player.Vitals.Health:F1} HP) despite the doubled safe drop height.");
        await Drop(player, 0f, HighDrop);
        Require(player.Vitals.Health is > 80f and < 95f,
            $"The dry {HighDrop:F1} m drop dealt unexpected damage (remaining {player.Vitals.Health:F1} HP).");
        await Drop(player, 1.34f, HighDrop);
        Require(player.Vitals.Health is > 0f and < KeeperVitals.FullHealth, "The shallow bottom impact did not injure the keeper.");
        await Drop(player, 4f, HighDrop);
        Require(player.Vitals.Health == KeeperVitals.FullHealth && player.CurrentMedium != SurveyWalker.Medium.Land,
            "Deep water did not arrest the fall before the physical bottom.");
        arena.QueueFree();
        GD.Print("Keeper impact passed for ordinary landings, raised safe drops, reduced dry falls, shallow bottom strikes and deep water.");
        Quit();
    }

    private async Task Drop(PatrolPlayer player, float water, float height)
    {
        player.Vitals.Restore(KeeperVitals.FullHealth);
        player.ConfigureWater(_ => water);
        player.PlaceEye(Vector3.Up * (height + SurveyWalker.EyeHeight));
        player.SetControlled(true);
        for (int tick = 0; tick < FallTicks; tick++) await ToSignal(this, SignalName.PhysicsFrame);
    }
}
