using Godot;
using System;
using System.Threading.Tasks;

public partial class OceanSurfaceGridTest
{
    private async Task CheckFrustumEdges()
    {
        await CheckClipDecisions();
        var view = new SubViewport { Size = new(280, 168), OwnWorld3D = true, TransparentBg = true };
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        Root.AddChild(view);
        using var shader = new Shader { Code = FrustumProbeShader };
        using var probe = new ShaderMaterial { Shader = shader };
        probe.SetShaderParameter("swell_grid_half_intervals", VoyageHalfIntervals);
        probe.SetShaderParameter("fft_displacement_bound", new Vector3(9, 12, 8));
        probe.SetShaderParameter("orbital_steepness", 1f);
        var mesh = new PlaneMesh { Size = new(2, 2), SubdivideWidth = 254, SubdivideDepth = 254 };
        view.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = probe, CustomAabb = new(new(-8400, -100, -8400), new(16800, 200, 16800)) });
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
        await CheckHillClipPoses(view, mesh, eye, probe);
        view.Free();
        GD.Print("Projected sea frustum: seven full-mesh pairs are pixel-identical, including summit, valley and horizon edges.");
    }

    private async Task CheckHillClipPoses(SubViewport view, PlaneMesh mesh, Camera3D eye, ShaderMaterial probe)
    {
        mesh.SubdivideWidth = mesh.SubdivideDepth = OceanSurfaceGrid.HillSubdivisions;
        probe.SetShaderParameter("swell_grid_half_intervals", (mesh.SubdivideWidth + 1) * 0.5f);
        probe.SetShaderParameter("swell_grid_hill_rings", true);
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
        #include "res://world/weather/ocean_surface.gdshaderinc"
        #include "res://world/weather/ocean_grid_visibility.gdshaderinc"
        uniform bool probe_cull = false;
        varying vec3 marker;
        void vertex() {
            vec2 source = swell_grid_point(VERTEX.xz);
            bool outside = ocean_grid_outside_view(VERTEX.xz, source, PROJECTION_MATRIX * MODELVIEW_MATRIX);
            if (probe_cull && outside) {
                VERTEX = vec3(source.x, u_TideLevel, source.y);
                marker = vec3(1.0, 0.0, 1.0);
            } else {
                float phase = dot(source, vec2(0.039, 0.047));
                float ridge = sin(dot(source, vec2(0.0083, -0.011)));
                vec3 hill = vec3(hill_displacement_bound.y, hill_displacement_bound.x, -hill_displacement_bound.y) * ridge;
                VERTEX = vec3(source.x + 9.0 * cos(phase), 12.0 * sin(phase), source.y + 8.0 * cos(phase)) + hill;
                marker = vec3(0.1, 0.7 + 0.3 * sin(phase), 0.9);
            }
        }
        void fragment() { ALBEDO = marker; }
        """;
}
