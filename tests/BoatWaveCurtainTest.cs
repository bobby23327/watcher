using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

public partial class BoatWaveCurtainTest : AsyncSceneTest
{
    private static readonly Vector3 Offshore = new(512f, 0f, 820f);
    private static readonly Vector2I Size = new(800, 450);
    private readonly Camera3D _eye = new();
    private SurveyBoat _boat;
    private Ocean _sea;
    private BoatWaveCurtain _curtain;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Boat curtain rendering requires Forward+.");
        PrepareScene();
        CheckHelmAudioIsIndependent();
        _sea.RestoreVoyageWaveTime(84f);
        _sea.SetTideLevel(2.35f);
        _sea._Process(0);
        await CheckSubmergedWhenDry();
        float surface = _sea.SampleRenderedHeight(new(Offshore.X, Offshore.Z));
        CheckBatchedHelmDepths(surface);
        await CheckContactAtWaterline(surface);
        _eye.GlobalPosition = Offshore with { Y = surface - 0.72f };
        await CheckView(Vector3.Forward, 4.49f, "bow");
        await CheckView(Vector3.Right, 1.70f, "starboard");
        await CheckView(Vector3.Left, 1.70f, "port");
        await CheckView(Vector3.Back, 3.89f, "stern");
        await CheckJoinedSpray();
        CheckMovingCrest();
        await CheckRolledHull();
        _eye.GlobalPosition += Vector3.Up * 8f;
        _curtain.Observe(_eye, 1f);
        if (!_curtain.Visible) throw new InvalidOperationException("The curtain is still switched by the eye height.");
        _curtain.Clear();
        if (_curtain.Visible) throw new InvalidOperationException("Leaving the helm did not release the curtain.");
        GD.Print("BoatWaveCurtainTest passed for bow, port, starboard, stern, mesh seams, wave motion and clearing.");
        Quit();
    }

    private void CheckHelmAudioIsIndependent()
    {
        var audio = new ImmersionAudio();
        audio.AddChild(new AudioStreamPlayer { Name = "WaterBed" });
        audio.AddChild(new AudioStreamPlayer { Name = "Plunge" });
        audio.AddChild(new AudioStreamPlayer { Name = "Surface" });
        Root.AddChild(audio);
        var listener = new CoastalSubmersion();
        audio.ListenTo(listener);

        audio.SetHelmOcclusion(0.8f);
        audio._Process(0.10);
        float covered = audio.HelmOcclusion;
        if (covered is <= 0f or >= 0.8f || audio.WaterMix != 0 || audio.ListenerUnderwater)
            throw new InvalidOperationException("Helm coverage must ease in separately from underwater immersion.");
        audio.SetHelmOcclusion(0f);
        audio._Process(0.10);
        if (!(audio.HelmOcclusion > 0f && audio.HelmOcclusion < covered))
            throw new InvalidOperationException("Helm occlusion must release smoothly.");
        audio._Process(4);
        if (audio.HelmOcclusion != 0f) throw new InvalidOperationException("Helm occlusion failed to clear.");
        audio.Free();
        listener.Free();
    }

    private void CheckBatchedHelmDepths(float surface)
    {
        const int Count = HelmWavePlane.Columns * HelmWavePlane.Rows;
        const float SpacingMeters = 0.28f;
        const float DepthToleranceMeters = 0.0001f;
        Span<Vector3> positions = stackalloc Vector3[Count];
        Span<float> depths = stackalloc float[Count];
        for (int index = 0; index < Count; index++)
            positions[index] = (Offshore with { Y = surface }) +
                new Vector3(index % HelmWavePlane.Columns, -0.19f, index / HelmWavePlane.Columns) * SpacingMeters;
        _sea.SampleHelmPlaneDepths(positions, depths);
        for (int index = 0; index < Count; index++)
        {
            var point = positions[index];
            float expected = _sea.SampleRenderedHeight(new(point.X, point.Z)) - point.Y;
            if (Mathf.Abs(depths[index] - expected) > DepthToleranceMeters)
                throw new InvalidOperationException($"Cached helm plane diverged from the rendered surface at {point}.");
        }
    }

    private async Task CheckContactAtWaterline(float surface)
    {
        _eye.Near = 0.20f;
        _eye.GlobalPosition = Offshore with { Y = surface + 0.01f };
        _eye.LookAt(_eye.GlobalPosition + Vector3.Right);
        _eye.ResetPhysicsInterpolation();
        using var settled = await Capture();
        var top = _eye.ProjectPosition(new(Size.X * 0.5f, Size.Y * 0.15f), _eye.Near);
        var bottom = _eye.ProjectPosition(new(Size.X * 0.5f, Size.Y * 0.85f), _eye.Near);
        if (_sea.SampleRenderedHeight(new(top.X, top.Z)) >= top.Y || _sea.SampleRenderedHeight(new(bottom.X, bottom.Z)) <= bottom.Y)
            throw new InvalidOperationException("The waterline fixture requires simultaneously dry and wet viewing rays.");
        _curtain.Observe(_eye, 1f);
        using var contact = await Capture("waterline-contact");
        _eye.Near = 0.05f;
    }

    private async Task CheckJoinedSpray()
    {
        _boat.Configure(at => new BoatWater(_sea.SampleRenderedHeight(at), 30f, Vector2.Zero, Vector2.Zero),
            surfaceHeight: _sea.SampleRenderedHeight);
        _boat.Tie(Offshore, 0f);
        _eye.LookAt(_eye.GlobalPosition + Vector3.Right);
        _eye.ResetPhysicsInterpolation();
        _curtain.Observe(_eye, 1f);
        using var before = await Capture();
        _boat.SetOverwash(_curtain.Overwash);
        for (int tick = 0; tick < 17; tick++) _boat.Step(1f / 60f, Vector2.Zero, nearby: true);
        using var spray = await Capture("rim-spray");
        int changed = ChangedSamples(before, spray, 0.045f);
        GD.Print($"Joined curtain and live whitewater: {changed} changed samples.");
        if (changed < 45) throw new InvalidOperationException("The joined curtain hid the spray above its rim.");
        _boat.SetOverwash(default);
        for (int tick = 0; tick < 90; tick++) _boat.Step(1f / 60f, Vector2.Zero, nearby: true);
    }

    private async Task CheckSubmergedWhenDry()
    {
        _sea.SetTideLevel(0f);
        _sea._Process(0);
        _eye.GlobalPosition = Offshore with { Y = 1.80f };
        _eye.LookAt(_eye.GlobalPosition + Vector3.Right + Vector3.Down * 0.23f);
        _eye.ResetPhysicsInterpolation();
        using var seaOnly = await Capture();
        _curtain.Observe(_eye, 1f);
        if (!_curtain.Visible || _curtain.Mesh.GetSurfaceCount() == 0)
            throw new InvalidOperationException("The underwater curtain must already exist below ordinary water.");
        using var submerged = await Capture("dry-eye");
        int changed = ChangedSamples(seaOnly, submerged, 0.085f);
        GD.Print($"Curtain below the visible sea: {changed} changed samples.");
        if (changed > 50) throw new InvalidOperationException("The underwater curtain showed through the upper sea.");
        _sea.SetTideLevel(2.35f);
        _sea._Process(0);
    }

    private static int ChangedSamples(Image before, Image after, float threshold)
    {
        int changed = 0;
        for (int y = 0; y < Size.Y; y += 4)
        for (int x = 0; x < Size.X; x += 4)
            if (Difference(before.GetPixel(x, y), after.GetPixel(x, y)) > threshold) changed++;
        return changed;
    }

    private void PrepareScene()
    {
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.HdrOutputRequested = false;
        Root.Size = Size;
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new(0.53f, 0.66f, 0.76f), AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new(0.69f, 0.78f, 0.88f), AmbientLightEnergy = 0.85f };
        Root.AddChild(_eye);
        _eye.MakeCurrent();
        _sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        Root.AddChild(_sea);
        _sea.SetProcess(false);
        _sea.EnableVoyage();
        _sea.SetSeaState(new(0.9f, 0f));
        var sun = new DirectionalLight3D { RotationDegrees = new(-42f, -55f, 0f), LightEnergy = 0.82f };
        Root.AddChild(sun);
        _sea.UpdateScattering(sun, _eye.Environment);
        _boat = GD.Load<PackedScene>("res://game/voyage/boat/survey_boat.tscn").Instantiate<SurveyBoat>();
        _boat.Freeze = true;
        Root.AddChild(_boat);
        _boat.GlobalPosition = Offshore;
        _boat.ResetPhysicsInterpolation();
        _sea.BindVoyageHull(_boat);
        _curtain = new BoatWaveCurtain();
        _curtain.Configure(_sea, _boat);
        Root.AddChild(_curtain);
    }

    private async Task CheckView(Vector3 direction, float reach, string label)
    {
        _eye.LookAt(_eye.GlobalPosition + direction);
        _eye.ResetPhysicsInterpolation();
        _curtain.Observe(_eye, 1f);
        if (!_curtain.Visible) throw new InvalidOperationException("The overtopping wave did not create a curtain.");
        using var joined = await Capture(label);
        _sea.Hide();
        using var wall = await Capture();
        _sea.Show();
        Vector3 lateral = Vector3.Up.Cross(direction);
        int checkedPixels = 0;
        foreach (float offset in new[] { -0.55f, 0.15f, 0.52f })
        {
            var point = Offshore + direction * reach + lateral * offset;
            float crest = _sea.SampleRenderedHeight(new(point.X, point.Z));
            foreach (float drop in new[] { 0.055f, 0.22f, 0.45f, 0.65f })
                if (RequireWallPixel(joined, wall, point with { Y = crest - drop }, label)) checkedPixels++;
        }
        if (checkedPixels < 6) throw new InvalidOperationException($"Too few visible probes for the {label} curtain.");
    }

    private bool RequireWallPixel(Image joined, Image curtainOnly, Vector3 point, string label)
    {
        var pixel = (Vector2I)_eye.UnprojectPosition(point).Round();
        if (!new Rect2I(Vector2I.Zero, Size).HasPoint(pixel)) return false;
        Color wall = curtainOnly.GetPixel(pixel.X, pixel.Y);
        Color full = joined.GetPixel(pixel.X, pixel.Y);
        if (Difference(wall, _eye.Environment.BackgroundColor) < 0.075f || Difference(full, wall) > 0.035f)
            throw new InvalidOperationException($"The {label} curtain exposed the ocean underside at {pixel}.");
        return true;
    }

    private void CheckMovingCrest()
    {
        var from = Offshore + new Vector3(1.7f, 0f, -4.25f);
        var to = Offshore + new Vector3(1.7f, 0f, 3.65f);
        var profile = new List<Vector3>();
        _sea.TraceVoyageSurface(from, to, profile);
        float before = profile[0].Y;
        _sea._Process(0.27f);
        profile.Clear();
        _sea.TraceVoyageSurface(from, to, profile);
        if (profile.Count < 5 || Mathf.Abs(profile[0].Y - before) < 0.001f)
            throw new InvalidOperationException("The wall crest did not follow the changing ocean triangles.");
        for (int index = 1; index < profile.Count; index++)
        {
            var point = profile[index - 1].Lerp(profile[index], 0.5f);
            if (Mathf.Abs(_sea.SampleRenderedHeight(new(point.X, point.Z)) - point.Y) > 0.012f)
                throw new InvalidOperationException("The wall roof separated from the rendered sea.");
        }
    }

    private static float Difference(Color a, Color b) => new Vector3(a.R - b.R, a.G - b.G, a.B - b.B).Length();

    private async Task CheckRolledHull()
    {
        _boat.Rotation = new(0.17f, 0.48f, 0.31f);
        _boat.ResetPhysicsInterpolation();
        using var settled = await Capture();
        _curtain.Observe(_eye, 1f);
        var volume = new Aabb(new(-1.30f, -0.8f, -4.10f), new(2.60f, 3.8f, 7.60f));
        var toHull = _boat.GlobalTransform.AffineInverse() * _curtain.GlobalTransform;
        using var arrays = _curtain.Mesh.SurfaceGetArrays(0);
        var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var observer = _curtain.ToLocal(_eye.GlobalPosition);
        bool foundDeepSeal = false;
        for (int index = 0; index < vertices.Length; index += 3)
        {
            var (a, b, c) = (vertices[index], vertices[index + 1], vertices[index + 2]);
            var center = (a + b + c) / 3f;
            if (volume.HasPoint(toHull * center)) throw new InvalidOperationException("The curtain cut through the rolled hull.");
            if (foundDeepSeal || !Mathf.IsEqualApprox(a.Y, b.Y) || !Mathf.IsEqualApprox(b.Y, c.Y)) continue;
            using var hit = Geometry3D.RayIntersectsTriangle(observer, Vector3.Down, a, b, c);
            foundDeepSeal = hit.VariantType != Variant.Type.Nil && hit.AsVector3().Y < observer.Y - 4.9f;
        }
        if (!foundDeepSeal) throw new InvalidOperationException("Looking straight down exposed the open base of the curtain.");
    }

    private async Task<Image> Capture(string label = null)
    {
        for (int index = 0; index < 3; index++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = Root.GetTexture().GetImage();
        if (label != null && Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0
            && image.SavePng($"res://.godot/boat-wave-curtain-{label}.png") != Error.Ok)
            throw new IOException($"Cannot save the {label} wave curtain.");
        return image;
    }
}
