using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class Wave2DIslandStreamingTest : AsyncSceneTest
{
    protected override async Task RunTest()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        station.EnableRegionStreaming();
        Root.AddChild(station);
        CheckStreamedBuoy(station);
        await CheckHabitatPublication(station);
        station.QueueFree();
        await ToSignal(station, Node.SignalName.TreeExited);
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print("Wave 2-D verified the streamed LEGACY buoy and WATCH habitat collision publication.");
        Quit();
    }

    private async Task CheckHabitatPublication(WatchStation station)
    {
        var eye = new Camera3D { Position = new Vector3(-55f, 22f, 3f), Current = true };
        station.AddChild(eye);
        Require(station.RequestFacility(WindowStationRegions.HabitatPath), "Expected a detached habitat placeholder.");
        bool sawHiddenColliders = false;
        ulong deadline = Time.GetTicksMsec() + 30_000;
        while (Time.GetTicksMsec() < deadline)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            if (station.GetNodeOrNull<Node3D>(WindowStationRegions.HabitatPath) is { } habitat)
            {
                Require(sawHiddenColliders && habitat.IsVisibleInTree() && HabitatColliders(habitat).Any(shape => !shape.Disabled),
                    "Habitat reveal did not publish the staged colliders with the visuals.");
                return;
            }
            if (station.GetNodeOrNull<Node3D>("BasaltIsland/CoastalHabitatStaging") is not { } staging) continue;
            var colliders = HabitatColliders(staging);
            sawHiddenColliders |= colliders.Length > 0;
            Require(!staging.IsVisibleInTree() && colliders.All(shape => shape.Disabled), "Hidden habitat contains a live collider.");
        }
        throw new TimeoutException("The WATCH habitat did not publish during the streaming test.");
    }

    private void CheckStreamedBuoy(WatchStation station)
    {
        var coasts = new VoyageStreaming();
        coasts.Configure(VoyageChart.Load());
        Root.AddChild(coasts);
        station.BindVoyageCoasts(coasts);
        var scene = GD.Load<PackedScene>("res://world/voyage/legacy_watch/facilities.tscn").Instantiate<Node3D>();
        scene.Position = Vector3.Up * 3f;
        var assembly = ((IVoyageBatchedScene)scene).BeginAssembly();
        coasts.AddChild(scene);
        while (scene.GetNodeOrNull<Buoy>("Harbour/WarningBuoy") == null)
            Require(!assembly.AttachNext(), "The LEGACY assembly did not include its harbour buoy.");
        var buoy = scene.GetNode<Buoy>("Harbour/WarningBuoy");
        var hull = buoy.GetNode<AnimatableBody3D>("FloatingHull");
        var at = buoy.GlobalPosition;
        var expected = Buoy.WaterplanePose(new Vector2(at.X, at.Z), buoy.HullSampleRadius, buoy.GlobalBasis.Z, station.SeaHeightAt);
        Require(hull.GlobalTransform.IsEqualApprox(expected), "Streamed LEGACY buoy did not use the voyage surface.");
        station.UnbindVoyageCoasts(coasts);
        hull.GlobalPosition += Vector3.Up * 2f;
        buoy._Process(0d);
        Require(!hull.GlobalTransform.IsEqualApprox(expected), "An unbound voyage buoy kept its ocean callback.");
        station.BindVoyageCoasts(coasts);
        Require(hull.GlobalTransform.IsEqualApprox(expected), "An already mounted voyage buoy did not bind on attachment.");
        station.UnbindVoyageCoasts(coasts);
        assembly.FreeUnattached();
        coasts.Free();
    }

    private static CollisionShape3D[] HabitatColliders(Node root) =>
        root.FindChildren("*", "CollisionShape3D", true, false).OfType<CollisionShape3D>().ToArray();

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
