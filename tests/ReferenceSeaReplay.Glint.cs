using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ReferenceSeaReplay
{
    private static readonly (string Name, float Speed, bool Anomaly)[] GlintStates = [
        ("normal-calm", 0f, false), ("wind-035", 0.35f, false), ("wind-080", 0.8f, false),
        ("wind-160", 1.6f, false), ("wind-300", 3f, false), ("breeze", 4f, false), ("dead-calm", 0f, true)];
    private const float GlintHeight = 2.6f, GlintPitch = 7f, WindSettleSeconds = 420f;
    private static readonly Vector3 GlintSunRotation = new(-12f, -8f, 0f);
    private const string BackgroundProperty = "BackgroundShortSwellRmsMeters";
    private const string BrushParameter = "wavelet_ink_strength";
    private bool _hasBackground, _backgroundDisabled;
    private Vector2 _authoredBackground;

    private async Task ReplayCalmGlint(string[] args)
    {
        if (args.Length is < 4 or > 5 || args[1] is not ("snapshots" or "ramp") || args[2] != "4" ||
            (args.Length == 5 && args[4] != "--no-background"))
            throw new ArgumentException("Use -- glint snapshots|ramp 4 OUTPUT_DIRECTORY [--no-background].");
        VerifyClock("capture");
        _output = Directory.CreateDirectory(ProjectSettings.GlobalizePath(args[3])).FullName;
        _backgroundDisabled = args.Length == 5;
        PrepareSea(Vector2.Zero, 0f, ConfigureBackground);
        SetGlintLight();
        _inkStrength = _water.GetShaderParameter(BrushParameter).AsSingle();
        await Draw();
        _sea._Process(0);
        Write("conditions", new { seed = Seed, reference_seconds = ReferenceTime, hold_seconds = WindSettleSeconds,
            chart_x = Chart.X, chart_z = Chart.Y, eye = _eye.GetCameraTransform().ToString(), fov = _eye.Fov,
            sun_rotation = GlintSunRotation.ToString(), sun_energy = _sun.LightEnergy,
            size = Root.GetTexture().GetSize().ToString(), sky = "PhysicalSkyMaterial", has_background = _hasBackground,
            authored_background_m = _authoredBackground.ToString(), background_disabled = _backgroundDisabled,
            gpu = RenderingServer.GetVideoAdapterName(), driver = RenderingServer.GetCurrentRenderingDriverName().ToString() });
        if (args[1] == "snapshots") await GlintSnapshots(); else await GlintRamp();
        _station.QueueFree();
        await ToSignal(_station, Node.SignalName.TreeExited);
    }

    private void SetGlintLight()
    {
        _eye.Fov = 48f;
        Pose(("glint", GlintHeight, GlintPitch));
        _sun.RotationDegrees = GlintSunRotation;
        _sun.LightColor = new Color("#fff2dc");
        _sun.LightEnergy = 1.65f;
        _sun.LightAngularDistance = 0.53f;
        _eye.Environment.BackgroundMode = Godot.Environment.BGMode.Sky;
        _eye.Environment.Sky = new Sky { SkyMaterial = new PhysicalSkyMaterial() };
        _sea.UpdateScattering(_sun, _eye.Environment);
    }

    private void ConfigureBackground(Ocean sea)
    {
        var profile = sea.WaveProfile;
        _hasBackground = profile.GetPropertyList().Any(property => property["name"].AsString() == BackgroundProperty);
        if (!_hasBackground)
        {
            Require(!_backgroundDisabled, "This revision already predates the background short-wave profile.");
            return;
        }
        _authoredBackground = profile.Get(BackgroundProperty).AsVector2();
        if (!_backgroundDisabled) return;
        sea.WaveProfile = (SeaWaveProfile)profile.Duplicate();
        sea.WaveProfile.Set(BackgroundProperty, Vector2.Zero);
    }

    private void SettleGlint(float wind, bool anomaly)
    {
        _sea.SetSeaState(anomaly ? Vector2.Down : Vector2.Zero);
        _sea.SetAirVelocity(WindBearing * wind);
        _sea._Process(WindSettleSeconds);
        _sea.RestoreVoyageWaveTime(ReferenceTime);
        _sea._Process(0);
    }

    private async Task GlintSnapshots()
    {
        var states = new List<object>();
        foreach (var (name, wind, anomaly) in GlintStates)
            states.Add(await FreezeGlintState(name, wind, anomaly));
        Write("glints", states);
    }

    private async Task<object> FreezeGlintState(string name, float wind, bool anomaly)
    {
        SettleGlint(wind, anomaly);
        var atlas = new ReferenceSeaAtlas(_water, ReferenceTime);
        Require(atlas.Bands == 4, "Reflection replay requires all four FFT atlas tiles.");
        var camera = _eye.GetCameraTransform();
        using var full = await Picture(name, atlas.Texture);
        using var repeat = await Picture(name + "-repeat", atlas.Texture);
        var same = Difference(full, repeat);
        var ink = await CaptureWithoutInk(name, full, atlas.Texture);
        using var lower = atlas.WithoutDetail();
        var shortBands = await WithoutBands(atlas, lower, full, name + "-without-short-bands", 2, 2);
        float specular = _sun.LightSpecular;
        _sun.LightSpecular = 0f;
        using var noSunSpecular = await Picture(name + "-without-sun-specular", atlas.Texture);
        _sun.LightSpecular = specular;
        var glints = MeasureGlints(name, full, noSunSpecular);
        double? axis = atlas.ShortSlopeAxisRatio();
        var chop = atlas.Analyze(2); var ripple = atlas.Analyze(3);
        Require(glints.lit_above_eight > 50 && same.rgb_mean < 0.025, "Missing sun path or unstable frozen-frame control.");
        Require(_sea.VoyageWaveSeconds == ReferenceTime && _eye.GetCameraTransform().IsEqualApprox(camera),
            "A frozen solar reflection capture moved its wave or its eye.");
        if (anomaly) Require(ink.maximum <= 1, "The anomalous dead calm acquired wavelet brush marks.");
        else if (wind == 0f && !_backgroundDisabled && _authoredBackground.Length() > 0.002f)
            Require(chop.rms_height_m + ripple.rms_height_m > 0.002 && axis > 0.2 && shortBands.rgb_mean > same.rgb_mean + 0.025,
                "Authored background short waves must displace the ordinary calm in multiple directions and affect its picture.");
        return new { name, wind_mps = wind, anomaly, time = _sea.VoyageWaveSeconds, short_bands = shortBands, same, ink, glints,
            short_slope_axis_ratio = axis, chop, ripple };
    }

    private static Rect2I GlintRegion(Image image)
    {
        int w = image.GetWidth(), h = image.GetHeight();
        // At 7° downward pitch the horizon is above this rectangle. The 12° solar path falls inside it.
        return new(w / 12, h / 2, 5 * w / 6, 9 * h / 20);
    }

    private sealed record GlintPattern(int pixels, double solar_mean_code, int solar_p99_code, int lit_above_eight,
        int horizontal_runs, int vertical_runs, double gradient_x, double gradient_y);

    private GlintPattern MeasureGlints(string name, Image full, Image noSun)
    {
        var region = GlintRegion(full);
        var sunlight = new byte[region.Size.X * region.Size.Y];
        for (int y = 0; y < region.Size.Y; y++)
        for (int x = 0; x < region.Size.X; x++)
        {
            var at = region.Position + new Vector2I(x, y);
            var delta = Luminance(full.GetPixelv(at) - noSun.GetPixelv(at));
            sunlight[y * region.Size.X + x] = (byte)Math.Clamp(Math.Round(delta), 0, 255);
        }
        var diagnostic = Array.ConvertAll(sunlight, code => (byte)Math.Min(255, code * 4));
        using var detail = Image.CreateFromData(region.Size.X, region.Size.Y, false, Image.Format.L8, diagnostic);
        SaveGlintImage(name + "-sun-path-x4", detail);
        return DescribeGlints(sunlight, region.Size);
    }

    private static GlintPattern DescribeGlints(byte[] sunlight, Vector2I size)
    {
        var histogram = new int[256];
        long energy = 0, edgesX = 0, edgesY = 0;
        int lit = 0, runsX = 0, runsY = 0;
        for (int y = 0; y < size.Y; y++)
        for (int x = 0; x < size.X; x++)
        {
            int i = y * size.X + x, solar = sunlight[i];
            energy += solar;
            histogram[solar]++;
            if (solar >= 8)
            {
                lit++;
                if (x == 0 || sunlight[i - 1] < 8) runsX++;
                if (y == 0 || sunlight[i - size.X] < 8) runsY++;
            }
            if (x > 0) edgesX += Math.Abs(sunlight[i - 1] - solar);
            if (y > 0) edgesY += Math.Abs(sunlight[i - size.X] - solar);
        }
        int count = sunlight.Length, p99 = 0, below = histogram[0];
        while (p99 < 255 && below < 0.99 * count) below += histogram[++p99];
        return new(count, (double)energy / count, p99, lit, runsX, runsY, (double)edgesX / count, (double)edgesY / count);
    }

    private static double Luminance(Color value) => 255d * (0.2126 * value.R + 0.7152 * value.G + 0.0722 * value.B);
    private void SaveGlintImage(string name, Image image)
    {
        if (image.SavePng(Path.Combine(_output, name + ".png")) != Error.Ok) throw new IOException($"Cannot write {name}.");
    }
}
