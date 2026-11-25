using Godot;
using System;
using System.Threading.Tasks;

public partial class WindRibbonClearance : AsyncSceneTest
{
    private const int Samples = 7;
    private const float SurveySpanMeters = 64f;
    private const string ProbeShader = """
        shader_type canvas_item;
        #include "res://world/weather/wind/airflow.gdshaderinc"
        #include "res://world/weather/wind/ribbon_clearance.gdshaderinc"
        #include "res://world/weather/wind/ribbon_steering.gdshaderinc"

        vec3 trace(vec3 start, vec3 wind, float side, float dt, out vec3 quality) {
            mat4 to_world = inverse(world_to_coast);
            vec3 point = (to_world * vec4(start, 1.0)).xyz;
            vec3 air = mat3(to_world) * wind;
            vec3 velocity = air;
            float fade = 1.0;
            quality = vec3(1.0);
            for (int frame = 0; frame < 160; frame++) {
                vec3 next = advance_ribbon(point, air, side, dt, 0.55, velocity, fade);
                quality.x = min(quality.x, obstacle_gap(next));
                quality.y = min(quality.y, length(next - point) / (length(air) * dt));
                quality.z = min(quality.z, fade);
                point = next;
            }
            return (world_to_coast * vec4(point, 1.0)).xyz;
        }

        vec3 trajectory_probe(int lane, bool details) {
            float side = lane == 0 ? -1.0 : 1.0;
            vec3 start = lane == 2 ? vec3(-6.0, 3.0, -18.0) : vec3(-4.0, 3.0, 0.0);
            vec3 air = vec3(lane == 3 ? -40.0 : 12.0, 0.0, 0.0);
            if (lane == 3) { start.x = 15.0; }
            vec3 quality;
            vec3 end = trace(start, air, side, lane == 3 ? 1.0 / 30.0 : 1.0 / 60.0, quality);
            bool went_around = lane == 3 ? end.x < -4.0 : end.x > 7.0;
            if (lane < 2) { went_around = went_around && end.z * side > 2.0; }
            if (lane == 2) { went_around = went_around && (end.y > 16.0 || abs(end.z + 18.0) > 9.0); }
            return details ? vec3(0.5 + end.x / 64.0, 0.5 + end.z / 64.0, end.y / 24.0)
                : vec3(float(went_around), float(quality.x >= GEOMETRY_CLEARANCE_M), min(quality.y * 2.0, quality.z));
        }

        vec3 reversal_probe() {
            const int REVERSE_FRAME = 36;
            const float STEP_SECONDS = 1.0 / 60.0;
            mat4 to_world = inverse(world_to_coast);
            vec3 point = (to_world * vec4(-4.0, 3.0, 0.0, 1.0)).xyz;
            vec3 air = mat3(to_world) * vec3(12.0, 0.0, 0.0);
            vec3 velocity = air;
            float fade = 1.0;
            float minimum_gap = 1.0;
            for (int frame = 0; frame < 160; frame++) {
                if (frame == REVERSE_FRAME) { air = -air; }
                point = advance_ribbon(point, air, 1.0, STEP_SECONDS, 0.55, velocity, fade);
                minimum_gap = min(minimum_gap, obstacle_gap(point));
            }
            vec3 finish = (world_to_coast * vec4(point, 1.0)).xyz;
            return vec3(float(finish.x < -10.0), float(minimum_gap >= GEOMETRY_CLEARANCE_M), fade);
        }

        vec3 infrastructure_probe() {
            bool shell = ribbon_shell_opacity(8.0) == 0.0 && ribbon_shell_opacity(32.0) == 0.0
                && ribbon_shell_opacity(16.0) == 1.0 && ribbon_shell_opacity(9.0) > 0.0;
            mat4 to_world = inverse(world_to_coast);
            vec3 from = (to_world * vec4(5.5, 3.0, 14.0, 1.0)).xyz;
            vec3 to = (to_world * vec4(7.5, 3.0, 14.0, 1.0)).xyz;
            vec3 contact;
            bool narrow_wall = !ribbon_sweep(from, to, false, contact) && obstacle_gap(contact) < GEOMETRY_CLEARANCE_M;
            float pressure;
            vec3 air = mat3(to_world) * vec3(12.0, 0.0, 0.0);
            bool open = length(steered_wind(to + vec3(0, 12, 0), air, -1.0, pressure) - air) < 0.001 && pressure == 0.0;
            return vec3(float(shell), float(narrow_wall), float(open));
        }

        vec3 curvature_probe() {
            const float DT = 1.0 / 60.0;
            vec3 speed = vec3(12.0, 0.0, 0.0);
            vec3 turned = turn_ribbon_velocity(speed, -speed, 1.0, DT, 1.0);
            float angle = atan(length(cross(speed, turned)), dot(speed, turned));
            float allowed = length(speed) * DT / ribbon_min_turn_radius_m;
            mat4 to_world = inverse(world_to_coast);
            vec3 point = (to_world * vec4(6.25, 3.0, 14.0, 1.0)).xyz;
            vec3 velocity = mat3(to_world) * speed;
            float fade = 1.0;
            vec3 at_wall = sweep_ribbon_step(point, velocity, velocity, 1.0, 2.0 * DT, false,
                OPEN_AIR_FLOOR_M, velocity, fade);
            float blocked_fade = fade;
            vec3 retry = advance_ribbon(at_wall, -velocity, 1.0, DT, 0.55, velocity, fade);
            bool stops = point == at_wall && at_wall == retry && fade < blocked_fade;
            return vec3(float(abs(angle - allowed) < 0.0001), float(turned.z > 0.0), float(stops));
        }

        void fragment() {
            int lane = int(UV.x * 7.0);
            vec3 result = lane < 4 ? trajectory_probe(lane, UV.y < 0.5)
                : (lane == 4 ? reversal_probe() : (lane == 5 ? infrastructure_probe() : curvature_probe()));
            COLOR = vec4(result, 1.0);
        }
        """;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Wind ribbon clearance tests require a graphics device.");
        var view = new SubViewport { Size = new Vector2I(Samples, 2), Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(view);
        using var survey = ObstacleCourse();
        using var texture = ImageTexture.CreateFromImage(survey);
        using var shader = new Shader { Code = ProbeShader };
        using var probe = new ShaderMaterial { Shader = shader };
        var coastFrame = new Transform3D(new Basis(Vector3.Up, 0.65f), new Vector3(17, 0, -23));
        probe.SetShaderParameter("world_to_coast", coastFrame.AffineInverse());
        probe.SetShaderParameter("inverse_map_span", 1f / SurveySpanMeters);
        probe.SetShaderParameter("obstacle_heights", texture);
        probe.SetShaderParameter("ribbon_flow_heights", texture);
        view.AddChild(new ColorRect { Size = view.Size, Material = probe });
        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = view.GetTexture().GetImage();
        VerifyProbes(image);
        view.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print("Wind ribbons passed split, lift, reverse gale, live reversal, shell, curvature and terminal clearance probes.");
        Quit();
    }

    private static void VerifyProbes(Image image)
    {
        string[] probes = { "left split", "right split", "lift past tall wall", "reverse gale", "live reversal",
            "clearance and open wind", "curvature and blocked stroke" };
        for (int lane = 0; lane < Samples; lane++)
        {
            var result = image.GetPixel(lane, 1);
            if (result.R < 0.9f || result.G < 0.9f || result.B < 0.4f)
                throw new InvalidOperationException($"Wind ribbon {probes[lane]} failed: {result}, end position encoded as {image.GetPixel(lane, 0)}.");
        }
    }

    private static Image ObstacleCourse()
    {
        var map = Image.CreateEmpty(128, 128, false, Image.Format.Rh);
        map.Fill(Colors.Black);
        var wall = new Color(16, 0, 0);
        map.FillRect(new Rect2I(70, 60, 6, 8), wall);
        map.FillRect(new Rect2I(66, 10, 30, 36), wall);
        map.FillRect(new Rect2I(77, 91, 1, 2), wall);
        return map;
    }
}
