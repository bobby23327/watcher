using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class CoastalDetailTest : AsyncSceneTest
{
    private WatchStation _station;
    private CoastalDetails _details;

    protected override async Task RunTest()
    {
        _station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(_station);
        _details = _station.GetNode<CoastalDetails>("CoastalDetails");
        var parts = _details.GetChildren().Cast<Node3D>().Where(p => p.GetChildCount() > 0).ToArray();
        foreach (var p in parts)
            GD.Print($"{p.GetMeta("detail_source")}  {string.Join(" ", p.GetChildren().GroupBy(BatchKind).Select(g => $"{g.Key}={g.Sum(Count)}"))}");
        VerifyCoverage(parts);
        if (OS.GetCmdlineUserArgs().Contains("--require-bake"))
            Require(_details.LoadedBakes == parts.Length, $"Restored {_details.LoadedBakes} of {parts.Length} populated asset bakes.");
        if (OS.GetCmdlineUserArgs().Contains("--bake")) _details.Bake();
        if (OS.GetCmdlineUserArgs().Contains("--profile")) await Profile();
        if (OS.GetCmdlineUserArgs().Contains("--capture"))
        {
            await Capture();
            _details.Hide();
            await Capture();
            _details.Show();
        }
        await VerifyRegeneration();
        await ReleaseStation();
        GD.Print("Coastal detail placement and regeneration passed.");
        Quit();
    }

    private async Task ReleaseStation()
    {
        foreach (AudioStreamPlayer3D player in _station.FindChildren("*", "AudioStreamPlayer3D", true, false)) player.Stop();
        foreach (AudioStreamPlayer player in _station.FindChildren("*", "AudioStreamPlayer", true, false)) player.Stop();
        _station.QueueFree();
        var deadline = Time.GetTicksMsec() + OceanParticlesBenchmark.AudioDrainMs;
        while (Time.GetTicksMsec() < deadline) await ToSignal(this, SceneTree.SignalName.ProcessFrame);
    }

    private static void VerifyCoverage(Node3D[] parts)
    {
        var steel = parts.Where(p => Matches(p, "HydrophoneCantilever")).SelectMany(p => p.GetChildren()).Select(BatchKind).ToHashSet();
        Require(steel.IsSupersetOf(new[] { "Hardware", "Rivet", "PaintFlake" }), "Steel connections or coating are missing.");
        var kinds = parts.SelectMany(p => p.GetChildren()).Select(BatchKind).ToHashSet();
        foreach (var kind in Enum.GetNames<Sculpture>().Concat(Enum.GetNames<DetailLayer>()))
            Require(kinds.Contains(kind), $"Missing {kind} on the production island.");
        foreach (var id in new[]{"StoneCoursesAndTieBands","Counterforts","LighthouseApron","ServiceRoutes/North",
                     "ServiceRoutes/West","ServiceRoutes/East","ServiceRoutes/South","ServiceRoutes/Dock","PilotsLookoutTrail"})
            Require(parts.Any(p => Matches(p, id) && p.GetChildren().Any(c => BatchKind(c) == "Skirt")), $"Missing visible seam at {id}.");
    }

    private async Task VerifyRegeneration()
    {
        var pile = FindPart("SplinteredPiles");
        var old = pile.GetInstanceId();
        var timber = _station.GetNode<MeshInstance3D>(pile.GetMeta("detail_source").AsString());
        var stable = FindPart("LighthouseApron").GetInstanceId();
        int revisions = _details.RebuiltParts;
        _details.Refresh();
        Require(revisions == _details.RebuiltParts, "Unchanged sources rebuilt.");
        timber.Mesh = new CylinderMesh
        {
            Material = new StandardMaterial3D { ResourceName = "pile" },
            TopRadius = 0.42f,
            BottomRadius = 0.42f,
            Height = 3
        };
        timber.Position += new Vector3(2, -2, 3);
        _details.Refresh();
        var wider = FindPart("SplinteredPiles");
        Require(wider.GetInstanceId() != old && pile.IsQueuedForDeletion(), "Stale mesh survived replacement.");
        CheckRadius(wider, timber.GlobalPosition, 0.42f);
        timber.Position += Vector3.Up * 5;
        await ToSignal(CreateTimer(0.85), SceneTreeTimer.SignalName.Timeout);
        Require(FindPart("SplinteredPiles").GetChildCount() == 0, "A dry replacement retained intertidal growth.");
        Require(FindPart("LighthouseApron").GetInstanceId() == stable, "Changing a pile rebuilt the tower apron.");
        VerifyMovedFoundation();
        VerifyChangedTerrain();
    }

    private static void CheckRadius(Node3D growth, Vector3 centre, float radius)
    {
        var shells = growth.GetChildren().OfType<MultiMeshInstance3D>().Where(n => BatchKind(n) == "Barnacle").ToArray();
        Require(shells.Length > 0, "Replacement produced no tidal colony.");
        if (DisplayServer.GetName() == "headless") return;
        foreach (var batch in shells)
            for (int i = 0; i < batch.Multimesh.InstanceCount; i++)
            {
                var delta = batch.Multimesh.GetInstanceTransform(i).Origin - centre;
                float actual = new Vector2(delta.X, delta.Z).Length();
                Require(Mathf.Abs(actual - radius) < 0.012f, $"Replacement colony at {delta + centre}, centre {centre}, radius {actual} expected {radius}.");
            }
    }

    private void VerifyMovedFoundation()
    {
        var support = _station.GetNode<Node3D>("Instruments/AcousticMirror");
        var former = FindPart("TwinCounterforts");
        Require(former.GetChildCount() > 0, "Missing original sound mirror seam.");
        support.Position += Vector3.Up * 8;
        _details.Refresh();
        Require(former.IsQueuedForDeletion() && FindPart("TwinCounterforts").GetChildCount() == 0, "Floating footing retained a ground seam.");
        support.Position -= Vector3.Up * 8;
        _details.Refresh();
        Require(FindPart("TwinCounterforts").GetChildCount() > 0, "Returning the footing failed to restore its seam.");
    }

    private void VerifyChangedTerrain()
    {
        var source = FindPart("BridgeApproach/CutStoneApproach");
        var steps = _station.GetNode<MeshInstance3D>(source.GetMeta("detail_source").AsString());
        var rock = _station.GetNode<MeshInstance3D>("BasaltIsland/ColumnarBasalt");
        var original = rock.Mesh;
        var island = FindPart("PilotsLookoutTrail").GetInstanceId();
        rock.Mesh = new PlaneMesh { Size = new Vector2(2, 2) };
        _details.Refresh();
        Require(source.IsQueuedForDeletion() && FindPart("BridgeApproach/CutStoneApproach").GetChildCount() == 0, "Stairs did not follow the replacement terrain.");
        Require(FindPart("PilotsLookoutTrail").GetInstanceId() == island, "Replacing main terrain rebuilt the satellite trail.");
        rock.Mesh = original;
        _details.Refresh();
        var restored = FindPart("BridgeApproach/CutStoneApproach");
        Require(restored.GetChildCount() > 0, "Restored terrain lost its stair seams.");
        steps.RemoveFromGroup("detail_steps");
        _details.Refresh();
        Require(restored.IsQueuedForDeletion(), "Removing a tagged source retained stale geometry.");
    }

    private async Task Profile()
    {
        Require(DisplayServer.GetName() != "headless", "GPU timings require a rendering device.");
        var camera = new Camera3D { Fov = 55, Near = 0.035f };
        Root.AddChild(camera);
        camera.MakeCurrent();
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), true);
        camera.LookAtFromPosition(new(4.94f, 22.85f, 3.35f), new(3.87f, 22.14f, 1.34f));
        await Measure("tower");
        camera.LookAtFromPosition(new(4.72f, 1.14f, 29.1f), new(3.28f, 0.76f, 27.8f));
        await Measure("piles");
        camera.QueueFree();
    }

    private async Task Measure(string site)
    {
        const int warmup = 36, samples = 120;
        foreach (bool visible in new[] { false, true })
        {
            _details.Visible = visible;
            var gpu = new double[samples];
            for (int frame = -warmup; frame < samples; frame++)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (frame >= 0) gpu[frame] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(Root.GetViewportRid());
            }
            Array.Sort(gpu);
            GD.Print($"Detail GPU {site} visible={visible} {Root.Size} median={gpu[samples / 2]:F2} ms P95={gpu[(int)(samples * 0.95)]:F2} ms");
        }
    }

    private async Task Capture()
    {
        Require(DisplayServer.GetName() != "headless", "A graphics device is required for the reference frames.");
        var camera = new Camera3D { Fov = 48, Near = 0.025f };
        Root.AddChild(camera);
        camera.MakeCurrent();
        _station.Clock.SetHour(9.75f);
        await View(camera, "tower", new(4.94f, 22.85f, 3.35f), new(3.87f, 22.14f, 1.34f));
        await View(camera, "piles", new(4.72f, 1.14f, 29.1f), new(3.28f, 0.76f, 27.8f));
        await View(camera, "mirror", new(-4.6f, 18.92f, -10.6f), new(-4.2f, 18.07f, -12.48f));
        await View(camera, "steps", new(-3.7f, 19.87f, -9.56f), new(-4.3f, 18.66f, -11.30f));
        await View(camera, "steel", new(-33.83f, 15.87f, 2.93f), new(-35.09f, 15.39f, 2.59f));
        camera.QueueFree();
    }

    private async Task View(Camera3D camera, string name, Vector3 eye, Vector3 target)
    {
        if (!_details.Visible) name += "-base";
        camera.GlobalPosition = eye;
        camera.LookAt(target);
        for (int i = 0; i < 12; i++) await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        string path = System.IO.Path.Combine(OS.GetTempDir(), $"watcher-detail-{name}.png");
        Require(image.SavePng(path) == Error.Ok, $"Could not write {path}.");
    }

    private Node3D FindPart(string path) => _details.GetChildren().Cast<Node3D>().First(p => Matches(p, path));
    private static bool Matches(Node p, string path) => p.GetMeta("detail_source").AsString().Contains(path);
    private static string BatchKind(Node batch) => batch.Name.ToString().Split('_')[0];
    private static int Count(Node batch) => batch is MultiMeshInstance3D instances ? instances.Multimesh.InstanceCount : 1;
    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
