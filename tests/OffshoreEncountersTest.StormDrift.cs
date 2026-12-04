using Godot;
using System;
using System.Threading.Tasks;

public sealed partial class OffshoreEncountersTest
{
    private const ulong StormPickupId = 0x3d9e90159UL;
    private const float FixtureFloor = 3.4f;
    private const float PickupStandback = 1.35f;

    private async Task VerifyStormDriftPickup()
    {
        var fixture = FindWatchStranding();
        Vector3 beach = Voyage.LocalPosition(new(fixture.Position.X, FixtureFloor, fixture.Position.Y));
        MakePickupFloor(beach);
        _game.Station.Clock.RestoreVoyageClock(0d, IslandClock.DaySeconds);
        Voyage.SetStormDriftReplay(new(false, 0f, 0f,
            [new(StormPickupId, 0d, fixture.Source.ChartXZ.X, fixture.Source.ChartXZ.Y,
                fixture.Source.Wind.X, fixture.Source.Wind.Y, fixture.Source.TideHour)]));
        float pitch = Mathf.Atan2(0.12f - Player.PostureHeight, PickupStandback);
        Player.PlaceVoyager(beach + new Vector3(0f, 0.10f, PickupStandback), 0f, pitch, Vector3.Zero);
        await Ticks(55);
        var choice = Voyage.InteractionChoices().Use;
        Require(choice.Kind == PatrolInteractionKind.TakeStrandedFlotsam, $"No shoreline pickup focus: {choice.Kind}.");
        await Tap(Interact, 2);
        Require(!Voyage.InteractionChoices().Use.Matches(choice), "Stranded cargo stayed interactable after pickup.");
        VerifyStormPickupSave();
        GD.Print("Storm drift shoreline interaction awarded one repair part and removed the persisted source.");
    }

    private (FlotsamDriftSource Source, Vector2 Position) FindWatchStranding()
    {
        var drift = new FlotsamDrift(Voyage.Chart);
        Vector2 start = drift.Currents.StormSources[0].GetCenter();
        foreach (var wind in new Vector2[] { new(10, 0), new(-10, 0), new(0, 10), new(0, -10) })
        {
            var source = new FlotsamDriftSource(start, wind, 0d);
            var track = new FlotsamDrift.Track(source);
            for (int i = 0; i < IslandClock.DaySeconds / FlotsamDrift.StepSeconds && !track.Complete; i++) track.Advance(drift);
            var at = track.At(IslandClock.DaySeconds);
            if (at.State == FlotsamDriftState.Stranded && at.Coast == 0) return (source, at.ChartXZ);
        }
        throw new InvalidOperationException("The WATCH test source did not reach the shore.");
    }

    private void MakePickupFloor(Vector3 beach)
    {
        const float thickness = 0.2f;
        var floor = new StaticBody3D { CollisionLayer = 1, CollisionMask = 0 };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(8f, thickness, 8f) } });
        Voyage.AddChild(floor);
        floor.GlobalPosition = beach - Vector3.Up * (thickness / 2f);
    }

    private void VerifyStormPickupSave()
    {
        Require(Voyage.SaveNow(), "The shoreline pickup voyage did not save.");
        var path = VoyageRuntime.SavePathForLayout(_savePath, Voyage.Chart.BuoyLayout);
        var saved = new VoyageStorage(path, Voyage.Chart).Load();
        Require(saved.HasSnapshot && saved.Snapshot.Offshore.RepairParts == 1 && saved.Snapshot.Offshore.Drift == null,
            "The shoreline pickup must add exactly one repair part and remove its drift source from the save.");
    }
}
