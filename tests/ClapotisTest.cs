using Godot;
using System;
using System.Threading.Tasks;

public partial class ClapotisTest : AsyncSceneTest
{
    private static readonly Vector2 WallCenter = new(-12, 7);
    private static readonly Vector2 Normal = new Vector2(3, 4).Normalized();
    private const float Start = 5f, Rms = 0.9f;

    protected override async Task RunTest()
    {
        var row = new Vector4[16];
        Clapotis.Begin(row, WallCenter, Normal, 12f, Start, Rms);
        CheckWallFit();
        CheckSurveyedFaces(row);
        CheckAntinode(row);
        CheckCrestPinch(row);
        CheckBoundaries(row);
        CheckVelocities(row);
        if (RenderingServer.GetRenderingDevice() != null) await CheckGpu(row);
        Quit();
    }

    private static void CheckWallFit()
    {
        Vector2 tangent = Normal.Orthogonal();
        var cells = new CoastalImpactCell[8];
        for (int i = 0; i < 5; i++) cells[i] = new(WallCenter + tangent * ((i - 2) * 3), Normal, CoastalImpactKind.Rock);
        cells[5] = new(WallCenter + tangent * 16, Normal, CoastalImpactKind.Rock);
        cells[6] = new(WallCenter + Normal, -Normal, CoastalImpactKind.Rock);
        cells[7] = new(WallCenter, Normal, CoastalImpactKind.Beach);
        if (!ClapotisWall.TrySelect(cells, WallCenter, -Normal, out var wall) ||
            !wall.Center.IsEqualApprox(WallCenter) || !wall.SeawardNormal.IsEqualApprox(Normal) || !Mathf.IsEqualApprox(wall.HalfLength, 6))
            throw new InvalidOperationException($"Did not recover the continuous six-metre half wall: {wall}.");
        if (ClapotisWall.TrySelect(cells, WallCenter, Normal, out _))
            throw new InvalidOperationException("A lone or back-facing reflector selected a standing-wave band.");
    }

    private static void CheckAntinode(Vector4[] row)
    {
        const int Frames = 720;
        float period = Mathf.Tau / row[1].Y, speed = row[1].Y * row[1].Z;
        Vector2 p = Clapotis.JetSource(row), maxima = Vector2.Zero;
        float low = float.PositiveInfinity, high = float.NegativeInfinity, nodePeak = 0;
        for (int i = 0; i < Frames; i++)
        {
            float t = Start + period * (3f + (float)i / Frames);
            var wave = Clapotis.Sample(row, p, t);
            Near(wave.Gain, 0, 1e-6f, "antinode background");
            maxima = maxima.Max(new Vector2(Mathf.Abs(wave.Velocity.Y), new Vector2(wave.Velocity.X, wave.Velocity.Z).Length()));
            low = Mathf.Min(low, wave.Offset.Y);
            high = Mathf.Max(high, wave.Offset.Y);
            var node = Clapotis.Sample(row, p - Normal * (row[2].Y * 0.25f), t);
            nodePeak = Mathf.Max(nodePeak, Mathf.Abs(node.Offset.Y));
        }
        float v = maxima.X / speed, h = maxima.Y / speed, excursion = (high - low) / (2 * row[1].Z);
        if (v <= 1.5f || h >= 0.3f || excursion < 1.6f || excursion > 1.8f || nodePeak > 0.33f * row[1].Z)
            throw new InvalidOperationException($"Unexpected standing-wave response {v:F4}, {h:F4}, {excursion:F4}, node {nodePeak:F4}.");
        GD.Print($"Clapotis outer antinode vertical / horizontal speed = {v:F4} / {h:F4} incident, excursion {excursion:F4} incident.");
    }

    private void CheckSurveyedFaces(Vector4[] row)
    {
        var bed = CoastTestSurvey.LoadFormer();
        var station = new Node3D();
        var surface = new MeshInstance3D();
        var horizon = GD.Load<PackedScene>("res://world/weather/horizon.tscn").Instantiate();
        station.AddChild(surface);
        station.AddChild(horizon);
        Root.AddChild(station);
        var geometry = new WaveBarrierGeometry(station, surface, bed);
        var cells = CoastalImpactCells.Build(bed, 0, geometry.WaterlineAt(0, WaveBarrierEffects.CoastalImpact));
        var swell = new Vector2(0.35f, -0.94f).Normalized();
        RequireSurveyedFace(cells, new(-112, -93), swell, 15f, "breakwater");
        RequireSurveyedFace(cells, new(0, -20), -swell, 35f, "cliff");
        var jet = new ClapotisSpray();
        surface.AddChild(jet);
        jet.UpdateJet(row, Start + 3, 1f, 2f);
        var anchor = Clapotis.JetSource(row);
        if (!jet.Visible || jet.Position != new Vector3(anchor.X, 2, anchor.Y))
            throw new InvalidOperationException("Spray is detached from the outer antinode.");
        jet.UpdateJet(row, Start + 3, 0f, 2f);
        if (jet.Visible) throw new InvalidOperationException("Calm retained standing spray.");
        geometry.Shutdown();
        station.Free();
    }

    private static void RequireSurveyedFace(CoastalImpactCell[] cells, Vector2 target, Vector2 heading, float reach, string site)
    {
        if (!ClapotisWall.TrySelect(cells, target, heading, out var wall) || wall.Center.DistanceTo(target) > reach)
            throw new InvalidOperationException($"Missing exposed {site} at {target}. Selected {wall}.");
        GD.Print($"Clapotis {site} center {wall.Center}, outward {wall.SeawardNormal}, half length {wall.HalfLength:F2} m.");
    }

    private static void CheckBoundaries(Vector4[] row)
    {
        float length = row[2].Y, half = row[2].X, t = Start + 11.25f;
        foreach (var p in new[] { WallCenter - Normal * 1.5f, WallCenter + Normal * (1.31f * length),
                     WallCenter + Normal.Orthogonal() * (1.01f * half) })
            if (Clapotis.Sample(row, p, t) != SeaWaveMotion.Identity)
                throw new InvalidOperationException($"Standing wave extended past the wall band at {p}.");
        if (Clapotis.Sample(row, WallCenter, Start) != SeaWaveMotion.Identity)
            throw new InvalidOperationException("An unstarted standing wave changed the sea.");
    }

    private static void CheckCrestPinch(Vector4[] row)
    {
        float peakTime = Start + 3.5f * Mathf.Tau / row[1].Y;
        Vector2 center = Clapotis.JetSource(row), tangent = Normal.Orthogonal();
        var tip = Clapotis.Sample(row, center, peakTime);
        foreach (float sign in new[] { -1f, 1f })
        {
            var flank = Clapotis.Sample(row, center + sign * tangent * (0.4f * row[2].X), peakTime);
            if (flank.Offset.Y >= tip.Offset.Y || sign * tangent.Dot(new(flank.Offset.X, flank.Offset.Z)) >= 0)
                throw new InvalidOperationException("Raised standing crests must gather toward the fixed antinode.");
        }
    }

    private static void CheckVelocities(Vector4[] row)
    {
        const float Step = 0.001f, Tolerance = 0.002f;
        Vector2 p = Clapotis.JetSource(row) + Normal.Orthogonal() * (0.8f * row[2].X);
        foreach (float clock in new[] { Start + 0.65f, Start + 1.74f, Start + 8.77f, Start + 11.32f })
        {
            var wave = Clapotis.Sample(row, p, clock);
            var before = Clapotis.Sample(row, p, clock - Step);
            var after = Clapotis.Sample(row, p, clock + Step);
            var numerical = (after.Offset - before.Offset) / (2 * Step);
            if (numerical.DistanceTo(wave.Velocity) > Tolerance)
                throw new InvalidOperationException($"Clapotis orbital velocity disagrees with its displacement at {clock}.");
            Near((after.Gain - before.Gain) / (2 * Step), wave.GainRate, Tolerance, "gain rate");
        }
    }

    private const string ProbeShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/special/sea_wave_shape.gdshaderinc"
        #include "res://world/weather/special/clapotis.gdshaderinc"
        uniform sampler2D parameters : filter_nearest, repeat_disable;
        uniform vec2 center;
        uniform vec2 normal;
        uniform float clock;
        void fragment() {
            int x = int(UV.x * 8.0), y = int(UV.y * 3.0);
            vec2 p = center + normal * (float(x) * 9.0 - 0.4) + vec2(normal.y, -normal.x) * 9.5;
            SeaWaveShape shape = clapotis(parameters, p, clock);
            COLOR = y == 0 ? vec4(shape.displacement, shape.gain) :
                (y == 1 ? vec4(shape.dx, shape.gain_gradient.x) : vec4(shape.dz, shape.gain_gradient.y));
        }
        """;

    private async Task CheckGpu(Vector4[] row)
    {
        using var rows = Image.CreateEmpty(16, 3, false, Image.Format.Rgbaf);
        for (int i = 0; i < row.Length; i++)
            rows.SetPixel(i, 2, new Color(row[i].X, row[i].Y, row[i].Z, row[i].W));
        using var texture = ImageTexture.CreateFromImage(rows);
        using var shader = new Shader { Code = ProbeShader };
        using var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("parameters", texture);
        material.SetShaderParameter("center", WallCenter);
        material.SetShaderParameter("normal", Normal);
        var vp = new SubViewport { Disable3D = true, UseHdr2D = true, Size = new(8, 3), TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(vp);
        vp.AddChild(new ColorRect { Size = new(8, 3), Material = material });
        foreach (float clock in new[] { Start + 1.4f, Start + 9.7f })
        {
            material.SetShaderParameter("clock", clock);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = vp.GetTexture().GetImage();
            VerifyPixels(row, clock, image);
        }
        vp.Free();
    }

    private static void VerifyPixels(Vector4[] row, float clock, Image image)
    {
        const float Step = 0.006f, Tolerance = 0.002f;
        float worst = 0f;
        for (int i = 0; i < 8; i++)
        {
            var p = WallCenter + Normal * (i * 9 - 0.4f) + Normal.Orthogonal() * 9.5f;
            var shape = Displacement(row, p, clock);
            var dx = (Displacement(row, p + Vector2.Right * Step, clock) - Displacement(row, p - Vector2.Right * Step, clock)) / (2 * Step);
            var dz = (Displacement(row, p + Vector2.Down * Step, clock) - Displacement(row, p - Vector2.Down * Step, clock)) / (2 * Step);
            worst = Mathf.Max(worst, shape.DistanceTo(Pixel(image, i, 0)));
            worst = Mathf.Max(worst, dx.DistanceTo(Pixel(image, i, 1)));
            worst = Mathf.Max(worst, dz.DistanceTo(Pixel(image, i, 2)));
        }
        if (!float.IsFinite(worst) || worst > Tolerance)
            throw new InvalidOperationException($"Clapotis GPU displacement or spatial derivative mismatch: {worst:F6}.");
        GD.Print($"Clapotis GPU displacement / slope maximum error at clock {clock:F2}: {worst:F6}.");
    }

    private static Vector4 Displacement(Vector4[] row, Vector2 p, float clock)
    {
        var motion = Clapotis.Sample(row, p, clock);
        return new(motion.Offset.X, motion.Offset.Y, motion.Offset.Z, motion.Gain);
    }

    private static Vector4 Pixel(Image image, int x, int y)
    {
        Color c = image.GetPixel(x, y);
        return new(c.R, c.G, c.B, c.A);
    }

    private static void Near(float value, float expected, float tolerance, string field)
    {
        if (!float.IsFinite(value) || Mathf.Abs(value - expected) > tolerance)
            throw new InvalidOperationException($"Clapotis {field}: {value} vs {expected}.");
    }
}
