using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class GroundTrackShoreTest : AsyncSceneTest
{
    private Main _game;
    private Texture2D _poses;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Patrol tracks need GPU texture readback.");
        Root.Size = new Vector2I(768, 480);
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        Root.AddChild(_game);
        var sand = _game.Station.GetNode<MeshInstance3D>("BasaltIsland/Littoral/ContinentalShelf");
        _poses = ((ShaderMaterial)sand.MaterialOverride).GetShaderParameter("sole_poses").As<Texture2D>();
        var start = _game.Start;
        start.Position = new Vector3(-10, 2.4f, 29);
        start.Rotation = new Vector3(-0.35f, Mathf.Pi, 0);
        _game.SpawnPlayer();
        await Frames(55);
        _game.Player.SetControlled(true);
        _game.Player.SetProcessUnhandledInput(false);
        _game.Player.GlobalRotation = Vector3.Up * Mathf.Pi;
        Input.ActionPress("survey_forward");
        await Frames(245);
        Input.ActionRelease("survey_forward");
        _game.Player.SetControlled(false);
        using var before = _poses.GetImage();
        await CheckWash(before);
        await CaptureTrail();
        if (OS.GetCmdlineUserArgs().Contains("--profile")) MeasureWash();
        Quit();
    }

    private async Task CheckWash(Image before)
    {
        var live = Enumerable.Range(0, before.GetWidth()).Where(i => before.GetPixel(i, 1).B > 0).ToArray();
        await Frames(360);
        using var after = _poses.GetImage();
        int erased = live.Count(i => after.GetPixel(i, 1).B == 0);
        int untouched = live.Count(i => before.GetPixel(i, 1).B == 1 && after.GetPixel(i, 1).B == 1);
        if (erased == 0 || untouched == 0)
        {
            foreach (int slot in live)
            {
                var pose = before.GetPixel(slot, 0);
                float depth = _game.Station.SeaHeightAt(new Vector2(pose.R, pose.B)) - pose.G;
                GD.Print($"Boot {slot}: ({pose.R:F2}, {pose.G:F2}, {pose.B:F2}), water depth {depth:F2}, relief {before.GetPixel(slot, 1).B:F2} -> {after.GetPixel(slot, 1).B:F2}.");
            }
            throw new InvalidOperationException($"The moving sea must wash low prints and leave dry sand intact: {live.Length} planted, {erased} erased, {untouched} untouched.");
        }
        GD.Print($"Patrol shore: {live.Length} live boot prints, {erased} erased by the sea, {untouched} untouched on higher sand.");
    }

    private async Task CaptureTrail()
    {
        if (!OS.GetCmdlineUserArgs().Contains("--capture")) return;
        using var marks = _poses.GetImage();
        int dry = Enumerable.Range(0, marks.GetWidth()).First(i => marks.GetPixel(i, 1).B == 1);
        var pose = marks.GetPixel(dry, 0);
        var first = new Vector3(pose.R, pose.G, pose.B);
        _game.Player.Lens.LookAtFromPosition(first + new Vector3(0.16f, 0.80f, -0.44f), first);
        _game.Station.GetNode<CoastalSubmersion>("Submersion").CameraRelocated(_game.Player.Lens);
        await Frames(8);
        using var capture = SdrReferenceCapture.Read(Root);
        if (capture.SavePng("res://.godot/ground-track-patrol.png") != Error.Ok)
            throw new InvalidOperationException("Cannot save the patrol shore reference.");
    }

    private void MeasureWash()
    {
        using var field = new FootprintField();
        var foot = new Footsteps.Footfall(null, Vector3.Zero, Vector3.Back, false, 1);
        for (int i = 0; i < FootprintField.Capacity; i++)
            field.Stamp(new Vector3(-17 + i % 16, -0.65f, 30 + i / 16), foot, true);
        Func<Vector2, float> sea = _game.Station.SeaHeightAt;
        field.Wash(0.001f, sea);
        var costs = new double[50];
        for (int i = 0; i < costs.Length; i++)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            field.Wash(0.001f, sea);
            costs[i] = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        Array.Sort(costs);
        GD.Print($"128 tidal samples, CPU milliseconds per wash: median {costs[25]:F3}, p95 {costs[47]:F3}.");
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }
}
