using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreDebrisTest : AsyncSceneTest, IDriftSea
{
    private Strandline _strand;
    private ShoreBody[] _pieces;
    private float _level;
    private Vector2 _flow;
    public float SampleHeight(Vector2 p) => _level + 0.12f * (p.X + 10);
    public DriftWater SampleDrift(Vector2 p) => new(SampleHeight(p), _flow);
    public float MeanDepthAt(Vector2 p) => 5;
    public float WaveRmsMeters => 0;

    protected override async Task RunTest()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(station);
        _strand = station.GetNode<Strandline>("BasaltIsland/Littoral/ShingleAndWrack");
        _pieces = _strand.GetChildren().OfType<ShoreBody>().ToArray();
        Require(_pieces.Length == _strand.GetBoneCount(), "Each piece needs its own pose.");
        Require(_pieces.Any(b => b.Position.X < -32), "The outer island needs loose rocks.");
        await CheckSea(station);
        Root.RemoveChild(station);
        station.Free();
        await CheckSwash();
        Quit();
    }

    private async Task CheckSea(WatchStation station)
    {
        var initial = _pieces.Select(p => p.Position).ToArray();
        if (OS.GetCmdlineUserArgs().Contains("--capture")) await CaptureWaves(station);
        else await Frames(240);
        foreach (var kind in Enum.GetValues<ShoreBody.MaterialKind>())
        {
            var moved = _pieces.Select((p, i) => (p, delta: p.Position.DistanceTo(initial[i])))
                .Where(sample => sample.p.Kind == kind).ToArray();
            GD.Print($"{kind}: {moved.Count(sample => !sample.p.Freeze)}/{moved.Length} wetted, max travel {moved.Max(sample => sample.delta):F3} m.");
        }
        Require(_pieces.Any(b => b.Kind == ShoreBody.MaterialKind.Plank && !b.Freeze), "The live sea never reached a board.");
        Require(_pieces.Any(b => b.Kind == ShoreBody.MaterialKind.Driftwood && !b.Freeze), "The live sea never reached loose driftwood.");
        Require(_pieces.Any(b => b.Freeze && b.Position.Y > 0.9f), "High dry pieces should remain seated.");
    }

    private async Task CaptureWaves(WatchStation station)
    {
        Root.Size = new Vector2I(800, 450);
        var camera = new Camera3D { Fov = 58 };
        station.AddChild(camera);
        var board = _pieces.Where(p => p.Kind == ShoreBody.MaterialKind.Plank).MinBy(p => Mathf.Abs(p.Position.X + 10));
        var target = board.Position;
        camera.LookAtFromPosition(target + new Vector3(1.0f, 1.7f, -3.2f), target);
        camera.MakeCurrent();
        for (int i = 0; i < 48; i++)
        {
            await Frames(5);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var frame = SdrReferenceCapture.Read(Root);
            if (frame.SavePng($"res://.godot/strandline-frame-{i:D2}.png") != Error.Ok)
                throw new InvalidOperationException("Could not save the wave interaction frame.");
        }
    }

    private async Task CheckSwash()
    {
        var island = GD.Load<PackedScene>("res://world/island/island.tscn").Instantiate<Node3D>();
        Root.AddChild(island);
        _strand = island.GetNode<Strandline>("Littoral/ShingleAndWrack");
        _pieces = _strand.GetChildren().OfType<ShoreBody>().ToArray();
        _level = -2;
        _strand.BindOcean(this);
        var board = _pieces.Where(p => p.Kind == ShoreBody.MaterialKind.Plank).MinBy(p => Mathf.Abs(p.Position.X + 10));
        var stone = Nearby(board, ShoreBody.MaterialKind.Pebble);
        var shell = Nearby(board, ShoreBody.MaterialKind.Shell);
        await Frames(18);
        var start = board.Transform;
        var stoneStart = stone.Position;
        var shellStart = shell.Position;
        Require(board.Freeze && stone.Freeze && shell.Freeze, "Dry objects moved.");
        _flow = new Vector2(0, -2.4f);
        for (int i = 0; i < 90; i++) { _level += 0.048f; await Frames(1); }
        _flow = Vector2.Zero;
        await Frames(150);
        float surface = _level + 0.12f * (board.Position.X + 10);
        Require(Mathf.Abs(surface - board.Position.Y) < 0.12f, $"Plank missed its waterline: {surface} vs {board.Position.Y}.");
        Require(board.GlobalBasis.Y.X < -0.04f, $"Plank did not follow the surface slope: {board.GlobalBasis.Y}.");
        Require(stone.Position.Y < surface - 0.6f && stone.Position.DistanceTo(stoneStart) > 0.025f, "Pebble did not move along the bed.");
        Require(shell.Position.DistanceTo(shellStart) > 0.05f && shell.Position.Y < surface - 0.4f, "Shell did not wash along the bed.");
        await CheckStranding(board, start);
        Root.RemoveChild(island);
        island.Free();
    }

    private async Task CheckStranding(ShoreBody board, Transform3D start)
    {
        _strand.EnvironmentRate = 0;
        await Frames(2);
        var held = board.Transform;
        await Frames(24);
        Require(board.Transform.IsEqualApprox(held), "The paused board moved.");
        _strand.EnvironmentRate = 1;
        await Frames(8);
        Require(Mathf.Abs(board.Position.Y - held.Origin.Y) < 0.02f, "Resuming still water changed the draft.");
        var crest = board.Position;
        var backwash = new Vector2(0.1f, 1.4f);
        _flow = backwash;
        for (int i = 0; i < 80; i++) { _level -= 0.008f; await Frames(1); }
        float travel = SiteLayout.Horizontal(board.Position - crest).Dot(backwash.Normalized());
        Require(travel > 0.15f, $"Board travelled {travel:F3} m along the receding flow; crest {crest}, now {board.Position}.");
        _flow = Vector2.Zero;
        _level = -2;
        await Frames(210);
        var landed = board.Transform;
        await Frames(48);
        Require(board.Position.Y < held.Origin.Y - 0.5f && board.Position.DistanceTo(landed.Origin) < 0.01f, "Board failed to strand.");
        Require(SiteLayout.Horizontal(board.Position - start.Origin).Length() > 0.08f, "Board returned to its spawn point.");
        var pose = _strand.GetBonePose(_strand.FindBone(board.Name));
        Require(pose.Origin.DistanceTo(board.Position) < 0.002f && pose.Basis.Y.DistanceTo(board.Basis.Y) < 0.002f,
            $"Rendered pose differs from the hull: {pose} vs {board.Transform}.");
        GD.Print($"Board stranded {SiteLayout.Horizontal(board.Position - start.Origin).Length():F2} m from its starting position.");
    }

    private ShoreBody Nearby(ShoreBody body, ShoreBody.MaterialKind kind) =>
        _pieces.Where(p => p.Kind == kind).MinBy(p => p.Position.DistanceSquaredTo(body.Position));

    private async Task Frames(int frames)
    {
        for (int i = 0; i < frames; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
