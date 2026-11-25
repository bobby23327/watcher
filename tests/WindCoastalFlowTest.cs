using Godot;
using System;
using System.Threading.Tasks;

public partial class WindCoastalFlowTest : AsyncSceneTest
{
    private const int Columns = 128;
    private const int FftSide = 64;
    private const int TileRows = 3 * (FftSide + 1);
    private const string Probe = """
        shader_type canvas_item;
        #include "res://world/weather/wind/airflow.gdshaderinc"
        #include "res://world/weather/wind/ribbon_clearance.gdshaderinc"
        #include "res://world/weather/wind/ribbon_steering.gdshaderinc"
        #include "res://world/weather/wind/ribbon_emission.gdshaderinc"
        #include "res://world/weather/wind/ribbon_coast.gdshaderinc"

        const float STEP = 1.0 / 60.0;
        void track_turn(vec3 previous, vec3 motion, float x, inout vec4 stability) {
            float step_span = min(length(previous), length(motion));
            if (step_span <= 0.025) { return; }
            vec3 a = normalize(previous), b = normalize(motion);
            float turn = atan(length(cross(a, b)), dot(a, b));
            stability.w = max(stability.w, turn * ribbon_min_turn_radius_m / step_span);
            if (turn > stability.x) {
                stability.x = turn;
                stability.z = x;
            }
        }

        vec4 cross_shore(float speed, out vec4 stability) {
            const float GAP = 1.3;
            vec3 point = vec3(-26.0, 0.0, 0.0);
            point.y = ribbon_sea_height(point.xz, 0.0) + GAP;
            vec3 air = vec3(speed, 0.0, 0.0), velocity = coastal_advection(air);
            vec4 state = vec4(0.0, 0.0, 1.0, COASTAL_BRUSH_MARK);
            float trough = point.y, water_gap = GAP, lift = 0.0, rock_gap = 100.0;
            vec3 previous_step = vec3(0.0);
            stability = vec4(0.0);
            for (int i = 0; i < 220; i++) {
                vec3 prior = point;
                bool coastal = abs(state.w) >= COASTAL_BRUSH_MARK;
                if (coastal) {
                    point = advance_coastal_ribbon(point, air, float(i) * STEP, STEP, GAP, 0.55, velocity, state);
                } else {
                    point = advance_ribbon(point, air * ribbon_motion_scale, 1.0, STEP, 0.55, velocity, state.z);
                }
                vec3 motion = point - prior;
                track_turn(previous_step, motion, point.x, stability);
                if (coastal && abs(state.w) >= COASTAL_BRUSH_MARK) { stability.y = max(stability.y, length(motion.xz) / STEP); }
                previous_step = motion;
                if (point.x < -10.0) {
                    trough = min(trough, point.y);
                    water_gap = min(water_gap, point.y - ribbon_sea_height(point.xz, 0.0));
                }
                if (point.x < 0.0) { lift = max(lift, point.y); }
                if (point.x < 16.0) { rock_gap = min(rock_gap, coastal_obstacle_gap(point)); }
                if (point.x > 4.0) { break; }
            }
            return vec4(trough, water_gap, lift, rock_gap);
        }

        void fragment() {
            vec4 stability;
            vec4 result = cross_shore(UV.x < 0.5 ? 18.0 : 40.0, stability);
            bool wet = ribbon_water_column(vec2(-5.0, 0.0)).x > 0.0
                && ribbon_water_column(vec2(5.0, 0.0)).x < 0.0;
            bool parallel = cliff_lift_at(vec3(-4.0, 2.0, 0.0), vec2(0, 1), vec2(-1, 0), 18.0, 0.0).x == 0.0;
            bool surf = result.x < -0.18 && result.y > 0.45;
            bool lift = result.z > 14.0 && result.w >= GEOMETRY_CLEARANCE_M;
            bool smooth_step = stability.w <= 1.01 && stability.y <= COASTAL_MAX_SPEED + 0.15;
            if (UV.y < 0.25) { COLOR = vec4(float(wet && parallel), float(surf && lift), float(smooth_step), 1.0); }
            else if (UV.y < 0.50) { COLOR = vec4(stability.x, stability.y / 32.0, (stability.z + 32.0) / 32.0, 1.0); }
            else { COLOR = vec4((result.x + 4.0) / 8.0, result.y / 4.0, result.z / 24.0, 1.0); }
        }
        """;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The coastal wind probe requires Forward+.");
        using var cliff = Cliff();
        using var water = Bed();
        using var waves = Waves();
        using var shader = new Shader { Code = Probe };
        using var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("obstacle_heights", cliff);
        material.SetShaderParameter("ribbon_flow_heights", cliff);
        material.SetShaderParameter("world_to_coast", Transform3D.Identity);
        material.SetShaderParameter("inverse_map_span", 2f / Columns);
        material.SetShaderParameter("coastal_bed", water);
        material.SetShaderParameter("fft_sea_field", waves);
        material.SetShaderParameter("fft_sea_gains", Vector2.Down);
        var probe = new SubViewport { Size = new Vector2I(4, 4), Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(probe);
        probe.AddChild(new ColorRect { Size = probe.Size, Material = material });
        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var pixels = probe.GetTexture().GetImage();
        Verify(pixels, 1, 18);
        Verify(pixels, 2, 40);
        probe.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        Quit();
    }

    private static void Verify(Image pixels, int column, int speed)
    {
        var checks = pixels.GetPixel(column, 0);
        var motion = pixels.GetPixel(column, 1);
        var metrics = pixels.GetPixel(column, 2);
        string report = $"Coastal wind {speed} m/s: lowest head {metrics.R * 8 - 4:F2} m, " +
            $"min over-water gap {metrics.G * 4:F2} m, windward climb {metrics.B * 24:F2} m. " +
            $"Max step turn {Mathf.RadToDeg(motion.R):F1}° at x={motion.B * 32 - 32:F1} m, " +
            $"max horizontal speed {motion.G * 32:F1} m/s.";
        if (checks.R < 0.9 || checks.G < 0.9 || checks.B < 0.9)
            throw new InvalidOperationException($"{report} Wet bed / sea and cliff clearance / stable motion: {checks}.");
        GD.Print(report);
    }

    private static ImageTexture Cliff()
    {
        using var image = Image.CreateEmpty(Columns, Columns, false, Image.Format.Rh);
        image.Fill(Colors.Black);
        image.FillRect(new Rect2I(Columns / 2, 0, Columns / 2, Columns), new Color(18, 0, 0));
        return ImageTexture.CreateFromImage(image);
    }

    private static ImageTexture Bed()
    {
        using var image = Image.CreateEmpty(Columns, Columns, false, Image.Format.Rgbaf);
        image.Fill(Colors.Black);
        image.FillRect(new Rect2I(0, 0, Columns / 2, Columns), new Color(0.4f, 0, 0));
        return ImageTexture.CreateFromImage(image);
    }

    private static ImageTexture Waves()
    {
        using var image = Image.CreateEmpty(FftSide, 4 * TileRows, false, Image.Format.Rgbaf);
        image.Fill(Colors.Black);
        for (int x = 0; x < FftSide; x++)
        {
            float wave = 2.9f * Mathf.Sin(Mathf.Tau * 4 * x / FftSide);
            image.FillRect(new Rect2I(x, TileRows, 1, FftSide + 1), new Color(0, wave, 0));
        }
        return ImageTexture.CreateFromImage(image);
    }
}
