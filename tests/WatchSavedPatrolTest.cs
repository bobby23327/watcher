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
            var home = Game.Voyage.Chart.HomeBerth;
            var launchStart = VoyageOpeningPlan.LaunchWaterPosition(home);
            Require(!Game.Voyage.RestoredSavedLanding && Player.GlobalPosition.DistanceTo(home.Land) < 0.6f,
                "A retired mooring save did not start a fresh patrol at WATCH.");
            Require(Game.Voyage.Boat.Mooring == BoatMooring.Anchored &&
                new Vector2(Game.Voyage.Boat.Position.X, Game.Voyage.Boat.Position.Z).DistanceTo(new(launchStart.X, launchStart.Z)) < 0.65f,
                "The fresh launch must float at its initial anchor.");
            Require(File.ReadAllText(ProjectSettings.GlobalizePath(SavePath)) == OriginalWatchSave,
                "Starting the new patrol changed bytes of the retired save before saving.");
            GD.Print("F5 started a fresh anchored patrol with a legacy mooring save present.");
        }
        finally { await ClosePatrol(); }
        Quit();
    }

}
