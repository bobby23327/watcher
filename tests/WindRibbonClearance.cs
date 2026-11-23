using Godot;
using System;
using System.Threading.Tasks;

public partial class WindRibbonClearance : AsyncSceneTest
{
    private const string ProbeShader = """
        shader_type canvas_item;
        #include "res://world/weather/wind/airflow.gdshaderinc"
        #include "res://world/weather/wind/ribbon_clearance.gdshaderinc"
        #include "res://world/weather/wind/ribbon_steering.gdshaderinc"

        vec4 trajectory(float side) {
            vec3 air = vec3(12, 0, 0), velocity = air, point = vec3(0, 3, 0);
            float fade = 1.0;
            for (int i = 0; i < 85; i++) {
                point = advance_ribbon(point, air, side, 1.0 / 60.0, 0.55, velocity, fade);
                if (obstacle_gap(point) < 0.45) { return vec4(point, 0.0); }
            }
            return vec4(point, fade);
        }
        bool fades_at_dead_end() {
            vec3 start = vec3(0, 3, -18), point = start, velocity = vec3(12, 0, 0);
            float fade = 1.0;
            point = advance_ribbon(point, vec3(12, 0, 0), 1.0, 0.05, 0.55, velocity, fade);
            if (fade >= 1.0 || fade <= 0.0) { return false; }
            for (int i = 0; i < 6; i++) {
                point = advance_ribbon(point, vec3(-12, 0, 0), 1.0, 0.05, 0.55, velocity, fade);
            }
            return length(point - start) < 0.001 && fade == 0.0;
        }
        void fragment() {
            bool shell = ribbon_shell_opacity(7.99) == 0.0 && ribbon_shell_opacity(8.0) == 0.0
                && ribbon_shell_opacity(32.0) == 0.0 && ribbon_shell_opacity(32.01) == 0.0
                && ribbon_shell_opacity(16.0) == 1.0 && ribbon_shell_opacity(9.0) > 0.0;
            vec4 route = trajectory(UV.x < 0.5 ? -1.0 : 1.0);
            bool passed = route.x > 7.0 && route.z * (UV.x < 0.5 ? -1.0 : 1.0) > 2.0 && route.w == 1.0;
            COLOR = UV.y < 0.5 ? vec4(route.x / 24.0, abs(route.z) / 16.0, route.w, 1.0)
                : vec4(float(shell), float(passed), float(fades_at_dead_end()), 1.0);
        }
        """;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Wind ribbon clearance tests require a graphics device.");
        var view = new SubViewport { Size = new Vector2I(4, 4), Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(view);
        using var survey = ObstacleCourse();
        using var texture = ImageTexture.CreateFromImage(survey);
        using var shader = new Shader { Code = ProbeShader };
        using var probe = new ShaderMaterial { Shader = shader };
        probe.SetShaderParameter("world_to_coast", Transform3D.Identity);
        probe.SetShaderParameter("inverse_map_span", 1f / 64f);
        probe.SetShaderParameter("obstacle_heights", texture);
        view.AddChild(new ColorRect { Size = view.Size, Material = probe });
        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = view.GetTexture().GetImage();
        var result = image.GetPixel(2, 2);
        if (result.R < 0.9 || result.G < 0.9 || image.GetPixel(1, 2).G < 0.9 || result.B < 0.9)
            throw new InvalidOperationException($"Wind ribbon probes (shell, detour, fade) {result}. " +
                $"Final x/24, |z|/16, opacity: left {image.GetPixel(1, 1)}, right {image.GetPixel(2, 1)}.");
        view.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print("Wind ribbon distance, sustained left/right detours and terminal fade passed.");
        Quit();
    }

    private static Image ObstacleCourse()
    {
        var map = Image.CreateEmpty(128, 128, false, Image.Format.Rh);
        map.Fill(Colors.Black);
        var wall = new Color(16, 0, 0);
        map.FillRect(new Rect2I(70, 60, 6, 8), wall);
        map.FillRect(new Rect2I(66, 10, 30, 36), wall);
        return map;
    }
}
