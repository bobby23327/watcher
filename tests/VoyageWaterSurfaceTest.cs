using Godot;
using System;
using System.Threading.Tasks;

public partial class VoyageWaterSurfaceTest : AsyncSceneTest
{
    private const float MaximumGridOffsetMeters = 1.3f;
    private const float MaximumNearColorError = 0.002f;
    private const float MaximumFadeColorError = 0.006f;
    private const float MaximumStillWindColorError = 0.00005f;
    private const float MinimumCalmSwellColorDifference = 0.001f;
    private const float CalmSwellDepthMeters = 48f;
    private const float CalmSwellPitch = 70f;
    private const float ViewYaw = 22f;
    private const float MaximumDeckDepthErrorMeters = 0.0001f;
    private const float MinimumSurfaceContrast = 0.08f;
    private const float WaveSeconds = 31.375f;
    private const int SettleFrames = 4;
    private static readonly Vector2I FrameSize = new(640, 360);
    private static readonly Vector2 Offshore = new(512f, 820f);
    private static readonly Vector2 Rebase = new(1024f, 1024f);
    private static readonly Rect2 SoundingArea = new(Offshore - Vector2.One * 120f, Vector2.One * 240f);
    private readonly Node3D _station = new();
    private readonly Camera3D _eye = new();
    private readonly DirectionalLight3D _sun = new() { RotationDegrees = new(-27f, -51f, 0f) };
    private Ocean _sea;

    protected override async Task RunTest()
    {
        SetUpWater();
        if (RenderingServer.GetRenderingDevice() != null)
        {
            await CompareDepths("near", 7f, 65f, 14f, 44f, MaximumNearColorError);
            await CompareDepths("fade", 32f, 48f, 13.9f, 14.1f, MaximumFadeColorError);
            _sun.RotationDegrees = new(-CalmSwellPitch, ViewYaw + 180f, 0f);
            _sea.UpdateScattering(_sun, _eye.Environment);
            await CheckCalmSwell("near", 7f);
            await CheckCalmSwell("fade", 53f);
            await CheckCalmSwell("deep", 96f);
        }
        CheckGridAlongRoute();
        CheckHarbourDeckDepths();
        _eye.QueueFree();
        _station.QueueFree();
        Quit();
    }

    private void CheckHarbourDeckDepths()
    {
        var harbour = new Vector2(-41f, 56f);
        Vector2 local = harbour - Rebase;
        _eye.Position = new Vector3(local.X, 3f, local.Y);
        _sea.SetSeaState(Vector2.Right);
        _sea.SetAirVelocity(Vector2.Right * AirConditions.GaleSpeed);
        _sea._Process(0);

        // A batch can cross the rail span, revisit a triangle, or move beyond the local walk.
        Span<Vector3> points = [new(local.X - 1.6f, 1.4f, local.Y), new(local.X + 1.6f, 1.4f, local.Y),
            new(local.X + 1.6f, 1.2f, local.Y + 0.08f), new(local.X - 1.6f, 1.2f, local.Y + 0.08f),
            new(local.X + 26f, 1.4f, local.Y), new(local.X - 1.6f, 1.4f, local.Y)];
        Span<float> expected = stackalloc float[points.Length];
        for (int i = 0; i < points.Length; i++)
            expected[i] = _sea.SampleRenderedHeight(new(points[i].X, points[i].Z)) - points[i].Y;
        Span<float> depths = stackalloc float[points.Length];
        _sea.SampleRenderedDepths(points, depths);
        for (int i = 0; i < points.Length; i++)
            if (!float.IsFinite(depths[i]) || Mathf.Abs(depths[i] - expected[i]) > MaximumDeckDepthErrorMeters)
                throw new InvalidOperationException($"Deck rim sample {i} was {depths[i]:F6} m, expected {expected[i]:F6} m.");
        GD.Print("Rebased storm deck depths agree with independent surface queries across the rail span.");
    }

    private void SetUpWater()
    {
        Root.Size = FrameSize;
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.16f, 0.21f, 0.27f) };
        _sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        _station.AddChild(_sea);
        Root.AddChild(_station);
        Root.AddChild(_eye);
        _eye.MakeCurrent();
        _sea.SetProcess(false);
        _sea.EnableVoyage();
        // Moving GPU droplets would contaminate the pair of frozen water-material captures.
        _sea.SetSheltered(true);
        _sea.SetTideLevel(0);
        _sea.RestoreVoyageWaveTime(WaveSeconds);
        _sea.SetAirVelocity(new Vector2(9f, -4f));
        _station.AddChild(_sun);
        _sea.UpdateScattering(_sun, _eye.Environment);
    }

    private async Task CompareDepths(string label, float height, float pitch, float beforeDepth, float afterDepth, float maxError)
    {
        SetWaterView(height, pitch);
        using var before = await DrawDepth(beforeDepth, label + "-shelf");
        using var after = await DrawDepth(afterDepth, label + "-deep");
        var (error, contrast) = CompareWater(before, after);
        GD.Print($"Voyage {label} surface: mean RGB error {error:F5}, contrast {contrast:F3}.");
        if (error > maxError || contrast < MinimumSurfaceContrast)
            throw new InvalidOperationException($"Voyage {label} water changed abruptly across the sounding level or lost visible wave detail.");
    }

    private async Task CheckCalmSwell(string label, float height)
    {
        SetWaterView(height, CalmSwellPitch);
        var material = (ShaderMaterial)_sea.MaterialOverride;
        var gains = material.GetShaderParameter("fft_sea_gains").AsVector2();
        var shortRms = material.GetShaderParameter("fft_detail_rms_m").AsVector2();
        var windSpeed = material.GetShaderParameter("sea_wind_speed_mps");
        var rippleGain = material.GetShaderParameter("ripple_gain");

        // Keep the published long swell and isolate the response to wind in the material.
        material.SetShaderParameter("fft_sea_gains", new Vector2(gains.X, 0f));
        material.SetShaderParameter("fft_detail_rms_m", Vector2.Zero);
        material.SetShaderParameter("sea_wind_speed_mps", 0f);
        material.SetShaderParameter("ripple_gain", 1f);
        using var residual = await DrawDepth(CalmSwellDepthMeters, label + "-calm-residual");
        material.SetShaderParameter("ripple_gain", 0f);
        using var swell = await DrawDepth(CalmSwellDepthMeters, label + "-calm-swell");
        material.SetShaderParameter("fft_sea_gains", Vector2.Zero);
        using var flat = await DrawDepth(CalmSwellDepthMeters, label + "-calm-flat");
        material.SetShaderParameter("fft_sea_gains", gains);
        material.SetShaderParameter("fft_detail_rms_m", shortRms);
        material.SetShaderParameter("sea_wind_speed_mps", windSpeed);
        material.SetShaderParameter("ripple_gain", rippleGain);

        float windError = CompareWater(residual, swell).Error;
        float swellDifference = CompareWater(swell, flat).Error;
        GD.Print($"Calm {label} surface has wind RGB error {windError:F6} and swell RGB difference {swellDifference:F6}.");
        if (!(windError <= MaximumStillWindColorError && swellDifference >= MinimumCalmSwellColorDifference))
            throw new InvalidOperationException($"Calm {label} water must lose the wind ripples and retain the swell reflection.");
    }

    private void SetWaterView(float height, float pitch)
    {
        _eye.Position = new Vector3(Offshore.X, height, Offshore.Y);
        _eye.RotationDegrees = new(-pitch, ViewYaw, 0f);
        _sea._Process(0);
    }

    private async Task<Image> DrawDepth(float meters, string label)
    {
        using var raster = Image.CreateEmpty(4, 4, false, Image.Format.Rf);
        raster.Fill(new Color(meters, 0, 0));
        using var texture = ImageTexture.CreateFromImage(raster);
        _sea.SetVoyageShelf(texture, SoundingArea);
        for (int i = 0; i < SettleFrames; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var frame = Root.GetTexture().GetImage();
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "capture-water") >= 0 &&
            frame.SavePng($"user://voyage-water-{label}.png") != Error.Ok)
            throw new System.IO.IOException($"Cannot save the voyage water capture {label}.");
        return frame;
    }

    private static (float Error, float Contrast) CompareWater(Image left, Image right)
    {
        int minX = left.GetWidth() / 4, maxX = left.GetWidth() - minX;
        int minY = left.GetHeight() / 4, maxY = left.GetHeight() - minY;
        float error = 0f, darkest = float.PositiveInfinity, brightest = float.NegativeInfinity;
        for (int y = minY; y < maxY; y++)
        for (int x = minX; x < maxX; x++)
        {
            Color a = left.GetPixel(x, y), b = right.GetPixel(x, y);
            error += (Mathf.Abs(a.R - b.R) + Mathf.Abs(a.G - b.G) + Mathf.Abs(a.B - b.B)) / 3f;
            float brightness = (b.R + b.G + b.B) / 3f;
            darkest = Mathf.Min(darkest, brightness);
            brightest = Mathf.Max(brightest, brightness);
        }
        return (error / ((maxX - minX) * (maxY - minY)), brightest - darkest);
    }

    private void CheckGridAlongRoute()
    {
        foreach (Vector2 point in new Vector2[] { new(-4, 64), new(-13, 180), new(27, 310), Offshore })
        {
            _eye.Position = new Vector3(point.X, 3f, point.Y);
            _sea._Process(0);
            RequireGridAt(point);
        }
        var shift = new Vector3(Rebase.X, 0, Rebase.Y);
        _station.Position -= shift;
        _eye.Position -= shift;
        _sea.SetVoyageOrigin(Rebase);
        _sea._Process(0);
        RequireGridAt(Offshore);
        GD.Print("The high-resolution voyage grid follows the observer from the harbour through floating-origin shifts.");
    }

    private void RequireGridAt(Vector2 chartPoint)
    {
        var center = ((ShaderMaterial)_sea.MaterialOverride).GetShaderParameter("voyage_grid_center").AsVector2();
        if (center.DistanceTo(chartPoint) > MaximumGridOffsetMeters)
            throw new InvalidOperationException($"The dense wave grid is centred at {center} while the observer is at {chartPoint}.");
    }
}
