using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Viewpoint = WindObstacleScene2.Viewpoint;

public partial class WindObstacleScene2Test : AsyncSceneTest
{
    private const string ScenePath = "res://tests/wind_obstacle_scene_2.tscn";
    private const string OutputArgument = "--output=";
    private const string MotionArgument = "--record-motion";
    private const int WarmupFrames = 240;
    private const int FrameInterval = 18;
    private const int SamplesPerCase = 3;
    private const int MinimumWindPixels = 65;
    private const int ChannelTolerance = 3;
    private const int Channels = 3;
    private const float WindVectorTolerance = 0.0001f;
    private const int MotionFrames = 72;
    private const int MotionStepFrames = 2;
    private readonly record struct WindCase(float Bearing, float Speed);
    private static readonly WindCase[] Cases =
    [
        new(WindObstacleScene2.WestBearing, WindObstacleScene2.GaleSpeed),
        new(WindObstacleScene2.WestBearing, WindObstacleScene2.StormSpeed),
        new(WindObstacleScene2.NorthwestBearing, WindObstacleScene2.GaleSpeed),
        new(WindObstacleScene2.NorthwestBearing, WindObstacleScene2.StormSpeed)
    ];
    private static readonly string[] ProbeNames =
    [
        "terraced keep follow or retire", "curved wall deflection", "open courtyard advance",
        "thin-wall clearance after reversal", "arch and bridge columns", "curved wall and court footprints"
    ];
    private const string TrajectoryProbe = """
        shader_type canvas_item;
        #include "res://world/weather/wind/airflow.gdshaderinc"
        #include "res://world/weather/wind/ribbon_clearance.gdshaderinc"
        #include "res://world/weather/wind/ribbon_steering.gdshaderinc"

        const float STEP = 1.0 / 60.0;

        float turn_ratio(vec3 previous, vec3 current) {
            float spacing = min(length(previous), length(current));
            if (spacing <= 0.025) { return 0.0; }
            float turn = atan(length(cross(previous, current)), dot(previous, current));
            return turn * ribbon_min_turn_radius_m / spacing;
        }

        vec3 trace_route(vec3 origin, vec3 wind, int steps, out vec3 finish) {
            vec3 point = origin, velocity = wind;
            vec3 heading = normalize(wind);
            float fade = 1.0;
            float clearance = 100.0, curvature = 0.0, deviation = 0.0;
            vec3 prior_step = velocity * STEP;
            for (int i = 0; i < steps; i++) {
                vec3 next = advance_ribbon(point, wind, 1.0, STEP, 0.55, velocity, fade);
                vec3 step = next - point;
                vec3 offset = next - origin;
                deviation = max(deviation, length(offset - heading * dot(offset, heading)));
                curvature = max(curvature, turn_ratio(prior_step, step));
                clearance = min(clearance, obstacle_gap(next));
                prior_step = step;
                point = next;
            }
            finish = point;
            return vec3(float(clearance >= GEOMETRY_CLEARANCE_M), float(curvature <= 1.01), deviation);
        }

        vec3 trace_zone(int lane) {
            vec3 finish;
            if (lane == 0) {
                vec3 route = trace_route(vec3(-27.0, 8.0, -20.0), vec3(18.0, 0.0, 0.0), 150, finish);
                bool responded = route.z >= 1.5 || finish.x < -14.0;
                return vec3(route.xy, float(responded));
            }
            if (lane == 1) {
                vec3 route = trace_route(vec3(-68.0, 6.0, 45.0), vec3(18.0, 0.0, 0.0), 96, finish);
                return vec3(route.xy, float(route.z >= 1.0 && finish.x > -64.0));
            }
            vec3 route = trace_route(vec3(34.0, 7.0, 53.0), vec3(0.0, 0.0, -18.0), 76, finish);
            return vec3(route.xy, float(finish.z < 35.0));
        }

        vec3 trace_thin_wall() {
            const float THIN_WALL_STEP = 1.0 / 30.0;
            vec3 start = vec3(56.25, 5.0, 48.0);
            vec3 wind = vec3(40.0, 0.0, 0.0), velocity = wind;
            float fade = 1.0;
            vec3 point = advance_ribbon(start, wind, 1.0, THIN_WALL_STEP, 0.55, velocity, fade);
            float blocked = fade;
            vec3 retry = advance_ribbon(point, -wind, 1.0, THIN_WALL_STEP, 0.55, velocity, fade);
            return vec3(float(obstacle_gap(start) >= GEOMETRY_CLEARANCE_M && point == start),
                float(retry == start), float(fade < blocked && blocked < 1.0));
        }

        vec3 check_footprints(int lane) {
            bool open_court = obstacle_gap(vec3(34.0, 5.0, 29.0)) >= 4.0;
            if (lane == 4) {
                bool arch_column = obstacle_gap(vec3(-34.0, 8.0, 15.0)) < -16.0;
                bool bridge_column = obstacle_gap(vec3(9.5, 8.0, 13.0)) < -5.0;
                return vec3(float(arch_column), float(bridge_column), float(open_court));
            }
            bool curve_wall = obstacle_gap(vec3(-57.0, 6.0, 45.0)) < 0.0;
            bool inside_curve = obstacle_gap(vec3(-45.0, 5.0, 45.0)) >= 4.0;
            return vec3(float(curve_wall), float(inside_curve), float(open_court));
        }

        void fragment() {
            int lane = int(UV.x * 6.0);
            vec3 result = lane < 3 ? trace_zone(lane)
                : (lane == 3 ? trace_thin_wall() : check_footprints(lane));
            COLOR = UV.y < 0.5 ? vec4(0.24, 0.51, 0.73, 1.0) : vec4(result, 1.0);
        }
        """;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The obstacle scene test requires Forward+.");
        string output = GetOutputDirectory();
        bool recordMotion = OS.GetCmdlineUserArgs().Contains(MotionArgument);
        if (recordMotion && output == null) throw new ArgumentException("Recording motion requires an output directory.");
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(960, 540);
        Root.UseTaa = false;
        var pack = GD.Load<PackedScene>(ScenePath) ?? throw new FileNotFoundException(ScenePath);
        var stage = pack.Instantiate<WindObstacleScene2>();
        Root.AddChild(stage);
        stage.GetNode<CanvasLayer>("Hud").Hide();
        VerifyControls(stage);
        await VerifyTrajectories(stage);
        foreach (Viewpoint view in Enum.GetValues<Viewpoint>())
            await CheckView(stage, view, output);
        if (recordMotion)
        {
            await RecordMotion(stage, Viewpoint.Crosswind, output);
            await RecordMotion(stage, Viewpoint.Gateway, output);
        }
        stage.QueueFree();
        await Frames(2);
        Quit();
    }

    private async Task VerifyTrajectories(WindObstacleScene2 stage)
    {
        var ribbons = stage.Wind.GetNode<GpuParticles3D>("Ribbons");
        var motion = (ShaderMaterial)ribbons.ProcessMaterial;
        using var shader = new Shader { Code = TrajectoryProbe };
        using var material = new ShaderMaterial { Shader = shader };
        foreach (StringName name in new StringName[] { "obstacle_heights", "ribbon_flow_heights", "world_to_coast",
                     "inverse_map_span", "ribbon_min_turn_radius_m" })
            material.SetShaderParameter(name, motion.GetShaderParameter(name));
        var probe = new SubViewport
        {
            Size = new Vector2I(ProbeNames.Length, 2), Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        stage.AddChild(probe);
        probe.AddChild(new ColorRect { Size = probe.Size, Material = material });
        await Frames(5);
        using var result = probe.GetTexture().GetImage();
        VerifyShaderOutput(result.GetPixel(0, 0));
        for (int lane = 0; lane < ProbeNames.Length; lane++)
            VerifyProbe(result.GetPixel(lane, 1), ProbeNames[lane]);
        probe.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print("Whitebox GPU probes passed: " + string.Join(", ", ProbeNames) + ".");
    }

    private static void VerifyShaderOutput(Color marker)
    {
        var expected = new Color(0.24f, 0.51f, 0.73f);
        const float tolerance = 0.02f;
        if (Mathf.Abs(marker.R - expected.R) > tolerance || Mathf.Abs(marker.G - expected.G) > tolerance ||
            Mathf.Abs(marker.B - expected.B) > tolerance)
            throw new InvalidOperationException($"Whitebox probe shader did not render its marker: {marker}.");
    }

    private void VerifyControls(WindObstacleScene2 stage)
    {
        var initial = stage.GetNode<Camera3D>("Camera").GlobalTransform;
        Press(Key.Key2);
        if (stage.GetNode<Camera3D>("Camera").GlobalTransform == initial)
            throw new InvalidOperationException("The view shortcut did not switch the active camera.");
        Press(Key.R);
        Press(Key.G);
        var motion = (ShaderMaterial)stage.Wind.GetNode<GpuParticles3D>("Ribbons").ProcessMaterial;
        var wind = motion.GetShaderParameter("air_velocity").AsVector2();
        if (wind.DistanceTo(Vector2.Left * WindObstacleScene2.StormSpeed) > WindVectorTolerance)
            throw new InvalidOperationException($"Wind direction and speed shortcuts produced {wind}.");
        Press(Key.D);
        wind = motion.GetShaderParameter("air_velocity").AsVector2();
        if (wind.X >= 0f || wind.Y >= 0f || Mathf.Abs(wind.Length() - WindObstacleScene2.StormSpeed) > WindVectorTolerance)
            throw new InvalidOperationException($"Diagonal shortcut produced {wind}.");
    }

    private void Press(Key key)
    {
        using var input = new InputEventKey { Keycode = key, Pressed = true };
        Root.PushInput(input, true);
    }

    private static void VerifyProbe(Color result, string name)
    {
        if (result.R < 0.9 || result.G < 0.9 || result.B < 0.9)
            throw new InvalidOperationException($"Whitebox probe {name} failed: {result}.");
    }

    private async Task CheckView(WindObstacleScene2 stage, Viewpoint view, string output)
    {
        stage.SetView(view);
        stage.SetFlow(new HorizontalWind(WindObstacleScene2.WestBearing, 0));
        await Frames(8);
        using var still = Root.GetTexture().GetImage();
        still.Convert(Image.Format.Rgb8);
        var baseline = still.GetData();
        foreach (WindCase wind in Cases)
            await CheckWind(stage, view, wind, baseline, output);
    }

    private async Task CheckWind(WindObstacleScene2 stage, Viewpoint view, WindCase wind, byte[] baseline, string output)
    {
        RestartWind(stage, wind);
        await Frames(WarmupFrames);
        var changed = new int[SamplesPerCase];
        int peak = 0;
        for (int sample = 0; sample < SamplesPerCase; sample++)
        {
            using var screenshot = Root.GetTexture().GetImage();
            screenshot.Convert(Image.Format.Rgb8);
            int count = changed[sample] = ChangedPixels(baseline, screenshot.GetData());
            if (output != null && count > peak)
            {
                string path = Path.Combine(output, $"{view.ToString().ToLowerInvariant()}-{wind.Bearing:0}-{wind.Speed:0}.png");
                if (screenshot.SavePng(path) != Error.Ok) throw new IOException($"Cannot save {path}.");
            }
            peak = Math.Max(peak, count);
            await Frames(FrameInterval);
        }
        if (changed.Count(count => count >= MinimumWindPixels) < 2)
            throw new InvalidOperationException($"{view}, {wind.Bearing:0} degrees, {wind.Speed:0} m/s: weak wind ({string.Join(", ", changed)}).");
        GD.Print($"{view}, {wind.Bearing:0} degrees, {wind.Speed:0} m/s: {string.Join(", ", changed)} changed pixels.");
    }

    private static void RestartWind(WindObstacleScene2 stage, WindCase wind)
    {
        stage.SetFlow(new HorizontalWind(wind.Bearing, wind.Speed));
        foreach (var pool in stage.Wind.GetChildren().OfType<GpuParticles3D>().Where(pool => pool.Emitting))
            pool.Restart(keepSeed: true);
    }

    private async Task RecordMotion(WindObstacleScene2 stage, Viewpoint view, string output)
    {
        string directory = Path.Combine(output, $"motion-{view.ToString().ToLowerInvariant()}");
        Directory.CreateDirectory(directory);
        stage.SetView(view);
        RestartWind(stage, Cases[0]);
        await Frames(WarmupFrames);
        for (int frame = 0; frame < MotionFrames; frame++)
        {
            using var image = Root.GetTexture().GetImage();
            string path = Path.Combine(directory, $"{frame:000}.png");
            if (image.SavePng(path) != Error.Ok) throw new IOException($"Cannot save {path}.");
            await Frames(MotionStepFrames);
        }
        GD.Print($"Recorded {MotionFrames} frames at {view}.");
    }

    private static int ChangedPixels(byte[] baseline, byte[] current)
    {
        if (baseline.Length != current.Length) throw new ArgumentException("Wind capture resolution changed.");
        int changed = 0;
        for (int i = 0; i < current.Length; i += Channels)
        {
            if (Math.Abs(baseline[i] - current[i]) > ChannelTolerance ||
                Math.Abs(baseline[i + 1] - current[i + 1]) > ChannelTolerance ||
                Math.Abs(baseline[i + 2] - current[i + 2]) > ChannelTolerance)
                changed++;
        }
        return changed;
    }

    private static string GetOutputDirectory()
    {
        string argument = OS.GetCmdlineUserArgs().FirstOrDefault(value => value.StartsWith(OutputArgument, StringComparison.Ordinal));
        if (argument == null) return null;
        string path = ProjectSettings.GlobalizePath(argument[OutputArgument.Length..]);
        Directory.CreateDirectory(path);
        return path;
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
