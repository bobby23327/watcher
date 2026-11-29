using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class WatchVoyageDeckTest : WatchStartupTest
{
    private const float FeetToleranceMeters = 0.15f;
    private const float YawToleranceRadians = 0.05f;

    protected override async Task RunTest()
    {
        try
        {
            await CheckDeckPlacement(BoatMooring.Tied);
            await CheckDeckPlacement(BoatMooring.Free);
            await CheckBlockedDeck();
        }
        finally { await ClosePatrol(); }
        GD.Print("F5 restored tied and free deck passengers and used the safe berth when the restored deck was blocked.");
        Quit();
    }

    private async Task CheckDeckPlacement(BoatMooring mooring)
    {
        ClearSavedFixture();
        await OpenFromStartup();
        if (mooring == BoatMooring.Free) Game.Voyage.ExecuteInteraction(PatrolInteractionKind.Tie);
        var (savedFeet, savedHeading) = SaveFromMovingDeck();
        await OpenFromStartup();
        await AwaitPlacement();
        var boat = Game.Voyage.Boat;
        var recoveredFeet = boat.ToLocal(Player.GlobalPosition);
        Require(!Player.Piloting && boat.Mooring == mooring, "Restoring the deck changed the seat or mooring state.");
        float distance = recoveredFeet.DistanceTo(savedFeet);
        Require(distance < FeetToleranceMeters,
            $"The saved {mooring} deck feet {savedFeet} returned as {recoveredFeet}.");
        float recoveredHeading = Mathf.AngleDifference(boat.GlobalRotation.Y, Player.VoyageYaw);
        float headingDelta = Mathf.Abs(Mathf.AngleDifference(savedHeading, recoveredHeading));
        Require(headingDelta < YawToleranceRadians,
            $"The saved {mooring} deck heading {savedHeading} returned as {recoveredHeading}.");
        await RequireActualBoatContact(boat);
        GD.Print($"{mooring} deck feet delta {distance:F4} m, heading delta {headingDelta:F4} rad.");
    }

    private (Vector3 Feet, float Heading) SaveFromMovingDeck()
    {
        const float HeaveMeters = 2f;
        const float SavedHeading = 0.66f;
        var boat = Game.Voyage.Boat;
        var pose = boat.GlobalTransform;
        pose.Origin.Y += HeaveMeters;
        pose.Basis = Basis.FromEuler(new(0.15f, boat.GlobalRotation.Y + 0.3f, -0.19f));
        boat.GlobalTransform = pose;
        boat.ForceUpdateTransform();
        var feet = boat.DeckExit.GlobalPosition;
        Player.PlaceVoyager(feet, boat.GlobalRotation.Y + SavedHeading, 0f, Vector3.Zero);
        Require(Game.Voyage.SaveNow(), "Saving a walking passenger on the launch failed.");
        var savedFeet = new VoyageStorage(SavePath, Game.Voyage.Chart).Load().Snapshot.Player.DeckFeet;
        Require(savedFeet.HasValue, "Saving a walking passenger lost the hull-local feet.");
        return (savedFeet.Value.LocalPosition, SavedHeading);
    }

    private async Task AwaitPlacement()
    {
        const int PlacementTimeoutSeconds = 3;
        for (int tick = 0; tick < PlacementTimeoutSeconds * Engine.PhysicsTicksPerSecond && Game.Voyage.IsPlacing; tick++)
            await ToSignal(this, SignalName.PhysicsFrame);
        Require(!Game.Voyage.IsPlacing, "F5 did not complete deck placement.");
    }

    private async Task RequireActualBoatContact(SurveyBoat boat)
    {
        for (int tick = 0; tick < Engine.PhysicsTicksPerSecond; tick++)
        {
            if (FootContacts.TryFloor(Player, out var support) && support.Collider == boat) return;
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        throw new InvalidOperationException("The restored passenger did not make floor contact with the hull.");
    }

    private async Task CheckBlockedDeck()
    {
        ClearSavedFixture();
        await OpenFromStartup();
        SaveFromMovingDeck();
        NodeAdded += AttachDeckObstruction;
        try { await OpenFromStartup(); }
        finally { NodeAdded -= AttachDeckObstruction; }
        await AwaitPlacement();
        Require(Player.GlobalPosition.DistanceTo(Game.Voyage.Chart.HomeBerth.Land) < 0.6f,
            "The restored deck was blocked, but the passenger did not resume safely on the dock.");
    }

    private static void AttachDeckObstruction(Node node)
    {
        if (node is not Main game) return;
        game.Ready += () =>
        {
            var obstacle = new StaticBody3D();
            obstacle.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(0.8f, 2f, 0.8f) } });
            game.AddChild(obstacle);
            obstacle.GlobalPosition = game.Voyage.Boat.DeckExit.GlobalPosition + Vector3.Up;
        };
    }

    private void ClearSavedFixture()
    {
        string path = ProjectSettings.GlobalizePath(SavePath);
        File.Delete(path);
        File.Delete(path + ".bak");
    }
}
