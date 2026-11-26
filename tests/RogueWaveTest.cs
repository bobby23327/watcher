using Godot;
using System;
using System.Threading.Tasks;

public partial class RogueWaveTest : AsyncSceneTest
{
    private const int Slots = 16, PhaseCases = 8;
    private const float Start = 19f, SpatialStep = 0.04f;
    private static readonly Vector2 Target = new(-32f, 72f), Heading = new(0.8f, -0.6f);
    private readonly Vector4[] _row = new Vector4[Slots];
    private float Focus => _row[0].Z;

    protected override async Task RunTest()
    {
        foreach (float rms in new[] { 0.65f, 1.88f })
        {
            float end = RogueWave.Begin(_row, Target, Heading, Start, rms);
            CheckFocus(rms);
            CheckDecay(rms, end);
        }
        CheckVelocity();
        CheckFolding();
        if (RenderingServer.GetRenderingDevice() != null) await CheckGpu();
        Quit();
    }

    private void CheckFocus(float rms)
    {
        float worst = float.MaxValue, shallowestTrough = float.MinValue;
        for (int caseIndex = 0; caseIndex < PhaseCases; caseIndex++)
        {
            float phase = Mathf.Tau * caseIndex / PhaseCases;
            float trough = float.MaxValue, crest = float.MinValue;
            for (int i = -300; i <= 60; i++)
            {
                float t = i / 60f;
                float height = WorldHeight(Focus + t, phase, rms);
                if (t < -1.5f) trough = Math.Min(trough, height);
                if (t >= -1f) crest = Math.Max(crest, height);
            }
            worst = Math.Min(worst, (crest - trough) / (4f * rms));
            shallowestTrough = Math.Max(shallowestTrough, trough / rms);
        }
        GD.Print($"Rogue at RMS {rms:F2} m over {PhaseCases} background phases: worst H/Hs {worst:F3}, shallowest leading trough {shallowestTrough:F3} RMS.");
        if (worst < 2.1f || shallowestTrough > -1.5f) throw new InvalidOperationException("The focused wave lost its leading trough or required height.");
    }

    // The regular carrier has known Hs=4*rms. Observe a fixed world point after horizontal orbit.
    private float WorldHeight(float clock, float backgroundPhase, float rms)
    {
        float amplitude = Mathf.Sqrt(2) * rms;
        float k = Mathf.Tau / 80f, omega = Mathf.Sqrt(FftSeaSpectrum.Gravity * k);
        var source = Target;
        for (int i = 0; i < 20; i++)
        {
            var wave = RogueWave.Sample(_row, source, clock);
            float phase = (source - Target).Dot(Heading) * k - omega * clock + backgroundPhase;
            var (s, c) = MathF.SinCos(phase);
            var offset = new Vector2(wave.Offset.X, wave.Offset.Z) - Heading * (s * amplitude * wave.Gain);
            var residual = source + offset - Target;
            if (residual.LengthSquared() < 0.000001f) return wave.Offset.Y + wave.Gain * c * amplitude;
            source -= residual;
        }
        throw new InvalidOperationException("Failed to invert the rogue wave's horizontal displacement.");
    }

    private void CheckDecay(float rms, float end)
    {
        if (RogueWave.Sample(_row, Target, Start) != SeaWaveMotion.Identity ||
            RogueWave.Sample(_row, Target, end) != SeaWaveMotion.Identity)
            throw new InvalidOperationException("The event must begin and end at the unmodified background.");
        float residue = 0;
        for (int x = -4; x <= 4; x++)
        for (int z = -4; z <= 4; z++)
        {
            var p = Target + new Vector2(x * 18, z * 18);
            var late = RogueWave.Sample(_row, p, Focus + 10f);
            residue = Math.Max(residue, late.Offset.Length() / rms + 1f - late.Gain);
        }
        var far = RogueWave.Sample(_row, Target + Heading * 270f, Focus);
        GD.Print($"Rogue at +10 wave seconds: maximum residual {residue:F4} RMS, 270 m upwave offset {far.Offset.Length():F5} m.");
        if (residue > 0.06f || far.Offset.Length() > 0.001f) throw new InvalidOperationException("Rogue event escaped its time or spatial window.");
    }

    private void CheckVelocity()
    {
        const float Dt = 1f / 128f;
        float error = 0;
        foreach (float t in new[] { -11f, -5f, -2.5f, 0f, 1.5f, 5f, 10f })
        foreach (var p in new[] { Target, Target + new Vector2(13, -7), Target - Heading * 35f, Target + Heading * 236f })
        {
            var wave = RogueWave.Sample(_row, p, Focus + t);
            var before = RogueWave.Sample(_row, p, Focus + t - Dt);
            var after = RogueWave.Sample(_row, p, Focus + t + Dt);
            error = Math.Max(error, ((after.Offset - before.Offset) / (2 * Dt) - wave.Velocity).Length());
            error = Math.Max(error, Math.Abs((after.Gain - before.Gain) / (2 * Dt) - wave.GainRate));
        }
        GD.Print($"Rogue analytic velocity / envelope derivative difference {error:F6}.");
        if (error > 0.002f) throw new InvalidOperationException("Rogue displacement and velocity disagree.");
    }

    private void CheckFolding()
    {
        float minJacobian = float.MaxValue;
        for (int x = -60; x <= 60; x += 3)
        for (int z = -54; z <= 54; z += 3)
        for (int t = -5; t <= 5; t++)
        {
            var p = Target + new Vector2(x, z);
            var dx = Slope(p, Focus + t, Vector2.Right);
            var dz = Slope(p, Focus + t, Vector2.Down);
            minJacobian = Math.Min(minJacobian, (1f + dx.X) * (1f + dz.Z) - dx.Z * dz.X);
        }
        GD.Print($"Rogue minimum horizontal mapping determinant {minJacobian:F4}.");
        if (minJacobian < 0.5f) throw new InvalidOperationException("Folded or ill-conditioned rogue wave.");
    }

    private Vector4 Slope(Vector2 p, float t, Vector2 axis)
    {
        var plus = RogueWave.Sample(_row, p + SpatialStep * axis, t);
        var minus = RogueWave.Sample(_row, p - SpatialStep * axis, t);
        var d = (plus.Offset - minus.Offset) / (2 * SpatialStep);
        return new(d.X, d.Y, d.Z, (plus.Gain - minus.Gain) / (2 * SpatialStep));
    }

    private const string Probe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/special/sea_wave_shape.gdshaderinc"
        #include "res://world/weather/special/rogue_wave.gdshaderinc"
        uniform sampler2D event_rows : filter_nearest, repeat_disable;
        uniform vec2 probe_focus;
        uniform float seconds;
        void fragment() {
            ivec2 cell = ivec2(FRAGCOORD.xy);
            vec2 p = probe_focus + vec2(float(cell.x - 5) * 7.5, float(cell.y / 4 - 2) * 9.0);
            SeaWaveShape shape = rogue_wave(event_rows, p, seconds);
            if (cell.y % 4 == 0) COLOR = vec4(shape.displacement, 1.0);
            else if (cell.y % 4 == 1) COLOR = vec4(shape.dx, 1.0);
            else if (cell.y % 4 == 2) COLOR = vec4(shape.dz, 1.0);
            else COLOR = vec4(shape.gain, shape.gain_gradient, 1.0);
        }
        """;

    private async Task CheckGpu()
    {
        var size = new Vector2I(11, 20);
        using var data = Image.CreateEmpty(Slots, 3, false, Image.Format.Rgbaf);
        for (int i = 0; i < Slots; i++) data.SetPixel(i, 1, new Color(_row[i].X, _row[i].Y, _row[i].Z, _row[i].W));
        using var texture = ImageTexture.CreateFromImage(data);
        using var shader = new Shader { Code = Probe };
        using var material = new ShaderMaterial { Shader = shader };
        var field = new SubViewport { Size = size, Disable3D = true, UseHdr2D = true };
        Root.AddChild(field);
        field.AddChild(new ColorRect { Size = size, Material = material });
        material.SetShaderParameter("event_rows", texture);
        material.SetShaderParameter("probe_focus", Target);
        float worst = 0;
        foreach (float t in new[] { Focus - 3f, Focus, Focus + 3f, Focus + 10f })
        {
            material.SetShaderParameter("seconds", t);
            field.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var pixels = field.GetTexture().GetImage();
            worst = Math.Max(worst, Compare(pixels, t));
        }
        field.Free();
        GD.Print($"Rogue GPU displacement, gradient and horizontal derivative max component error {worst:F6}.");
        if (worst > 0.012f) throw new InvalidOperationException("The GPU rogue-wave surface differs from CPU sampling.");
    }

    private float Compare(Image pixels, float t)
    {
        float worst = 0;
        for (int x = 0; x < pixels.GetWidth(); x++)
        for (int y = 0; y < pixels.GetHeight(); y++)
        {
            var p = Target + new Vector2((x - 5) * 7.5f, (y / 4 - 2) * 9f);
            var sample = RogueWave.Sample(_row, p, t);
            var dx = Slope(p, t, Vector2.Right);
            var dz = Slope(p, t, Vector2.Down);
            var expected = (y % 4) switch {
                1 => new Vector3(dx.X, dx.Y, dx.Z), 2 => new Vector3(dz.X, dz.Y, dz.Z),
                3 => new Vector3(sample.Gain, dx.W, dz.W), _ => sample.Offset };
            var c = pixels.GetPixel(x, y);
            var delta = (new Vector3(c.R, c.G, c.B) - expected).Abs();
            worst = Math.Max(worst, delta[(int)delta.MaxAxisIndex()]);
        }
        return worst;
    }
}
