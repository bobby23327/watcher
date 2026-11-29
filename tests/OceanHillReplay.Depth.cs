using Godot;
using System;
using System.Threading.Tasks;

public partial class OceanHillReplay
{
    private readonly record struct DepthAtTarget(float opaque_range_m, float final_range_m, float target_range_m,
        int screen_x, int screen_y);
    private const string DepthCopy = """
        shader_type canvas_item;
        render_mode unshaded;
        uniform sampler2D scene_opaque : filter_nearest, repeat_disable;
        uniform sampler2D scene_water : filter_nearest, repeat_disable;
        uniform vec2 pupil;
        void fragment() {
            COLOR = vec4(8192.0 * textureLod(scene_opaque, pupil, 0.0).r,
                8192.0 * textureLod(scene_water, pupil, 0.0).r, 0.0, 1.0);
        }
        """;

    private async Task<DepthAtTarget> CaptureDepth(Camera3D camera, Vector3 target)
    {
        var original = camera.Compositor;
        var opaque = DepthRecorder(CompositorEffect.EffectCallbackTypeEnum.PreTransparent);
        var water = DepthRecorder(CompositorEffect.EffectCallbackTypeEnum.PostTransparent);
        using var composite = new Compositor();
        var effects = original.CompositorEffects.Duplicate();
        effects.Add(opaque);
        effects.Add(water);
        composite.CompositorEffects = effects;
        camera.Compositor = composite;
        try
        {
            await Frames(2);
            opaque.RequestSnapshot();
            water.RequestSnapshot();
            await Frames(4);
            Require(water.Publications == 1 && opaque.CapturedFrame == water.CapturedFrame, "Unpaired pre/post-transparent depths.");
            return await ReadPupilDepth(camera, target, opaque.Snapshot, water.Snapshot);
        }
        finally
        {
            camera.Compositor = original;
            await Draw();
            opaque.Release();
            water.Release();
            RenderingServer.ForceSync();
        }
    }

    private ShoreStormTimingDepth DepthRecorder(CompositorEffect.EffectCallbackTypeEnum stage) => new()
    {
        ExpectedSize = Root.Size, EffectCallbackType = stage,
        ExpectedTarget = RenderingServer.ViewportGetRenderTarget(Root.GetViewportRid())
    };

    private async Task<DepthAtTarget> ReadPupilDepth(Camera3D camera, Vector3 target, Texture2D opaque, Texture2D water)
    {
        Vector2 pixel = camera.UnprojectPosition(target).Floor() + Vector2.One * 0.5f;
        Require(pixel.X > 5f && pixel.Y > 5f && pixel.X < Root.Size.X - 5 && pixel.Y < Root.Size.Y - 5,
            $"Target fell outside the active viewport at {pixel}.");
        using var shader = new Shader { Code = DepthCopy };
        var view = FoamTransport.CreateField(new(2, 2), shader, out var material);
        material.SetShaderParameter("scene_opaque", opaque);
        material.SetShaderParameter("scene_water", water);
        material.SetShaderParameter("pupil", pixel / (Vector2)Root.Size);
        Root.AddChild(view);
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await Frames(2);
        using var result = view.GetTexture().GetImage();
        Color sample = result.GetPixel(0, 0);
        view.Free();
        float cosine = -camera.GetCameraTransform().Basis.Z.Dot(camera.ProjectRayNormal(pixel));
        float Range(float code) => camera.Near * camera.Far / (camera.Near + code * (camera.Far - camera.Near) / 8192f) / cosine;
        return new(Range(sample.R), Range(sample.G), camera.GetCameraTransform().Origin.DistanceTo(target), (int)pixel.X, (int)pixel.Y);
    }
}
