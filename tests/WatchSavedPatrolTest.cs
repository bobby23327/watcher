using Godot;
using System.IO;
using System.Threading.Tasks;

public partial class WatchSavedPatrolTest : WatchStartupTest
{
    private const string OriginalWatchSave = """
        {
          "version": 1,
          "snapshot": {
            "player": {"position":{"x":0,"y":22,"z":5},"yaw":1,"pitch":0,"velocity":{"x":0,"y":0,"z":0},"driving":false},
            "boat": {"position":{"x":-3.34,"y":0,"z":39.25},"yaw":3.14,"velocity":{"x":0,"y":0,"z":0},
              "mooring":"Tied","anchorX":-3.34,"anchorZ":39.25,"anchorLength":0,"tiedBerthId":"watch_station"},
            "lastSafeBerthId":"watch_station","environment":{"minuteOfDay":570,"weatherPreset":0}
          }
        }
        """;

    protected override async Task RunTest()
    {
        File.WriteAllText(ProjectSettings.GlobalizePath(SavePath), OriginalWatchSave);
        try
        {
            await OpenFromStartup();
            await AwaitLanding();
            var home = Game.Voyage.Chart.HomeBerth;
            Require(Player.GlobalPosition.DistanceTo(home.Land) < 0.6f, "Recovered feet missed the WATCH dock.");
            Require(Game.Voyage.Boat.Mooring == BoatMooring.Tied &&
                new Vector2(Game.Voyage.Boat.Position.X, Game.Voyage.Boat.Position.Z).DistanceTo(new(home.Boat.X, home.Boat.Z)) < 0.5f,
                "The restored workboat missed the new WATCH mooring.");
            Require(Mathf.Abs((float)Station.Clock.Hour - 9.5f) < 0.1f, "Recovery replaced the saved local time.");
            Require(Game.Voyage.SaveNow(), "Could not save the recovered F5 patrol.");
            var saved = new VoyageStorage(SavePath).Load();
            Require(saved.CoastRevision == VoyageCoastRevision.WindowWatch && saved.Snapshot.LastSafeBerthId == home.Id,
                "Patrol save did not persist the new WATCH coast.");
            GD.Print($"F5 resumed a version-one WATCH patrol at {Player.GlobalPosition}; boat at {Game.Voyage.Boat.Position}.");
        }
        finally { await ClosePatrol(); }
        Quit();
    }

    private async Task AwaitLanding()
    {
        for (int tick = 0; tick < Engine.PhysicsTicksPerSecond * 3; tick++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            if (Player.IsOnFloor() && Mathf.Abs((float)Station.Clock.Hour - 9.5f) < 0.1f) return;
        }
        throw new InvalidDataException($"Saved patrol did not land at its original hour. Feet {Player.GlobalPosition}, hour {Station.Clock.Hour}.");
    }
}
