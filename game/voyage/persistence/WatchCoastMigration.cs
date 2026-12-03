#nullable enable
using Godot;
using System;

internal static class WatchCoastMigration
{
    // Includes both generations of exposed rock, tidal shelves and harbour structures in chart coordinates.
    private static readonly Rect2 RebuiltCoast = new(-122f, -140f, 237f, 216f);

    internal static VoyageSnapshot Restore(VoyageSnapshot snapshot, VoyageCoastRevision coastRevision, VoyageBerth home)
    {
        if (coastRevision == VoyageCoastRevision.WindowWatch) return snapshot;
        if (coastRevision != VoyageCoastRevision.OriginalWatch)
            throw new ArgumentOutOfRangeException(nameof(coastRevision));
        bool moveBoat = BoatNeedsBerth(snapshot.Boat, home.Id);
        bool moveWalker = !snapshot.Player.Driving && Inside(snapshot.Player.Position.X, snapshot.Player.Position.Z);
        if (!moveBoat && !moveWalker) return snapshot;

        var boat = moveBoat ? TiedBoat(home, snapshot.Boat.Equipment) : snapshot.Boat;
        var player = moveWalker ? OnDock(home) with { Health = snapshot.Player.Health } : snapshot.Player;
        if (moveBoat && player.Driving)
            player = player with { Position = boat.Position, Velocity = default, Yaw = boat.Yaw };
        return snapshot with { Boat = boat, Player = player,
            LastSafeBerthId = moveWalker || (moveBoat && player.Driving) ? home.Id : snapshot.LastSafeBerthId };
    }

    internal static VoyagePlayerState OnDock(VoyageBerth berth) =>
        new(Position(berth.LandingFeet), berth.Yaw, 0f, default, false);

    internal static VoyageBoatState TiedBoat(VoyageBerth berth, VoyageBoatEquipmentState? equipment = null) =>
        new(Position(berth.Boat), berth.Yaw, default, VoyageSaveMooring.Tied,
            berth.Boat.X, berth.Boat.Z, 0f, berth.Id, Equipment: equipment);

    private static bool BoatNeedsBerth(VoyageBoatState boat, string homeId) => boat.Mooring switch
    {
        VoyageSaveMooring.Tied => boat.TiedBerthId == homeId,
        VoyageSaveMooring.Anchored => Inside(boat.Position.X, boat.Position.Z) || Inside(boat.AnchorX, boat.AnchorZ),
        _ => Inside(boat.Position.X, boat.Position.Z),
    };

    private static bool Inside(double x, double z) => RebuiltCoast.HasPoint(new Vector2((float)x, (float)z));
    private static VoyageSavePosition Position(Vector3 point) => new(point.X, point.Y, point.Z);
}
