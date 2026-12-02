using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class OceanSurfaceGridTest
{
    private async Task CheckFlightCrestLighting(SubViewport view, Ocean sea, Camera3D eye, Vector3 start)
    {
        PrepareCrestCapture(view, sea, eye);
        var sites = CrestProbeSites(start);
        var mesh = await MeasureCrestLuminance(view, sea, eye, sites, start, moveEye: false);
        var flight = await MeasureCrestLuminance(view, sea, eye, sites, start, moveEye: true);
        GD.Print($"Frozen crest luminance contrast {flight.Contrast:F3}, second difference (P95) " +
            $"{mesh.Change:F3} following mesh / {flight.Change:F3} moving camera, in SDR codes.");
        Require(flight.Contrast > 16f && mesh.Contrast > 16f, "Frozen wave crests lost their luminance contrast.");
        Require(mesh.Change < 1.7f && flight.Change < 14f, "Frozen wave crests flickered during the flight replay.");
    }

    private async Task<(float Contrast, float Change)> MeasureCrestLuminance(SubViewport view, Ocean sea, Camera3D eye,
        List<Vector2> sites, Vector3 start, bool moveEye)
    {
        const int LegFrames = 12;
        const float StepMeters = 0.15f;
        var changes = new List<float>();
        float[] previous = [], earlier = [];
        for (int frame = 0; frame <= 2 * LegFrames; frame++)
        {
            float travel = StepMeters * Math.Min(frame, 2 * LegFrames - frame);
            eye.Position = start + Vector3.Forward * travel;
            sea.UpdateSurfaceObserver(eye);
            // The held view isolates mesh resampling. The travelling view also crosses the pixel grid.
            if (!moveEye) eye.Position = start;
            eye.ResetPhysicsInterpolation();
            var current = await ReadCrestLuminance(view, sea, eye, sites);
            if (frame >= 2 && frame != LegFrames + 1)
                for (int i = 0; i < current.Length; i++)
                    changes.Add(Mathf.Abs(current[i] - 2f * previous[i] + earlier[i]));
            earlier = previous;
            previous = current;
        }
        Array.Sort(previous);
        changes.Sort();
        float contrast = previous[(int)(0.95f * previous.Length)] - previous[(int)(0.05f * previous.Length)];
        return (contrast, changes[(int)(0.95f * changes.Count)]);
    }

    private void PrepareCrestCapture(SubViewport view, Ocean sea, Camera3D eye)
    {
        Root.HdrOutputRequested = false;
        view.Msaa3D = Viewport.Msaa.Msaa2X;
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        eye.Far = 4000f;
        var environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new(0.46f, 0.57f, 0.65f), AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new(0.74f, 0.81f, 0.88f), AmbientLightEnergy = 0.72f };
        eye.Environment = environment;
        var sun = new DirectionalLight3D { RotationDegrees = new(-35f, 128f, 0f) };
        view.AddChild(sun);
        sea.UpdateScattering(sun, environment);
        foreach (string name in new[] { "Surf", "CrestFronts", "Spindrift" }) sea.GetNode<Node3D>(name).Hide();
    }

    private static List<Vector2> CrestProbeSites(Vector3 start)
    {
        const int HalfWidth = 24, NearMeters = 34, FarMeters = 82;
        const float SiteSpacing = 0.43f;
        var sites = new List<Vector2>();
        for (int z = NearMeters; z <= FarMeters; z++)
        for (int x = -HalfWidth; x <= HalfWidth; x++)
            sites.Add(new(start.X + SiteSpacing * x + 0.123f, start.Z - z - 0.27f));
        return sites;
    }

    private async Task<float[]> ReadCrestLuminance(SubViewport view, Ocean sea, Camera3D eye, List<Vector2> sites)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = view.GetTexture().GetImage();
        var samples = new float[sites.Count];
        for (int i = 0; i < samples.Length; i++)
        {
            var p = sites[i];
            var onScreen = eye.UnprojectPosition(new(p.X, sea.SampleRenderedHeight(p), p.Y)) - Vector2.One * 0.5f;
            samples[i] = BilinearLuminance(image, onScreen);
        }
        return samples;
    }

    private static float BilinearLuminance(Image image, Vector2 pixel)
    {
        var point = (Vector2I)pixel.Floor();
        Vector2 phase = pixel - (Vector2)point;
        var top = image.GetPixel(point.X, point.Y).Lerp(image.GetPixel(point.X + 1, point.Y), phase.X);
        var bottom = image.GetPixel(point.X, point.Y + 1).Lerp(image.GetPixel(point.X + 1, point.Y + 1), phase.X);
        var color = top.Lerp(bottom, phase.Y);
        return 255f * (0.2126f * color.R + 0.7152f * color.G + 0.0722f * color.B);
    }

    private async Task CheckFrustumEdges()
    {
        await CheckClipDecisions();
        var view = new SubViewport { Size = new(280, 168), OwnWorld3D = true, TransparentBg = true };
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        Root.AddChild(view);
        using var shader = new Shader { Code = FrustumProbeShader };
        using var probe = new ShaderMaterial { Shader = shader };
        probe.SetShaderParameter("fft_displacement_bound", new Vector3(9, 12, 8));
        probe.SetShaderParameter("orbital_steepness", 1f);
        probe.SetShaderParameter("voyage_grid_center", new Vector2(0.083f, -0.067f));
        probe.SetShaderParameter("ocean_tile_blend", OceanTileLayout.MorphRanges());
        var layout = new OceanTileLayout();
        layout.Update(new(0.083f, -0.067f));
        var batch = new OceanTileBatch();
        batch.Publish(layout);
        view.AddChild(new MultiMeshInstance3D { Multimesh = batch.Mesh, MaterialOverride = probe,
            CustomAabb = new(new(-11000, -100, -11000), new(22000, 200, 22000)) });
        var eye = new Camera3D { Fov = 70, Near = 0.1f, Far = 8000f, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        view.AddChild(eye);
        eye.MakeCurrent();
        await CheckClipPose(view, eye, probe, new(-0.032f, 1.5f, 0), new(27, -1f, -50));
        await CheckClipPose(view, eye, probe, new(0.032f, 1.5f, 0), new(-27, -1f, -50));
        await CheckClipPose(view, eye, probe, new(7f, -0.3f, 1f), new(-10, 1, 40));
        await CheckClipPose(view, eye, probe, new(0, 90f, 0), new(0, 0, -1));
        eye.Projection = Camera3D.ProjectionType.Orthogonal;
        eye.Size = 180f;
        await CheckClipPose(view, eye, probe, new(0, 16f, 7950), new(0, 3f, 8200));
        await CheckHillClipPoses(view, eye, probe);
        view.Free();
        GD.Print("Tiled sea frustum: seven full-mesh pairs are pixel-identical, including summit, valley and horizon edges.");
    }

    private async Task CheckHillClipPoses(SubViewport view, Camera3D eye, ShaderMaterial probe)
    {
        probe.SetShaderParameter("hill_displacement_bound", new Vector2(16f, 3f));
        eye.Projection = Camera3D.ProjectionType.Perspective;
        await CheckClipPose(view, eye, probe, new(0, -5f, 0), new(30f, 4f, -150f));
        await CheckClipPose(view, eye, probe, new(35f, 14f, 0), new(-60f, 0, -1000f));
    }

    private async Task CheckClipPose(SubViewport view, Camera3D eye, ShaderMaterial pass, Vector3 position, Vector3 target)
    {
        eye.LookAtFromPosition(position, target);
        using var full = await ReadClipView(view, pass, false);
        using var cut = await ReadClipView(view, pass, true);
        var data = full.GetData();
        Require(Array.Exists(data, value => value > 180), "The reference sea frustum produced no visible fragments.");
        Require(data.AsSpan().SequenceEqual(cut.GetData()), $"Culling changed the sea picture at {position} looking at {target}.");
    }

    private async Task<Image> ReadClipView(SubViewport view, ShaderMaterial pass, bool cull)
    {
        pass.SetShaderParameter("probe_cull", cull);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return view.GetTexture().GetImage();
    }

    private async Task CheckClipDecisions()
    {
        var field = new SubViewport { Size = new(4, 2), Disable3D = true, UseHdr2D = true, TransparentBg = true };
        field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        using var shader = new Shader { Code = ClipDecisionShader };
        using var pass = new ShaderMaterial { Shader = shader };
        pass.SetShaderParameter("clip_matrix", Projection.CreatePerspective(70f, 1f, 0.1f, 8000f, false));
        pass.SetShaderParameter("swell_grid_half_intervals", VoyageHalfIntervals);
        field.AddChild(new ColorRect { Size = field.Size, Material = pass });
        Root.AddChild(field);
        await CheckDecisionPixels(field, false);
        pass.SetShaderParameter("fft_displacement_bound", new Vector3(9, 12, 8));
        await CheckDecisionPixels(field, true);
        pass.SetShaderParameter("special_sea_state", Vector3.Right);
        await CheckDecisionPixels(field, false);
        pass.SetShaderParameter("special_sea_state", Vector3.Zero);
        pass.SetShaderParameter("shore_backwash_grid", new Vector4(0.001f, 0.001f, 0.5f, 0.5f));
        await CheckDecisionPixels(field, false);
        field.Free();
    }

    private async Task CheckDecisionPixels(SubViewport field, bool cullBehindEye)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = field.GetTexture().GetImage();
        Require((image.GetPixel(0, 0).R > 0.5) == cullBehindEye && image.GetPixel(1, 0).R == 0f && image.GetPixel(2, 0).R == 0f,
            $"Frustum guard failed behind-eye / visible / near-plane membership with behind-eye skip {cullBehindEye}.");
    }

    private const string ClipDecisionShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/horizon_light.gdshaderinc"
        #include "res://world/weather/atmosphere/maritime_far_sea.gdshaderinc"
        #include "res://world/weather/ocean_surface.gdshaderinc"
        #include "res://world/weather/ocean_grid_visibility.gdshaderinc"
        uniform mat4 clip_matrix;
        void fragment() {
            int i = int(FRAGCOORD.x);
            vec2 uv = vec2(0.0, i == 0 ? 0.68 : (i == 1 ? -0.68 : 0.01));
            COLOR = vec4(float(ocean_grid_outside_view(uv, swell_grid_point(uv), clip_matrix)), 0.0, 0.0, 1.0);
        }
        """;

    private const string FrustumProbeShader = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, fog_disabled;
        #include "res://world/weather/horizon_light.gdshaderinc"
        #include "res://world/weather/atmosphere/maritime_far_sea.gdshaderinc"
        #include "res://world/weather/ocean_surface.gdshaderinc"
        #include "res://world/weather/ocean_tiles.gdshaderinc"
        #include "res://world/weather/ocean_grid_visibility.gdshaderinc"
        uniform bool probe_cull = false;
        varying vec3 marker;
        vec3 displaced(vec2 source) {
            float phase = dot(source, vec2(0.039, 0.047));
            float ridge = sin(dot(source, vec2(0.0083, -0.011)));
            vec3 hill = vec3(hill_displacement_bound.y, hill_displacement_bound.x, -hill_displacement_bound.y) * ridge;
            return vec3(source.x + 9.0 * cos(phase), 12.0 * sin(phase), source.y + 8.0 * cos(phase)) + hill;
        }
        void vertex() {
            OceanTileVertex tile = ocean_tile_vertex(VERTEX.xz, INSTANCE_CUSTOM);
            vec2 source = tile.source;
            bool outside = ocean_surface_outside_view(source, tile.span * (tile.blend > 0.0 ? 2.0 : 1.0),
                    PROJECTION_MATRIX * MODELVIEW_MATRIX);
            if (probe_cull && outside) {
                VERTEX = vec3(source.x, u_TideLevel, source.y);
                marker = vec3(1.0, 0.0, 1.0);
            } else {
                int count = ocean_tile_sample_count(tile);
                vec3 surface = vec3(0.0);
                for (int i = 0; i < count; i++) {
                    vec4 point = ocean_tile_sample_at(tile, i, count);
                    surface = mix(surface, displaced(point.xy), point.w);
                }
                VERTEX = surface;
                marker = vec3(0.1, 0.7 + 0.3 * sin(dot(source, vec2(0.039, 0.047))), 0.9);
            }
        }
        void fragment() { ALBEDO = marker; }
        """;
}
