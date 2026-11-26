using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class CleanupSetTest : AsyncSceneTest
{
    private static readonly Vector2 Shore = new(-24, 45);
    private static readonly Vector2 Heading = new Vector2(0.4f, -0.9f).Normalized();
    private const float Start = 31.25f, SwellRms = 0.65f;
    private readonly Vector4[] _row = new Vector4[16];

    protected override async Task RunTest()
    {
        float end = CleanupSet.Begin(_row, Shore, Heading, Start, SwellRms);
        CheckArrivalAndReset(end);
        CheckCrests();
        CheckSetup();
        CheckVelocity();
        if (RenderingServer.GetRenderingDevice() != null) await CheckShader();
        Quit();
    }

    private SeaWaveMotion At(float age, Vector2 p) => CleanupSet.Sample(_row, p, Start + age);

    private void CheckArrivalAndReset(float end)
    {
        Require(At(0, Shore - 100f * Heading) == SeaWaveMotion.Identity, "Startup introduced a wave step.");
        for (int t = 2; t <= 20; t++)
            Require(Mathf.IsEqualApprox(At(t, Shore).Gain, 0.72f), "The leading lull must suppress background swell.");
        const float Delay = 4;
        float groupSpeed = FftSeaSpectrum.Gravity * 8f / (2f * Mathf.Tau);
        float early = At(25, Shore).Gain;
        float downwave = At(25 + Delay, Shore + Heading * groupSpeed * Delay).Gain;
        Require(early is > 0.2f and < 0.8f && Mathf.Abs(early - downwave) < 0.0001f, "The group envelope lost its group speed.");
        Require(At(42, Shore + 170f * Heading.Orthogonal()) == SeaWaveMotion.Identity, "The packet escaped its wavefront.");
        Require(At(end - Start, Shore + 155f * Heading) == SeaWaveMotion.Identity, "The packet outlived its event.");
        GD.Print($"Cleanup set: lull gain 0.72, group speed {groupSpeed:F3} m/s, lifetime {end - Start:F2} wave seconds.");
    }

    private void CheckCrests()
    {
        const float Step = 0.05f;
        float referenceAmplitude = SwellRms * Mathf.Sqrt(2f);
        foreach (float seedPhase in new[] { 0f, Mathf.Pi / 2f, Mathf.Pi, 1.5f * Mathf.Pi })
        {
            var peaks = new List<float>();
            float previous = 0f, beforePrevious = 0f;
            for (int i = 0; i <= 69 / Step; i++)
            {
                float t = i * Step;
                var motion = At(t, Shore);
                float background = Mathf.Cos(t * Mathf.Tau / 10f + seedPhase) * referenceAmplitude;
                float height = motion.Offset.Y + motion.Gain * background;
                if (previous > 1.6f * referenceAmplitude && previous > beforePrevious && previous >= height)
                    peaks.Add(t - Step);
                beforePrevious = previous;
                previous = height;
            }
            Require(peaks.Count is >= 3 and <= 5, $"Expected 3–5 large crests, measured {peaks.Count}.");
            for (int i = 1; i < peaks.Count; i++)
                Require(peaks[i] - peaks[i - 1] is >= 7 and <= 9, "The incoming crests lost their swell period.");
            GD.Print($"Cleanup set: background phase {seedPhase:F2}, large crests at {string.Join(", ", peaks)} s.");
        }
    }

    private void CheckSetup()
    {
        const int Steps = 256;
        float mean = 0, offshore = 0;
        for (int i = 0; i < Steps; i++)
        {
            float age = 38f + 8f * i / Steps;
            mean += At(age, Shore).Offset.Y / Steps;
            offshore += At(age, Shore + Heading.Orthogonal() * 70f).Offset.Y / Steps;
        }
        Require(Mathf.Abs(mean - 0.45f) < 0.001f && Mathf.Abs(offshore) < 0.001f, "Setup must be confined to the shore target.");
        GD.Print($"Cleanup set: cycle-mean setup {mean:F3} m at shore and {offshore:F3} m outside the shore patch.");
    }

    private void CheckVelocity()
    {
        const float Dt = 0.004f;
        foreach (var p in new[] { Shore, Shore + Heading * 40f, Shore + Heading.Orthogonal() * 115f })
        foreach (float age in new[] { 1.1f, 2.4f, 22.8f, 27.7f, 32.8f, 44.3f, 55.9f, 62.4f })
        {
            var left = At(age - Dt, p);
            var right = At(age + Dt, p);
            var value = At(age, p);
            Require(((right.Offset - left.Offset) / (2f * Dt) - value.Velocity).Length() < 0.004f, "Incorrect parcel velocity.");
            Require(Math.Abs((right.Gain - left.Gain) / (2f * Dt) - value.GainRate) < 0.001f, "Incorrect envelope velocity.");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private const string ProbeShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/special/sea_wave_shape.gdshaderinc"
        #include "res://world/weather/special/cleanup_set.gdshaderinc"
        uniform sampler2D wave_rows : repeat_disable, filter_nearest;
        uniform vec2 position_m;
        uniform float wave_seconds;
        void fragment() {
            SeaWaveShape sampled = cleanup_set(wave_rows, position_m, wave_seconds);
            int channel = int(UV.x * 4.0);
            vec3 value = vec3(sampled.gain, sampled.gain_gradient);
            if (channel == 0) value = sampled.displacement;
            if (channel == 1) value = sampled.dx;
            if (channel == 2) value = sampled.dz;
            COLOR = vec4(value, 1.0);
        }
        """;

    private async Task CheckShader()
    {
        var field = new SubViewport { Size = new(4, 2), Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(field);
        using var source = Image.CreateEmpty(_row.Length, 1, false, Image.Format.Rgbaf);
        for (int i = 0; i < _row.Length; i++)
            source.SetPixel(i, 0, new Color(_row[i].X, _row[i].Y, _row[i].Z, _row[i].W));
        using var texture = ImageTexture.CreateFromImage(source);
        using var shader = new Shader { Code = ProbeShader };
        using var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("wave_rows", texture);
        field.AddChild(new ColorRect { Size = field.Size, Material = material });
        float error = 0;
        foreach (var (age, site) in new[] { (14f, Shore), (26f, Shore), (41f, Shore + Heading * 40f),
            (46f, Shore + Heading.Orthogonal() * 115f), (83f, Shore + Heading * 145f) })
        {
            material.SetShaderParameter("position_m", site);
            material.SetShaderParameter("wave_seconds", Start + age);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var result = field.GetTexture().GetImage();
            error = Mathf.Max(error, CompareShader(result, age, site));
        }
        field.Free();
        Require(float.IsFinite(error) && error < 0.003f, $"Shader displacement or slope mismatch: {error}.");
        GD.Print($"Cleanup set: maximum GPU shape / gradient component error {error:F6}.");
    }

    private float CompareShader(Image output, float age, Vector2 p)
    {
        const float Step = 0.05f;
        var left = At(age, p + Vector2.Left * Step);
        var right = At(age, p + Vector2.Right * Step);
        var near = At(age, p + Vector2.Up * Step);
        var far = At(age, p + Vector2.Down * Step);
        Vector3[] expected = [At(age, p).Offset, (right.Offset - left.Offset) / (2f * Step),
            (far.Offset - near.Offset) / (2f * Step),
            new(At(age, p).Gain, (right.Gain - left.Gain) / (2f * Step), (far.Gain - near.Gain) / (2f * Step))];
        float error = 0;
        for (int i = 0; i < expected.Length; i++)
        {
            var pixel = output.GetPixel(i, 0);
            var difference = (expected[i] - new Vector3(pixel.R, pixel.G, pixel.B)).Abs();
            error = Mathf.Max(error, difference[(int)difference.MaxAxisIndex()]);
        }
        return error;
    }
}
