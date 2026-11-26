using Godot;
using System;
using System.Threading.Tasks;

public partial class StormFlashRendering : AsyncSceneTest
{
    private const double Tick = 1.0 / 60;
    private const float StrikeRange = 171.5f;
    private const uint ProbeLayer = 1u << 15;
    private readonly OilPaintEffect _finish = new();
    private Camera3D _eye;
    private WatchStation _station;
    private StormObserver _observer;
    private StormThunder _thunder;
    private Vector3 _source;
    private int _sequence, _arrivals;
    private static readonly Rect2I Grey = new(14, 46, 36, 85);
    private static readonly Rect2I Stripes = new(167, 18, 139, 144);

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Forward+ is required.");
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(320, 180);
        _finish.SetPaintEnabled(false);
        _eye = Camera();
        AddProbe();
        AddStation();
        using var baseline = await Capture();
        Fire();
        await CheckFlash(baseline);
        await CheckPressure(baseline);
        await CheckCameraCut(baseline);
        _observer.Free();
        _eye.Compositor = null;
        _station.Free();
        _finish.ReleaseOnRenderThread();
        GD.Print("Directional contact shadows, flash recovery, delayed pressure refraction and camera cut passed with paint off.");
        Quit();
    }

    private Camera3D Camera()
    {
        var eye = new Camera3D { Position = new Vector3(0, 2, 0), CullMask = ProbeLayer,
            Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color },
            Compositor = new Compositor { CompositorEffects = [_finish] } };
        Root.AddChild(eye);
        eye.MakeCurrent();
        return eye;
    }

    private void AddProbe()
    {
        var board = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type spatial;
            render_mode unshaded;
            void fragment() {
                float stripe = step(0.5, fract(UV.x * 144.0));
                ALBEDO = vec3(UV.x > 0.50 ? mix(0.035, 0.80, stripe) : 0.17);
            }
            """ } };
        AddQuad(new Vector3(0, 2, -6), new Vector2(20, 13), board);
        AddQuad(new Vector3(0, 2, -5.74f), new Vector2(0.30f, 2.8f), new StandardMaterial3D {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.Gray });
    }

    private void AddQuad(Vector3 center, Vector2 size, Material surface) =>
        Root.AddChild(new MeshInstance3D { Position = center, Mesh = new QuadMesh { Size = size },
            Layers = ProbeLayer, MaterialOverride = surface });

    private void AddStation()
    {
        _station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        _station.Visible = false;
        _station.ProcessMode = Node.ProcessModeEnum.Disabled;
        Root.AddChild(_station);
        _station.Ocean.TransitionSeconds = 0.03f;
        _station.Ocean.SelectPreset(WeatherPreset.Squall);
        _station.Ocean.LightningDischarged += (source, sequence) => (_source, _sequence) = (source, sequence);
        _thunder = _station.GetNode<StormThunder>("Soundscape/Thunder");
        _thunder.PressureArrived += (_, _) => _arrivals++;
        _observer = new StormObserver { ProcessMode = Node.ProcessModeEnum.Disabled };
        Root.AddChild(_observer);
        _observer.Bind(_station, _finish);
    }

    private void Fire()
    {
        var weather = _station.Ocean;
        int previous = _sequence;
        var bearing = Vector2.One * Mathf.Pi * 0.5f;
        weather.Discharges.Reseed(344, new OpeningStrike(0.02f, LightningTerminal.Sea, bearing, Vector2.One * StrikeRange));
        for (int i = 0; i < 90 && _sequence == previous; i++) weather._Process(Tick);
        Require(_sequence > previous && weather.Discharges.Strike.ReachesSea, "Expected a controlled near-sea strike.");
    }

    private void AdvanceFlash(int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            _station.Ocean._Process(Tick);
            _observer._Process(Tick);
        }
    }

    private async Task CheckFlash(Image baseline)
    {
        AdvanceFlash(9);
        using var shadow = await Capture();
        float away = Difference(baseline, shadow, new Rect2I(129, 69, 25, 40));
        float toward = Difference(baseline, shadow, new Rect2I(166, 69, 25, 40));
        GD.Print($"Near strike contact shadow away/towards the source: {away:F4}/{toward:F4}.");
        Require(away > 0.018f && away > 3 * toward, "Depth contact failed to cast away from the strike.");
        AdvanceFlash(24);
        using var dark = await Capture();
        float fall = Difference(baseline, dark, Grey);
        Require(fall > 0.08f && dark.GetPixel(30, 80).B > dark.GetPixel(30, 80).R,
            "Dark adaptation did not reduce the grey field or shift its recovery towards cyan.");
    }

    private async Task CheckPressure(Image baseline)
    {
        double flight = _eye.GlobalPosition.DistanceTo(_source) / StormThunder.SoundSpeed;
        _thunder._Process(flight - 0.002);
        _observer._Process(0);
        using var before = await Capture();
        Require(_arrivals == 0, "A near pressure wave arrived before its distance/sound-speed travel time.");
        _thunder._Process(0.004);
        _observer._Process(0.038);
        _observer._Process(0);
        using var ring = await Capture();
        Require(_arrivals == 1, "Pressure never reached the listener.");
        float bent = Difference(before, ring, Stripes);
        _observer._Process(0.151);
        _observer._Process(0);
        using var still = await Capture();
        float after = Difference(before, still, Stripes);
        GD.Print($"Thunder flight {flight:F4}s; stripe change during/after refraction {bent:F4}/{after:F4}.");
        Require(bent > 0.008f && after < 0.005f, "The pressure front did not briefly bend the striped receiver.");
        AdvanceFlash(145);
        using var clear = await Capture();
        Require(Difference(baseline, clear, Grey) < 0.003f && !_observer.IsProcessing(),
            "The flash afterimage remained after recovery.");
    }

    private async Task CheckCameraCut(Image baseline)
    {
        Fire();
        AdvanceFlash(31);
        using var old = await Capture();
        Require(Difference(baseline, old, Grey) > 0.08f, "The camera cut fixture was not in flash recovery.");
        var previous = _eye;
        _eye = Camera();
        double flight = _eye.GlobalPosition.DistanceTo(_source) / StormThunder.SoundSpeed;
        _thunder._Process(flight + 0.002);
        _observer._Process(0);
        using var cut = await Capture();
        Require(Difference(baseline, cut, Grey) < 0.003f,
            "A peal arriving on a camera cut carried the previous lens's afterimage into the new camera.");
        previous.Free();
    }

    private async Task<Image> Capture()
    {
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return SdrReferenceCapture.Read(Root);
    }

    private static float Difference(Image a, Image b, Rect2I region)
    {
        double sum = 0;
        for (int y = region.Position.Y; y < region.End.Y; y++)
        for (int x = region.Position.X; x < region.End.X; x++) sum += Mathf.Abs(a.GetPixel(x, y).G - b.GetPixel(x, y).G);
        return (float)(sum / region.Area);
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
