using Godot;
using System;
using System.Threading.Tasks;
using Watcher.Domain.Weather;

public partial class RainFieldParity : AsyncSceneTest
{
    private const float RateTolerance = 0.25f, ExtinctionTolerance = 0.00005f;
    private const float RateScale = 100f, ExtinctionScale = 0.01f;
    private const int Side = 11;
    private const string ShaderCode = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/rain_field/rain_field.gdshaderinc"
        uniform sampler2D points : repeat_disable, filter_nearest;
        uniform vec2 output_scale;
        void fragment() {
            vec3 sample_point = texelFetch(points, ivec2(int(FRAGCOORD.x), 0), 0).xyz;
            COLOR = vec4(rain_field_rate(sample_point) / output_scale.x,
                rain_field_extinction(sample_point) / output_scale.y, 0.0, 1.0);
        }
        """;
    private static readonly Vector2 Wind = new(9f, 3f), Tilt = Wind / Weather.RainFallSpeed;
    private static readonly Vector3[] ProbePoints = MakePoints();

    protected override async Task RunTest()
    {
        VerifyLegacyCell(WeatherPreset.Thundershower);
        VerifyLegacyCell(WeatherPreset.Supercell);
        VerifyLegacyFront();
        VerifyOverrides();
        VerifyWhiteout();
        VerifyWhiteoutContrast();
        if (RenderingServer.GetRenderingDevice() != null)
        {
            await VerifyShaders();
            await VerifyWhiteoutRender();
        }
        GD.Print($"Rain field CPU parity passed for four rain sources with {ProbePoints.Length} world probes.");
        Quit();
    }

    private static Vector3[] MakePoints()
    {
        var points = new Vector3[Side * Side * 4];
        int index = 0;
        foreach (float height in new[] { 3f, 1199.5f, 1400f, 4600f })
            for (int z = 0; z < Side; z++)
                for (int x = 0; x < Side; x++)
                    points[index++] = new((x - Side / 2) * 500f, height, (z - Side / 2) * 520f);
        return points;
    }

    private static CloudWind Cell(WeatherPreset preset)
    {
        var air = new AirConditions(260f, 9f, 0f);
        var cell = new CloudWind(air);
        cell.SetCourse(preset, air, Vector2.Zero, 0f, 0f, 713);
        return cell;
    }

    private static void VerifyLegacyCell(WeatherPreset preset)
    {
        var cell = Cell(preset);
        var source = cell.CaptureRain(1, Tilt);
        foreach (var point in ProbePoints)
        {
            var sample = preset == WeatherPreset.Supercell ? point * new Vector3(6f, 1f, 6f) : point;
            CheckRate(cell.CellRainAt(sample * 0.001f, Wind), source.RateAt(sample), $"{preset} at {sample}");
        }
    }

    private static void VerifyLegacyFront()
    {
        const int originEast = 320000, originSouth = -260000;
        var wall = SquallFront.Approaching(originEast, originSouth, 232f, -660f, 8f, 40352);
        var front = wall.CaptureRain(originEast, originSouth);
        foreach (var point in ProbePoints)
        {
            var legacy = wall.SampleAir(new(new WindReading(270f, 18f), 0f), originEast + point.X, originSouth + point.Z);
            CheckRate(legacy.RainRate, front.RateAt(point.X, point.Z), $"cloud wall at {point}");
        }
    }

    private static void VerifyOverrides()
    {
        var field = new WeatherRainField();
        field.Begin(40f, default);
        field.Add(new RainFieldInfluence(Vector2.Zero, 250f, 25f, 1f, RainInfluence.Override(0f)));
        Require(field.Sample(Vector3.Zero) == default, "A fully overridden dry point still has rain or extinction.");
        CheckRate(40f, field.RateAt(Vector3.Right * 251f), "dry influence boundary");
        field.Add(new RainFieldInfluence(Vector2.Zero, 0f, 0f, 1f, RainInfluence.AtLeast(17f)));
        CheckRate(17f, field.RateAt(Vector3.Zero), "later global minimum");
    }

    private static void VerifyWhiteout()
    {
        var pulse = new RainWhiteout();
        var eye = new Vector3(8f, 3f, -15f);
        pulse.Advance(1f / 60f, eye, true);
        var peak = pulse.Advance(0.3f, eye, true);
        Require(peak.W == 1f, "Entering strong rain did not reach the pulse peak.");
        var shift = new Vector2(1000f, -2000f);
        pulse.Rebase(shift);
        var frozen = pulse.Advance(0f, Vector3.Zero, false);
        Require(frozen == peak + new Vector4(shift.X, 0f, shift.Y, 0f),
            "A paused whiteout failed to retain its chart position and strength.");
        pulse.Advance(0.2f, eye, false);
        pulse.Advance(0.5f, eye, true);
        Require(pulse.Advance(0.5f, eye, true) == Vector4.Zero &&
            pulse.Advance(1f, eye, true) == Vector4.Zero, "A single strong transition prolonged whiteout past 1.5 seconds.");
    }

    private static void VerifyWhiteoutContrast()
    {
        const int Intervals = 25;
        var field = new WeatherRainField { Whiteout = new(0f, 3f, 0f, 1f) };
        field.Begin(SaturatedRainMmPerHour, default);
        float step = LandmarkDistanceMetres / Intervals;
        float opticalDepth = 0f;
        for (int i = 0; i < Intervals; i++)
            opticalDepth += field.Sample(new((i + 0.5f) * step, 3f, 0f)).ExtinctionPerMetre * step;
        float contrast = Mathf.Exp(-opticalDepth);
        Require(contrast >= MinimumContrast, $"At peak rain, the 25 m landmark retained {contrast:P1} rain-path contrast.");
    }

    private async Task VerifyShaders()
    {
        var material = new ShaderMaterial { Shader = new Shader { Code = ShaderCode } };
        material.SetShaderParameter("points", PointTexture());
        material.SetShaderParameter("output_scale", new Vector2(RateScale, ExtinctionScale));
        var view = new SubViewport { Size = new(ProbePoints.Length, 2), Disable3D = true, UseHdr2D = true };
        view.AddChild(new ColorRect { Size = view.Size, Material = material });
        Root.AddChild(view);
        var publisher = new RainFieldMaterials();
        publisher.Bind(material);
        foreach (var field in ShaderFields())
        {
            publisher.Publish(field);
            view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = view.GetTexture().GetImage();
            CheckPixels(image, field);
        }
        publisher.Clear();
        view.QueueFree();
        GD.Print("Rain field D3D12 shader readback matches CPU rain rate and extinction.");
    }

    private static WeatherRainField[] ShaderFields()
    {
        var background = new WeatherRainField();
        background.Begin(40f, default);
        var shower = new WeatherRainField();
        shower.Add(Cell(WeatherPreset.Thundershower).CaptureRain(1, Tilt));
        var hp = new WeatherRainField();
        hp.Add(Cell(WeatherPreset.Supercell).CaptureRain(2, Tilt));
        var overlap = new WeatherRainField();
        var wall = new SquallFront(235f, 540f, 8f, 40352);
        overlap.Begin(12f, wall.CaptureRain(0, 0));
        overlap.Add(Cell(WeatherPreset.Thundershower).CaptureRain(1, Tilt));
        overlap.Add(Cell(WeatherPreset.Supercell).CaptureRain(2, Tilt));
        overlap.Add(new RainFieldInfluence(Vector2.Zero, 1000f, 250f, 1f, RainInfluence.Override(0f)));
        overlap.Add(new RainFieldInfluence(new Vector2(750, 1150), 1500f, 380f, 0.7f, RainInfluence.AtLeast(55f)));
        overlap.Whiteout = new(500, 3, 520, 0.8f);
        return [background, shower, hp, overlap];
    }

    private static ImageTexture PointTexture()
    {
        using var image = Image.CreateEmpty(ProbePoints.Length, 1, false, Image.Format.Rgbaf);
        for (int i = 0; i < ProbePoints.Length; i++)
        {
            var point = ProbePoints[i];
            image.SetPixel(i, 0, new Color(point.X, point.Y, point.Z, 1f));
        }
        return ImageTexture.CreateFromImage(image);
    }

    private static void CheckPixels(Image image, WeatherRainField field)
    {
        Require(image.GetWidth() == ProbePoints.Length, "Rain readback did not have the expected probe width.");
        for (int i = 0; i < ProbePoints.Length; i++)
        {
            var sample = field.Sample(ProbePoints[i]);
            var pixel = image.GetPixel(i, 0);
            float rate = pixel.R * RateScale, extinction = pixel.G * ExtinctionScale;
            CheckRate(sample.RainRateMmPerHour, rate, $"GPU at {ProbePoints[i]}");
            if (sample.RainRateMmPerHour == 0f) Require(rate == 0f, $"GPU has rain in dry probe {i}.");
            Require(float.IsFinite(extinction) && Mathf.Abs(sample.ExtinctionPerMetre - extinction) < ExtinctionTolerance,
                $"GPU extinction at {ProbePoints[i]} is {extinction}; expected {sample.ExtinctionPerMetre}.");
        }
    }

    private static void CheckRate(float expected, float actual, string context) =>
        Require(float.IsFinite(actual) && Mathf.Abs(expected - actual) <= RateTolerance,
            $"Rain rate {context} is {actual:F4} mm/h; expected {expected:F4}.");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
