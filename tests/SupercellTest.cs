using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class SupercellTest : AsyncSceneTest
{
    private static readonly AirConditions Westerly = new(270, 16, 0);
    private static readonly AirConditions Easterly = new(90, 16, 0);
    private readonly CloudWind _wind = new(Westerly);
    private Camera3D _eye;
    private ShaderMaterial _sky;
    private float _elapsedSeconds;
    private static WeatherPreview Course => GD.Load<WeatherPreview>("res://world/weather/processes/previews/supercell.tres");

    private static void StartCell(CloudWind cell, AirConditions air) =>
        cell.SetCourse(Course.Preset, air, Vector2.Zero, Course.SpawnDistanceKm, Course.CrossTrackKm, 0);

    private const string ShelfProbe = """
        shader_type canvas_item;
        #include "res://world/weather/maritime_cloud_density.gdshaderinc"
        #include "res://world/weather/supercell.gdshaderinc"
        void fragment() {
            vec2 lip = trace_cell(vec3(17.0, 0.03, 5.0), vec3(0.0, 1.0, 0.0));
            vec3 eye = vec3(RAIN_CORE_KM.x, 0.04, 16.0), toward = vec3(0.0, 0.0, -1.0);
            float wet = core_rain(eye, toward, 60.0).y;
            float foreground = core_rain(eye, toward, 3.0).y;
            float clear = core_rain(eye - vec3(18.0, 0.0, 0.0), toward, 60.0).y;
            COLOR = vec4(float(lip.x < 3.7 && lip.y > 0.95), wet, max(foreground, clear), 1.0);
            if (UV.x > 0.5) {
                vec3 flank = vec3(27.0, 4.5, 4.0);
                float exposed = incoming_light(flank, normalize(vec3(1.0, 0.20, 0.0)));
                float occluded = incoming_light(flank, normalize(vec3(-1.0, 0.20, 0.0)));
                COLOR = vec4(exposed, occluded, 0.0, 1.0);
            }
        }
        """;

    protected override async Task RunTest()
    {
        StartCell(_wind, Westerly);
        VerifyTrack();
        VerifyOffshoreCycle();
        if (DisplayServer.GetName() != "headless")
        {
            var air = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
            Root.AddChild(air);
            _sky = air.Clouds;
            _eye = new Camera3D { Fov = 52 };
            Root.Size = new Vector2I(960, 540);
            Root.AddChild(_eye);
            var noise = _sky.GetShaderParameter("vapor").As<Texture2D>();
            using var image = noise.GetImage();
            if (image == null) await ToSignal(noise, Resource.SignalName.Changed);
            await VerifyShelfAndCore();
            await VerifyCollarMotion();
            await Observe("offshore", 0, 6.8f);
            await Observe("approach", 540, 7.6f);
            await Observe("under-anvil", 420, 9.2f);
        }
        GD.Print("Supercell transport and approach checks passed.");
        Quit();
    }

    private async Task VerifyCollarMotion()
    {
        using var shader = new Shader { Code = """
            shader_type canvas_item;
            render_mode unshaded;
            #include "res://world/weather/maritime_cloud_density.gdshaderinc"
            #include "res://world/weather/supercell.gdshaderinc"
            void fragment() {
                vec3 p = vec3(mix(-23.0, 26.0, UV.x), 16.5 * UV.y, 3.0);
                COLOR = vec4(vec3(1.0 - smoothstep(-0.18, 0.18, cell_distance(p))), 1.0);
            }
            """ };
        using var probe = new ShaderMaterial { Shader = shader };
        probe.SetShaderParameter("vapor", _sky.GetShaderParameter("vapor"));
        probe.SetShaderParameter("billows", _sky.GetShaderParameter("billows"));
        var view = new SubViewport { Size = new Vector2I(160, 96), Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(view);
        view.AddChild(new ColorRect { Size = view.Size, Material = probe });
        using var first = await SectionAt(view, probe, 0);
        using var later = await SectionAt(view, probe, 12);
        float moved = ChangedFraction(first, later);
        if (moved < 0.01f) throw new InvalidOperationException($"HP density stayed static over 12 s: {moved:P1}.");
        GD.Print($"Fixed HP cross-section over 12 s: {moved:P1} changed without advection.");
        view.QueueFree();
    }

    private async Task<Image> SectionAt(SubViewport view, ShaderMaterial probe, float seconds)
    {
        probe.SetShaderParameter("cloud_clock", seconds);
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return view.GetTexture().GetImage();
    }

    private async Task VerifyShelfAndCore()
    {
        var view = new SubViewport { Size = new Vector2I(8, 8), Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(view);
        using var shader = new Shader { Code = ShelfProbe };
        using var probe = new ShaderMaterial { Shader = shader };
        probe.SetShaderParameter("billows", _sky.GetShaderParameter("billows"));
        probe.SetShaderParameter("vapor", _sky.GetShaderParameter("vapor"));
        probe.SetShaderParameter("storm_cell", new Vector4(0, 0, 1, 0));
        view.AddChild(new ColorRect { Size = view.Size, Material = probe });
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var sample = view.GetTexture().GetImage();
        var pixel = sample.GetPixel(2, 4);
        if (pixel.R < 0.99f || pixel.G < 0.85f || pixel.B > 0.01f)
            throw new InvalidOperationException($"Low shelf, dense rain core or clear inflow gap missing: {pixel}.");
        var light = sample.GetPixel(6, 4);
        if (light.R < 0.95f || light.G > 0.10f)
            throw new InvalidOperationException($"Light must reach the open flank and be attenuated through the tower: {light}.");
        view.QueueFree();
    }

    private static void VerifyOffshoreCycle()
    {
        var calm = new AirConditions(0, 0, 0);
        var still = new CloudWind(calm);
        StartCell(still, calm);
        var start = still.CenterKm;
        still.Advance(calm, 30);
        if (still.CenterKm != start) throw new InvalidOperationException("Still air moved the new storm.");
        var wind = new CloudWind(Westerly);
        StartCell(wind, Westerly);
        for (int i = 0; i < 8000; i++)
        {
            var previous = wind.CenterKm;
            wind.Advance(Westerly, 1);
            if (previous.DistanceTo(wind.CenterKm) < 1) continue;
            if (previous.Length() < 70 || wind.CenterKm.X >= 0 || wind.CenterKm.Length() < Course.SpawnDistanceKm)
                throw new InvalidOperationException("Storm recycled within the approach or spawned downwind.");
            return;
        }
        throw new InvalidOperationException("The storm never regenerated offshore.");
    }

    private static void VerifyTrack()
    {
        var wind = new CloudWind(Westerly);
        StartCell(wind, Westerly);
        var start = wind.CenterKm;
        if (start.X >= 0 || start.Length() < Course.SpawnDistanceKm)
            throw new InvalidOperationException($"Expected an offshore upwind cell, got {start}.");
        wind.Advance(Westerly, 60);
        var arrived = wind.CenterKm;
        if (arrived.Length() >= start.Length() || arrived.DistanceTo(start) > 2.5f
            || wind.UpperDriftKm.Y <= 0 || wind.LowDriftKm.X <= 0)
            throw new InvalidOperationException("Cell approach speed, low-level transport or veering aloft failed.");
        wind.Advance(Easterly, 0);
        if (wind.CenterKm != arrived) throw new InvalidOperationException("Changing wind teleported the storm.");
        var previous = wind.UpperDriftKm;
        wind.Advance(Easterly, 1);
        if (wind.UpperDriftKm.X <= previous.X)
            throw new InvalidOperationException("Upper wind reversed immediately with surface wind.");
        for (int i = 0; i < 600; i++) wind.Advance(Easterly, 1);
        previous = wind.CenterKm;
        wind.Advance(Easterly, 1);
        if (wind.CenterKm.X >= previous.X) throw new InvalidOperationException("The cell did not turn with the wind.");
    }

    private async Task Observe(string name, int advanceSeconds, float targetHeightKm)
    {
        for (int i = 0; i < advanceSeconds; i++) _wind.Advance(Westerly, 1);
        _wind.ApplyTo(_sky);
        _elapsedSeconds += advanceSeconds;
        _sky.SetShaderParameter("cloud_clock", _elapsedSeconds);
        var cell = _sky.GetShaderParameter("storm_cell").AsVector4();
        var axis = _sky.GetShaderParameter("cell_axis").AsVector2();
        Vector2 target = _wind.CenterKm + axis * (name == "under-anvil" ? 11f : 3.5f);
        _eye.LookAtFromPosition(new Vector3(0, 34, 0), new Vector3(target.X, targetHeightKm, target.Y) * 1000, Vector3.Up);
        using var painted = await ReadSky();
        if (OS.GetCmdlineUserArgs().Contains("--capture"))
        {
            using var display = SdrReferenceCapture.Read(Root);
            var saved = display.SavePng($"res://.godot/supercell-{name}.png");
            if (saved != Error.Ok) throw new InvalidOperationException($"Saving {name} failed: {saved}.");
        }
        _sky.SetShaderParameter("storm_cell", new Vector4(cell.X, cell.Y, 0, cell.W));
        using var clear = await ReadSky();
        float changed = ChangedFraction(painted, clear);
        GD.Print($"{name}: cell range {_wind.CenterKm.Length():F1} km, changed {changed:P1} of sky.");
        if (changed < 0.012f) throw new InvalidOperationException($"Cloud formation missing in {name}.");
    }

    private async Task<Image> ReadSky()
    {
        for (int i = 0; i < 5; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private static float ChangedFraction(Image a, Image b)
    {
        int changed = 0, samples = 0;
        for (int y = 0; y < a.GetHeight(); y += 3)
        for (int x = 0; x < a.GetWidth(); x += 3)
        {
            samples++;
            if (Mathf.Abs(a.GetPixel(x, y).Luminance - b.GetPixel(x, y).Luminance) > 0.04) changed++;
        }
        return (float)changed / samples;
    }
}
