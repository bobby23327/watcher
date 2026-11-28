using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class GroundTracksTest : AsyncSceneTest
{
    private readonly Camera3D _eye = new() { Fov = 40 };
    private readonly GroundTracks _tracks = new();
    private readonly List<Footfall> _steps = new();
    private Island _island;
    private PatrolPlayer _walker;
    private float _water = -20;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Ground relief needs Forward+.");
        SetUp();
        await WalkOnBeach();
        var beach = _steps[0];
        Observe(beach.Position);
        using var clean = await Capture("sand-clean");
        foreach (var foot in _steps) _tracks.Plant(foot);
        using var fresh = await Capture("sand-fresh");
        _water = beach.Position.Y + 0.25f;
        AdvanceSea(2.2f);
        using var receding = await Capture("sand-washed");
        AdvanceSea(6);
        using var cleanAgain = await Capture("sand-erased");
        float freshDelta = Difference(clean, fresh), washedDelta = Difference(clean, receding);
        if (freshDelta < 0.001f || washedDelta < freshDelta * 0.08f || washedDelta > freshDelta * 0.85f
            || Difference(clean, cleanAgain) > 0.0001f)
            throw new InvalidOperationException($"Sand wash regression: fresh {freshDelta:F5}, partial {washedDelta:F5}, erased {Difference(clean, cleanAgain):F5}.");
        await CheckHighGround(_steps[1]);
        await CheckPeat();
        await CheckOverlappingCells(beach);
        CheckAdditionalSediment();
        await CheckOriginShift(beach);
        GD.Print($"Ground tracks passed. Sand mean RGB change fresh={freshDelta:F5}, partly washed={washedDelta:F5}.");
        Quit();
    }

    private void SetUp()
    {
        Root.Size = new Vector2I(840, 540);
        _island = GD.Load<PackedScene>("res://world/island/island.tscn").Instantiate<Island>();
        Root.AddChild(_island);
        foreach (var grass in _island.GetNode("Woodland/Grasses").GetChildren().Cast<MultiMeshInstance3D>())
            grass.SetInstanceShaderParameter("environment_seconds", 0f);
        Root.AddChild(_tracks);
        _tracks.Bind(_island, p => p.Y < _steps[0].Position.Z + _island.GlobalPosition.Z + 0.5f ? _water : -20);
        _tracks.SetProcess(false);
        _walker = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        Root.AddChild(_walker);
        _walker.ConfigureWater(_ => -20);
        _walker.Planted += _steps.Add;
        Root.AddChild(_eye);
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White, AmbientLightEnergy = 0.45f };
        _eye.MakeCurrent();
        var sun = new DirectionalLight3D { LightEnergy = 1.45f };
        Root.AddChild(sun);
        sun.LookAtFromPosition(new Vector3(-1.5f, 0.55f, 0.6f), Vector3.Zero);
    }

    public override void _Finalize()
    {
        if (_walker != null) _walker.Planted -= _steps.Add;
        base._Finalize();
    }

    private async Task WalkOnBeach()
    {
        _walker.GlobalRotation = Vector3.Up * Mathf.Pi;
        _walker.PlaceEye(new Vector3(-8, 2.5f + SurveyWalker.EyeHeight, 29));
        for (int i = 0; i < 75; i++) await ToSignal(this, SignalName.PhysicsFrame);
        if (!_walker.IsOnFloor() || _steps.Count != 0) throw new InvalidOperationException("Idle player must leave clean sand.");
        Input.ActionPress("survey_forward");
        for (int i = 0; i < 180 && _steps.Count < 3; i++) await ToSignal(this, SignalName.PhysicsFrame);
        Input.ActionRelease("survey_forward");
        _walker.SetControlled(false);
        if (_steps.Count != 3 || _steps[0].Left == _steps[1].Left || _steps[1].Left == _steps[2].Left
            || _steps.Any(s => GroundSurface.AcousticsAt(s.Collider) != SurfaceAcoustics.Sand) || _steps[1].Position.Z <= _steps[0].Position.Z + 0.5f)
            throw new InvalidOperationException("Expected three alternating grounded boot contacts on the shell beach.");
    }

    private void CheckAdditionalSediment()
    {
        var patch = new StaticBody3D();
        var original = (ShaderMaterial)_island.GetNode<MeshInstance3D>("Littoral/ContinentalShelf").MaterialOverride;
        var material = new ShaderMaterial { Shader = original.Shader, ResourceLocalToScene = true };
        var mesh = new MeshInstance3D { MaterialOverride = material };
        patch.AddChild(mesh);
        patch.AddChild(new SedimentFootprints { SurfaceMesh = mesh });
        _island.AddChild(patch);
        var step = new Footfall(patch, new Vector3(8, 13, 19), Vector3.Back, true, 0);
        _tracks.Plant(step);
        using var poses = material.GetShaderParameter("sole_poses").As<Texture2D>().GetImage();
        bool present = Enumerable.Range(0, poses.GetWidth()).Any(i =>
        {
            var p = poses.GetPixel(i, 0);
            return step.Position.IsEqualApprox(new(p.R, p.G, p.B)) && poses.GetPixel(i, 1).A > 0;
        });
        if (!present) throw new InvalidOperationException("The new sediment patch did not register a tidal footprint.");
        patch.Free();
        if (material.GetShaderParameter("sole_poses").AsGodotObject() != null)
            throw new InvalidOperationException("Removed sediment still retains the footprint field.");
    }

    private async Task CheckHighGround(Footfall dryFoot)
    {
        Observe(dryFoot.Position);
        using var before = await Capture();
        _tracks._Process(15);
        using var after = await Capture();
        if (Difference(before, after) > 0.0001f) throw new InvalidOperationException("Water scoured a neighbouring dry footprint.");
        _tracks.EnvironmentRate = 0;
        _tracks.Plant(_steps[0]);
        Observe(_steps[0].Position);
        using var paused = await Capture();
        _tracks._Process(20);
        using var still = await Capture();
        if (Difference(paused, still) > 0.0001f) throw new InvalidOperationException("Paused sea erased a print.");
        _tracks.EnvironmentRate = 1;
    }

    private async Task CheckPeat()
    {
        var turf = _island.GetNode<MeshInstance3D>("Woodland/MeadowTurf");
        var faces = turf.Mesh.GetFaces();
        int face = Enumerable.Range(0, faces.Length / 3).Select(i => i * 3)
            .Where(i => (faces[i + 2] - faces[i]).Cross(faces[i + 1] - faces[i]).Normalized().Y > 0.85f)
            .MaxBy(i => (faces[i + 2] - faces[i]).Cross(faces[i + 1] - faces[i]).LengthSquared());
        var center = turf.ToGlobal((faces[face] + faces[face + 1] + faces[face + 2]) / 3);
        var ray = PhysicsRayQueryParameters3D.Create(center + Vector3.Up * 0.2f, center - Vector3.Up * 0.2f);
        var hit = _island.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        var foot = new Footfall(hit["collider"].As<Node>(), hit["position"].AsVector3(), Vector3.Forward, false, 0.5f);
        Observe(center);
        using var clean = await Capture("peat-clean");
        _tracks.Plant(foot);
        using var pressed = await Capture("peat-pressed");
        _tracks._Process(30);
        using var later = await Capture();
        if (Difference(clean, pressed) < 0.0008f || Difference(pressed, later) > 0.0001f)
            throw new InvalidOperationException($"Peat compression regression at {center}: {Difference(clean, pressed):F5}.");
    }

    private void Observe(Vector3 center) =>
        _eye.LookAtFromPosition(center + new Vector3(0.34f, 0.84f, 0.69f), center, Vector3.Up);

    private async Task CheckOverlappingCells(Footfall foot)
    {
        using var field = new FootprintField();
        var shelf = _island.GetNode<MeshInstance3D>("Littoral/ContinentalShelf");
        field.Bind((ShaderMaterial)shelf.MaterialOverride);
        Observe(foot.Position);
        using var clean = await Capture();
        field.Stamp(foot.Position, foot, true);
        using var first = await Capture();
        // These live prints share the grid cells but belong to a different elevation.
        for (int i = 1; i < FootprintField.Capacity; i++)
            field.Stamp(foot.Position + Vector3.Up, foot, true);
        using var crowded = await Capture();
        field.Stamp(foot.Position + Vector3.Up, foot, true);
        using var reused = await Capture();
        if (Difference(clean, first) < 0.001f || Difference(first, crowded) > 0.0001f || Difference(clean, reused) > 0.0001f)
            throw new InvalidOperationException("A crowded footprint cell lost a live print or retained a recycled slot.");
    }

    private void AdvanceSea(float seconds)
    {
        for (int frame = 0; frame < Mathf.RoundToInt(seconds * 60); frame++) _tracks._Process(1.0 / 60);
    }

    private async Task CheckOriginShift(Footfall foot)
    {
        var shift = new Vector3(-512, 0, -1024);
        _tracks.Plant(foot);
        _tracks.EnvironmentRate = 0;
        _island.Position += shift;
        _island.ResetPhysicsInterpolation();
        _tracks._Process(0);
        Observe(foot.Position + shift);
        using var rebased = await Capture("sand-rebased");
        _tracks.EnvironmentRate = 1;
        AdvanceSea(6);
        using var washed = await Capture("sand-rebased-washed");
        float difference = Difference(rebased, washed);
        if (difference < 0.001f)
            throw new InvalidOperationException($"The rebased sand print was missing or sampled water at its former position ({difference:F5}).");
        GD.Print($"Rebased sand mean RGB change after wash={difference:F5}.");
    }

    private async Task<Image> Capture(string name = null)
    {
        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = SdrReferenceCapture.Read(Root);
        if (name != null && System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0 &&
            image.SavePng($"res://.godot/ground-track-{name}.png") != Error.Ok)
            throw new InvalidOperationException("Cannot save ground track reference.");
        return image;
    }

    private static float Difference(Image a, Image b)
    {
        double sum = 0;
        for (int y = 0; y < a.GetHeight(); y += 2)
        for (int x = 0; x < a.GetWidth(); x += 2)
        {
            var d = a.GetPixel(x, y) - b.GetPixel(x, y);
            sum += Math.Abs(d.R) + Math.Abs(d.G) + Math.Abs(d.B);
        }
        return (float)(4 * sum / (3 * a.GetWidth() * a.GetHeight()));
    }
}
