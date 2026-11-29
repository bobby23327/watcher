using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageBuoysTest : WatchStartupTest
{
    protected override async Task RunTest()
    {
        await OpenFromStartup();
        try
        {
            var voyage = Game.Voyage;
            var marks = voyage.GetNode<VoyageBuoys>("Buoys");
            var layout = voyage.Chart.BuoyLayout;
            CheckLayout(layout);
            CheckModels(marks, layout, Station.Audio.WorldEffectsBus);
            CheckRingRebase(marks, layout);
            GD.Print($"F5 vessel navigation has {layout.Placements.Length} working buoy scenes, two spokes and revision {layout.Revision}.");
        }
        finally { await ClosePatrol(); }
        Quit();
    }

    private static void CheckLayout(VoyageBuoyLayout layout)
    {
        Require(layout.Routes.Select(route => route.DestinationId).Order().SequenceEqual(new[] { "kittiwake", "legacy_watch" }),
            "Baked voyage must include the two WATCH spokes.");
        string versioned = VoyageRuntime.SavePathForLayout(VoyageStorage.DefaultPath, layout);
        string other = VoyageRuntime.SavePathForLayout(VoyageStorage.DefaultPath, new VoyageBuoyLayout { Revision = "other-layout" });
        Require(versioned != VoyageStorage.DefaultPath && versioned != other, "Sea layouts must use distinct save slots.");
    }

    private static void CheckModels(VoyageBuoys marks, VoyageBuoyLayout layout, StringName effectsBus)
    {
        foreach (var placement in layout.Placements)
        {
            var shape = marks.GetNode<AnimatableBody3D>("Buoy_" + placement.Label);
            Require(shape.GetNode<WaterContactVolume>("WaterContact").Geometry ==
                shape.GetNode<CollisionShape3D>("DisplacementHull"), $"Waterline contact on {placement.Id} uses the wrong geometry.");
            string voice = placement.Kind switch
            {
                VoyageBuoyKind.BellLight => "BellVoice",
                VoyageBuoyKind.WhistleSpar => "HornVoice",
                VoyageBuoyKind.MooringDrum => "DrumVoice",
                _ => throw new ArgumentOutOfRangeException()
            };
            var player = shape.GetNode<AudioStreamPlayer3D>(voice);
            Require(player.Stream.GetLength() > 0.25,
                $"Missing or truncated spatial sample for {placement.Id}.");
            Require(player.Bus == effectsBus, $"Buoy {placement.Id} bypasses the world effects mix.");
        }
    }

    private static void CheckRingRebase(VoyageBuoys marks, VoyageBuoyLayout layout)
    {
        var drum = layout.Placements.First(item => item.Kind == VoyageBuoyKind.MooringDrum);
        var before = marks.RequireMooring(drum.Id);
        var origin = new Vector2(1024f, -1024f);
        marks.SetOrigin(origin);
        var shifted = marks.RequireMooring(drum.Id);
        Require(shifted.Position.DistanceTo(before.Position - new Vector3(origin.X, 0f, origin.Y)) < 0.002f &&
            shifted.Velocity == before.Velocity, "Rebasing changed the chart anchor or introduced impulse in the ring.");
        marks.SetOrigin(Vector2.Zero);
    }
}
