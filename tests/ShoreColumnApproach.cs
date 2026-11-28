using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreColumnApproach : AsyncSceneTest
{
    private const float StepM = 0.25f, MarginM = 2f, AgeS = 0.72f, BirthS = 3f;
    private const int StepsPerMeter = 4, VisibleCode = 8;
    private static readonly Vector2I Size = new(560, 320);
    private static readonly Rect2I Crop = new(16, 8, 528, 300);
    private static readonly Vector3 Focus = new(0, 1.05f, 0);
    private static readonly Vector2[] Sites = [new(-0.18f, 0), new(0.70f, 1.10f)];
    private static readonly int[] All = [0, 1, 2, 3], MainColumn = [0], SideJets = [1, 2], InnerJet = [3];
    private readonly Node3D _scene = new();
    private readonly Camera3D _eye = new() { Fov = 23, Near = 0.05f, Far = 100, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
    private Surf _surf;
    private ImageTexture _history;

    private sealed record Shot(byte[] Pixels, int Mass, int Area);
    private readonly record struct Delta(int Brightness, int Contour);
    private sealed class Route
    {
        internal readonly Dictionary<int, Shot> Poses = [];
        internal readonly List<int> Fringe = [];
        internal int PeakMass, PeakArea, Overlap;
        internal float Retained = 1f;
        internal float RefError, StepLight, StepShape, StepOutline;
    }

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("The camera walk requires Forward+.");
        Prepare();
        try
        {
            foreach (var mode in new[] { Surf.SprayResolution.Full, Surf.SprayResolution.Half })
            {
                _surf.Resolution = mode;
                await CheckBand(mode, 17, 32, InnerJet, [0, 1, 2]);
                await CheckBand(mode, 43, 70, SideJets, [0, 3]);
                await CheckAdvancingStrike(mode);
            }
        }
        finally
        {
            _scene.QueueFree();
            await ToSignal(_scene, Node.SignalName.TreeExited);
            _history.Dispose();
        }
        Quit();
    }

    private void Prepare()
    {
        Root.Mode = Window.ModeEnum.Windowed;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = Size;
        Root.Scaling3DScale = 1;
        Root.UseTaa = false;
        Root.Msaa3D = Viewport.Msaa.Disabled;
        Root.AddChild(_scene);
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black, AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White };
        _scene.AddChild(_eye);
        _eye.MakeCurrent();
        _scene.AddChild(new DirectionalLight3D { RotationDegrees = new(-33, -21, 0), LightEnergy = 0.64f });
        _surf = GD.Load<PackedScene>("res://world/weather/surf.tscn").Instantiate<Surf>();
        _scene.AddChild(_surf);
        ShoreSprayEdges.ConfigureFrozenSheet(_surf);
        _surf.Multimesh.InstanceCount = Sites.Length * All.Length;
        BindStrike();
        DrawPanels(All);
    }

    private void BindStrike()
    {
        int side = CoastalImpactGpu.Side;
        using var image = Image.CreateEmpty(side, CoastalImpactGpu.SprayHeight, false, Image.Format.Rgbaf);
        for (int i = 0; i < Sites.Length; i++)
        {
            var pixel = (Vector2I)(Sites[i] + Vector2.One * (side / 2f)).Floor();
            image.SetPixelv(pixel, new Color(BirthS + 0.09f * i, 0f, 0.65f, 1.35f));
            image.SetPixelv(pixel + Vector2I.Down * side, new Color(0.03f, 0.95f, 8.4f, 0f));
        }
        _history = ImageTexture.CreateFromImage(image);
        var mat = (ShaderMaterial)_surf.MaterialOverride;
        mat.SetShaderParameter("coastal_spray_history", _history);
        mat.SetShaderParameter("use_spray_history", true);
        mat.SetShaderParameter("impact_clock", BirthS + AgeS);
        mat.SetShaderParameter("coastal_grid", Vector4.Zero);
        mat.SetShaderParameter("rock_chart", Vector4.Zero);
        mat.SetShaderParameter("u_TideLevel", 0.25f);
        mat.SetShaderParameter("fft_sea_gains", Vector2.Zero);
        mat.SetShaderParameter("particle_wave_gain", 0f);
    }

    private void DrawPanels(int[] panels)
    {
        int instance = 0;
        foreach (var site in Sites)
        foreach (int part in panels)
        {
            _surf.Multimesh.SetInstanceTransform(instance, new Transform3D(Basis.Identity, new Vector3(site.X, 0, site.Y)));
            _surf.Multimesh.SetInstanceCustomData(instance++, new Color(site.X, site.Y, 0, part));
        }
        _surf.Multimesh.VisibleInstanceCount = instance;
    }

    private async Task CheckBand(Surf.SprayResolution mode, int inner, int outer, int[] fringe, int[] without)
    {
        float start = inner == 17 ? 8f : inner - MarginM;
        int last = (int)((outer + MarginM - start) * StepsPerMeter);
        var data = new Route();
        for (int step = 0; step <= last; step += StepsPerMeter)
            await RecordPose(data, step, start + step * StepM, step == 0, step == last, fringe, without);
        if (mode == Surf.SprayResolution.Half && (_surf.HalfSprayViewport == null ||
            _eye.Compositor?.CompositorEffects[0] is not ShoreSprayResolveEffect))
            throw new InvalidOperationException("The overlapping sheets must pass through the actual half-size depth resolve.");
        DrawPanels(All);
        await Walk(data, start, last, approaching: true);
        await Walk(data, start, last, approaching: false);
        CheckMeasurements(mode, inner, outer, data);
    }

    private async Task RecordPose(Route data, int step, float meters, bool inside, bool outside, int[] fringe, int[] without)
    {
        Aim(meters);
        DrawPanels(All);
        var all = await Capture(4);
        data.Poses.Add(step, all);
        data.PeakMass = Math.Max(data.PeakMass, all.Mass);
        data.PeakArea = Math.Max(data.PeakArea, all.Area);
        DrawPanels(without);
        var withoutFading = await Capture(4);
        data.Fringe.Add(Difference(all, withoutFading).Brightness);
        if (inside || outside)
        {
            DrawPanels(MainColumn);
            var main = await Capture(4);
            if (main.Area < 5) throw new InvalidOperationException("The persistent main column left the frame.");
            data.Retained = Math.Min(data.Retained, Overlap(main, all) / (float)main.Area);
            if (inside)
            {
                DrawPanels(fringe);
                data.Overlap = Overlap(main, await Capture(4));
            }
        }
    }

    private async Task Walk(Route data, float start, int last, bool approaching)
    {
        Shot prior = null;
        for (int i = 0; i <= last; i++)
        {
            int step = approaching ? last - i : i;
            Aim(start + step * StepM);
            var current = await Capture(1);
            if (data.Poses.TryGetValue(step, out var settled))
                data.RefError = Math.Max(data.RefError, Difference(current, settled).Brightness / (float)data.PeakMass);
            if (prior != null)
            {
                var change = Difference(prior, current);
                data.StepLight = Math.Max(data.StepLight, Math.Abs(prior.Mass - current.Mass) / (float)data.PeakMass);
                data.StepShape = Math.Max(data.StepShape, change.Brightness / (float)data.PeakMass);
                data.StepOutline = Math.Max(data.StepOutline, change.Contour / (float)data.PeakArea);
            }
            prior = current;
        }
    }

    private async Task CheckAdvancingStrike(Surf.SprayResolution mode)
    {
        const int frames = 30;
        var controls = new Shot[frames];
        DrawPanels(All);
        for (int i = frames - 1; i >= 0; i--)
        {
            SetPlaybackPose(i / (frames - 1f));
            controls[i] = await Capture(4);
        }
        string folder = $"res://.godot/shore-column-walk/{mode}";
        bool save = OS.GetCmdlineUserArgs().Contains("--capture-column-walk");
        if (save) System.IO.Directory.CreateDirectory(ProjectSettings.GlobalizePath(folder));
        float error = 0;
        int peak = controls.Max(s => s.Mass);
        for (int i = 0; i < frames; i++)
        {
            SetPlaybackPose(i / (frames - 1f));
            var shot = await Capture(1, save ? $"{folder}/{i:D3}.png" : null);
            error = Math.Max(error, Difference(controls[i], shot).Brightness / (float)Math.Max(1, peak));
        }
        SetClock(BirthS + AgeS);
        GD.Print($"{mode} playing strike from age 0.42 to 0.90s, 32.8 to 31.2m: moving vs independent same-age pose {error:P2}.");
        if (peak <= 0 || error > 0.045f) throw new InvalidOperationException("Approaching an active crest changed its animation phase.");
    }

    private void SetPlaybackPose(float t)
    {
        Aim(Mathf.Lerp(32.8f, 31.2f, t));
        SetClock(BirthS + Mathf.Lerp(0.42f, 0.90f, t));
    }

    private void SetClock(float clock)
    {
        ((ShaderMaterial)_surf.MaterialOverride).SetShaderParameter("impact_clock", clock);
        var half = _surf.GetNodeOrNull<MultiMeshInstance3D>("HalfSpraySheets");
        if (half?.MaterialOverride is ShaderMaterial capture) capture.SetShaderParameter("impact_clock", clock);
    }

    private void Aim(float meters)
    {
        float yaw = 0.30f * Mathf.Sin(meters * 0.075f);
        var direction = new Vector3(Mathf.Sin(yaw), 0.08f, Mathf.Cos(yaw)).Normalized();
        _eye.LookAtFromPosition(Focus + direction * meters, Focus);
        _eye.ForceUpdateTransform();
    }

    private async Task<Shot> Capture(int settle, string path = null)
    {
        for (int i = 0; i < settle; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var full = SdrReferenceCapture.Read(Root);
        if (full.GetSize() != Size) throw new InvalidOperationException($"Expected {Size}, received {full.GetSize()}.");
        if (path != null && full.SavePng(path) != Error.Ok) throw new System.IO.IOException($"Could not save {path}.");
        using var cut = full.GetRegion(Crop);
        cut.Convert(Image.Format.L8);
        var pixels = cut.GetData();
        int mass = 0, area = 0;
        foreach (byte p in pixels) { mass += p; if (p >= VisibleCode) area++; }
        return new(pixels, mass, area);
    }

    private static Delta Difference(Shot first, Shot next)
    {
        int energy = 0, outline = 0;
        for (int i = 0; i < first.Pixels.Length; i++)
        {
            energy += Math.Abs(first.Pixels[i] - next.Pixels[i]);
            if ((first.Pixels[i] >= VisibleCode) != (next.Pixels[i] >= VisibleCode)) outline++;
        }
        return new(energy, outline);
    }

    private static int Overlap(Shot a, Shot b)
    {
        int covered = 0;
        for (int i = 0; i < a.Pixels.Length; i++)
            if (a.Pixels[i] >= VisibleCode && b.Pixels[i] >= VisibleCode) covered++;
        return covered;
    }

    private static void CheckMeasurements(Surf.SprayResolution mode, int inner, int outer, Route data)
    {
        int maximum = data.Fringe.Max();
        int partial = data.Fringe.Count(value => value > 0.1f * maximum && value < 0.85f * maximum);
        float fadeStep = data.Fringe.Zip(data.Fringe.Skip(1), (a,b) => Math.Abs(a - b)).Max() / (float)Math.Max(maximum, 1);
        GD.Print($"{mode} {inner}..{outer}m walk: main overlap {data.Overlap}px, retained {data.Retained:P1}, " +
            $"fringe peak/end {maximum}/{data.Fringe[^1]}, partial meters {partial}, largest 1m fade {fadeStep:P1}. " +
            $"Quarter-meter brightness {data.StepLight:P1}, silhouette {data.StepOutline:P1}, image {data.StepShape:P1}, " +
            $"moving vs settled {data.RefError:P2}.");
        if (data.Overlap < 2 || data.Retained < 0.80f || maximum < 100 || data.Fringe[^1] > maximum * 0.015f ||
            partial < 3 || fadeStep > 0.40f || data.StepLight > 0.13f || data.StepOutline > 0.30f ||
            data.StepShape > 0.36f || data.RefError > 0.045f)
            throw new InvalidOperationException("The approaching camera must retain the main columns and ease the fringe into view.");
    }
}
