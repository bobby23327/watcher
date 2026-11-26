using Godot;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

public partial class RainSplashInterpolationTest : AsyncSceneTest
{
    private enum Coverage { Center, LeftEdge, RightEdge, Empty }
    private const int Capacity = 1024;
    private static readonly float[] DeckX = [-0.8f, 0.8f, -0.7f, 0.7f, 0.7f, -0.7f, 0.8f, -0.8f];
    private readonly RainSplashes.SlotOwner[] _owners = new RainSplashes.SlotOwner[Capacity];
    private readonly float[] _packed = new float[Capacity * 16];
    private SubViewport _before, _after;
    private MultiMesh _individual, _candidate;
    private RainSplashes _candidateNode;
    private ImpactSurface _surface;
    private int _tick, _frames, _midFrames;
    private readonly bool[] _movedWithinTick = new bool[DeckX.Length];

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new InvalidOperationException("A real renderer is required for interpolation readback.");
        Root.HdrOutputRequested = false;
        PhysicsInterpolation = true;
        Engine.PhysicsTicksPerSecond = 10;
        Engine.MaxFps = 100;
        var deck = new MeshInstance3D { Mesh = new BoxMesh(), Visible = false };
        Root.AddChild(deck);
        _surface = new ImpactSurface(deck, true);
        var material = new ShaderMaterial { Shader = new Shader { Code = "shader_type spatial; render_mode unshaded, cull_disabled; varying vec4 tint; void vertex(){tint=INSTANCE_CUSTOM;} void fragment(){ALBEDO=vec3(0.85, tint.r, tint.b);}" } };
        _before = CreateView(material, false, out _individual);
        _after = CreateView(material, true, out _candidate);
        PhysicsFrame += Submit;
        await CompareFrames();
        PhysicsFrame -= Submit;
        Require(_midFrames >= 6 && _movedWithinTick[1] && _movedWithinTick[2] && _movedWithinTick[5], "Did not observe intermediate geometry on sparse, dense and swapped-slot ticks.");
        await VerifyBounds();
        GD.Print($"Rain splash interpolation: {_frames} paired GPU frames, {_midFrames} at fractions 0.2–0.8, identical RGBA and intermediate motion for sparse, dense and swapped slots.");
        Quit();
    }

    private SubViewport CreateView(ShaderMaterial material, bool candidate, out MultiMesh mesh)
    {
        var environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black };
        var view = AddView(new World3D { Environment = environment }, 4);
        var quad = new QuadMesh { Size = new Vector2(0.24f, 0.18f), Material = material };
        var bounds = new Aabb(-Vector3.One * 30, Vector3.One * 60);
        if (candidate)
        {
            _candidateNode = new RainSplashes { Name = "Splashes", CustomAabb = bounds, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.On };
            view.AddChild(_candidateNode);
            _candidateNode.SetPhysicsProcess(false);
            mesh = _candidateNode.Multimesh;
            mesh.Mesh = quad;
            return view;
        }
        mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = quad, InstanceCount = Capacity, VisibleInstanceCount = 0 };
        view.AddChild(new MultiMeshInstance3D { Name = "Splashes", Multimesh = mesh, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.On,
            CustomAabb = bounds });
        return view;
    }

    private SubViewport AddView(World3D world, float distance)
    {
        var view = new SubViewport { Size = new Vector2I(128, 64), World3D = world, TransparentBg = true,
            UseTaa = false, UseDebanding = false, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(view);
        view.AddChild(new Camera3D { Position = Vector3.Back * distance, Current = true, Projection = Camera3D.ProjectionType.Orthogonal,
            Size = 2, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off });
        return view;
    }

    private void Submit()
    {
        int phase = _tick++ % DeckX.Length;
        bool bulk = phase is >= 2 and <= 5;
        int count = bulk ? RainSplashes.BulkThreshold : 2;
        _surface.Owner.Position = Vector3.Right * DeckX[phase];
        _surface.CaptureFrames((ulong)_tick, Transform3D.Identity);
        var slots = MemoryMarshal.Cast<float, RainSplashes.InstanceData>(_packed);
        bool dirty = false;
        for (int i = 0; i < count; i++)
        {
            int id = i < 2 && phase >= 5 ? 1 - i : i;
            float x = id < 2 ? -0.25f + id * 0.6f : 20 + id * 0.001f;
            var local = Transform3D.Identity.Translated(Vector3.Right * x);
            float age = (phase == 4 ? 3 : phase) * 0.035f;
            var hit = new RainSplashes.Strike((ulong)id + 1, _surface, local, age, 0.2f + 0.4f * (id % 2));
            _individual.SetInstanceTransform(i, _surface.Owner.GlobalTransform * local);
            _individual.SetInstanceCustomData(i, new Color(age, 1, hit.Seed, 1));
            dirty |= RainSplashes.StageStrike(_candidate, i, ref _owners[i], ref slots[i], hit, bulk);
        }
        if (bulk && dirty) _candidate.Buffer = _packed;
        _individual.VisibleInstanceCount = count;
        _candidate.VisibleInstanceCount = count;
    }

    private async Task CompareFrames()
    {
        int previousTick = -1;
        double previousX = -1;
        while (_tick < 25)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (_tick < 3) continue;
            using var before = _before.GetTexture().GetImage();
            using var after = _after.GetTexture().GetImage();
            var pixels = before.GetData();
            Require(pixels.AsSpan().SequenceEqual(after.GetData()), $"RGBA differs at tick {_tick}, fraction {Engine.GetPhysicsInterpolationFraction():F3}.");
            double centerX = CenterX(before);
            int phase = (_tick - 1) % DeckX.Length;
            if (_tick == previousTick && Math.Abs(centerX - previousX) > 0.4) _movedWithinTick[phase] = true;
            previousTick = _tick;
            previousX = centerX;
            _frames++;
            if (Engine.GetPhysicsInterpolationFraction() is > 0.2 and < 0.8) _midFrames++;
        }
    }

    private static double CenterX(Image frame)
    {
        int sum = 0, count = 0;
        for (int y = 0; y < frame.GetHeight(); y++)
        for (int x = 0; x < frame.GetWidth(); x++)
            if (frame.GetPixel(x, y).R > 0.55f) { sum += x; count++; }
        Require(count > 8, "Expected visible splash geometry on both views.");
        return (double)sum / count;
    }

    private async Task VerifyBounds()
    {
        var farBefore = AddView(_before.World3D, 45);
        var farAfter = AddView(_after.World3D, 45);
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        var bounds = new Aabb(-Vector3.One * 8, Vector3.One * 16);
        _before.GetNode<MultiMeshInstance3D>("Splashes").CustomAabb = bounds;
        _candidateNode.UpdateBounds(Vector3.Zero);
        Require(_candidateNode.CustomAabb == bounds && _candidate.CustomAabb == bounds, "Rain node and resource bounds diverged.");
        foreach (var mesh in new[] { _individual, _candidate })
        {
            mesh.SetInstanceTransform(0, Transform3D.Identity.Translated(Vector3.Right * 6.94f));
            mesh.SetInstanceCustomData(0, new Color(0.22f, 1, 0.65f, 1));
            mesh.VisibleInstanceCount = 1;
            mesh.ResetInstancesPhysicsInterpolation();
        }
        Coverage[] positions = [Coverage.Center, Coverage.LeftEdge, Coverage.RightEdge, Coverage.Empty];
        for (int i = 0; i < positions.Length; i++)
        {
            var near = positions[i];
            var far = positions[(i + 1) % positions.Length];
            Aim(_before, near); Aim(_after, near); Aim(farBefore, far); Aim(farAfter, far);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            VerifyCoverage(_before, _after, near);
            VerifyCoverage(farBefore, farAfter, far);
        }
        var computed = _individual.GetAabb();
        Require(computed.End.X > 19 && _candidate.GetAabb() == bounds, "The original backend bounds should include the hidden slots.");
        GD.Print($"Rain splash AABB: 8 near/far image pairs matched at center, left edge, right edge and offscreen; one visible slot, original automatic box ends at x={computed.End.X:F2}, candidate x={bounds.End.X:F2}.");
    }

    private static void Aim(SubViewport view, Coverage coverage)
    {
        float offset = coverage switch { Coverage.Center => 0, Coverage.LeftEdge => 2.05f, Coverage.RightEdge => -2.05f,
            Coverage.Empty => 15, _ => throw new ArgumentOutOfRangeException(nameof(coverage)) };
        var camera = view.GetCamera3D();
        camera.Position = new Vector3(6.94f + offset, 0, camera.Position.Z);
    }

    private static void VerifyCoverage(SubViewport before, SubViewport after, Coverage coverage)
    {
        using var expected = before.GetTexture().GetImage();
        using var actual = after.GetTexture().GetImage();
        Require(expected.GetData().AsSpan().SequenceEqual(actual.GetData()), $"Mesh bounds changed {coverage} pixels.");
        int mid = actual.GetHeight() / 2, width = actual.GetWidth();
        for (int y = 0; coverage == Coverage.Empty && y < actual.GetHeight(); y++)
        for (int x = 0; x < width; x++) Require(actual.GetPixel(x, y).R < 0.55f, "Expected an empty view.");
        if (coverage != Coverage.Empty)
        {
            int x = coverage == Coverage.LeftEdge ? 0 : coverage == Coverage.RightEdge ? width - 1 : width / 2;
            Require(actual.GetPixel(x, mid).R > 0.55f, $"Expected geometry at {coverage}.");
        }
    }

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
