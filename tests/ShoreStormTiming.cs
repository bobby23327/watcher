using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

internal sealed class ShoreStormTiming : IDisposable
{
    private const uint TimingLayer = 1u << 22;
    private const int PipelineWarmupFrames = 12, ModeSettleFrames = 2;
    private readonly Surf _surf;
    private readonly Camera3D _eye, _probe;
    private readonly Viewport _source;
    private readonly SubViewport _view;
    private readonly ShoreStormTimingDepth _depth;
    private readonly ShoreStormTimingQueries _queries = new();
    private readonly Compositor _originalFx;
    private readonly HashSet<(string, int)> _keys = [];
    private readonly HashSet<(string, Surf.SprayResolution)> _warm = [];
    private readonly List<VisualInstance3D> _litSources = [];
    private readonly uint _originalLayers;
    private readonly bool _originalMeasure;
    private readonly Surf.SprayResolution _originalMode;

    internal ShoreStormTiming(Surf surf, Camera3D camera, Viewport view)
    {
        _surf = surf ?? throw new ArgumentNullException(nameof(surf));
        _eye = camera ?? throw new ArgumentNullException(nameof(camera));
        _source = view ?? throw new ArgumentNullException(nameof(view));
        if (_eye.GetViewport() != _source || _source.Scaling3DScale != 1)
            throw new ArgumentException("Storm replay must use the viewport's native-resolution active camera.");
        if ((_eye.CullMask & TimingLayer) != 0 || _source.Msaa3D != Viewport.Msaa.Disabled)
            throw new ArgumentException("Spray timing requires an isolated probe layer and single-sample main color/depth.");
        _originalMode = surf.Resolution;
        _originalLayers = surf.Layers;
        _originalMeasure = ShoreSprayResolveEffect.MeasureGpu;
        _originalFx = camera.Compositor;
        _surf.Resolution = Surf.SprayResolution.Full;
        _depth = InstallRecorder();
        _view = CreateView();
        _probe = CreateCamera();
        _view.AddChild(_probe);
        _view.AddChild(DepthPlate());
        ShoreSprayResolveEffect.MeasureGpu = true;
    }

    private ShoreStormTimingDepth InstallRecorder()
    {
        var recorder = new ShoreStormTimingDepth { ExpectedSize = (Vector2I)_source.GetTexture().GetSize(), Queries = _queries,
            ExpectedTarget = RenderingServer.ViewportGetRenderTarget(_source.GetViewportRid()) };
        var effects = new Godot.Collections.Array<CompositorEffect>();
        if (_originalFx != null)
            foreach (var effect in _originalFx.CompositorEffects) effects.Add(effect);
        effects.Add(recorder);
        _eye.Compositor = new Compositor { CompositorEffects = effects };
        return recorder;
    }

    private SubViewport CreateView()
    {
        var view = new SubViewport { Name = "NativeSprayTiming", Size = _depth.ExpectedSize,
            World3D = _eye.GetWorld3D(), Msaa3D = _source.Msaa3D, Scaling3DScale = 1,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        _source.AddChild(view);
        return view;
    }

    private Camera3D CreateCamera()
    {
        var effects = new Godot.Collections.Array<CompositorEffect>();
        var begin = CompositorEffect.EffectCallbackTypeEnum.PreTransparent;
        var end = CompositorEffect.EffectCallbackTypeEnum.PostTransparent;
        foreach (var stage in new[] { begin, end })
            effects.Add(new ShoreStormTimingMarker { Queries = _queries, EffectCallbackType = stage });
        return new Camera3D { Name = "ClippedNativeSpray", CullMask = TimingLayer,
            Environment = _eye.Environment, Attributes = _eye.Attributes, Compositor = new Compositor { CompositorEffects = effects } };
    }

    private MeshInstance3D DepthPlate()
    {
        // Replaying this exact opaque depth preserves hardware rejection and the native spray's soft-intersection lookup.
        var material = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type spatial;
            render_mode unshaded, cull_disabled, fog_disabled;
            uniform sampler2D frozen_depth : filter_nearest, repeat_disable;
            void vertex() { POSITION = vec4(VERTEX.xy, 1.0, 1.0); }
            void fragment() { DEPTH = textureLod(frozen_depth, SCREEN_UV, 0.0).r; }
            """ } };
        material.SetShaderParameter("frozen_depth", _depth.Snapshot);
        return new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One * 2 }, Layers = TimingLayer,
            MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(Vector3.One * -10000, Vector3.One * 20000), IgnoreOcclusionCulling = true };
    }

    internal async Task Measure(string scene, int sample)
    {
        if (string.IsNullOrWhiteSpace(scene) || sample < 0 || !_keys.Add((scene, sample)))
            throw new ArgumentException($"Invalid or repeated spray timing key {scene}/{sample}.");
        var start = sample % 2 == 0 ? Surf.SprayResolution.Full : Surf.SprayResolution.Half;
        var other = start == Surf.SprayResolution.Full ? Surf.SprayResolution.Half : Surf.SprayResolution.Full;
        await MeasureMode(scene, sample, start);
        await MeasureMode(scene, sample, other);
        _surf.Resolution = Surf.SprayResolution.Full;
        _surf.Layers = _originalLayers;
    }

    private async Task MeasureMode(string scene, int sample, Surf.SprayResolution mode)
    {
        _surf.Resolution = mode;
        if (mode == Surf.SprayResolution.Full) await PrepareFull();
        else PrepareHalf();
        bool first = _warm.Add((scene, mode));
        await Frames(first ? PipelineWarmupFrames : ModeSettleFrames);
        if (mode == Surf.SprayResolution.Full && first) await ValidateNativeDraw();
        Rid view = mode == Surf.SprayResolution.Half ? _surf.HalfSprayViewport.GetViewportRid() : default;
        _queries.Request(scene, sample, mode, view);
        await Frames(2);
        _queries.CheckIssued();
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        if (mode == Surf.SprayResolution.Full) _surf.Layers = _originalLayers;
    }

    private async Task PrepareFull()
    {
        _surf.Layers = _originalLayers | TimingLayer;
        WaterlineView.AlignProjection(_probe, _eye, _eye.Far);
        _probe.Environment = _eye.Environment;
        _probe.Attributes = _eye.Attributes;
        MarkLighting();
        int prior = _depth.Publications;
        _depth.RequestSnapshot();
        await Frames(2);
        if (_depth.Publications != prior + 1)
            throw new InvalidOperationException("Missing matched main-camera opaque depth for the spray query.");
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
    }

    private void PrepareHalf()
    {
        var view = _surf.HalfSprayViewport ?? throw new InvalidOperationException("Missing half spray view.");
        if (view.Size != (_depth.ExpectedSize + Vector2I.One) / 2)
            throw new InvalidOperationException($"Half spray size {view.Size} does not match native {_depth.ExpectedSize}.");
        RenderingServer.ViewportSetMeasureRenderTime(view.GetViewportRid(), true);
    }

    private async Task ValidateNativeDraw()
    {
        var visible = Viewport.RenderInfoType.Visible;
        var draws = Viewport.RenderInfo.DrawCallsInFrame;
        int on = _view.GetRenderInfo(visible, draws);
        _surf.Layers = _originalLayers;
        await Frames(ModeSettleFrames);
        int off = _view.GetRenderInfo(visible, draws);
        _surf.Layers |= TimingLayer;
        await Frames(ModeSettleFrames);
        if (on <= off)
            throw new InvalidOperationException($"Missing native spray draw in the full-resolution timing pass ({on}/{off}).");
    }

    private void MarkLighting()
    {
        // Forward+ culls the light and fog instances against the camera before shading the spray mesh.
        foreach (string type in new[] { "Light3D", "FogVolume" })
        foreach (var node in _source.GetTree().Root.FindChildren("*", type, true, false))
        {
            var visual = (VisualInstance3D)node;
            if (visual.GetWorld3D() != _eye.GetWorld3D() || (visual.Layers & _eye.CullMask) == 0 ||
                (visual.Layers & TimingLayer) != 0) continue;
            visual.Layers |= TimingLayer;
            _litSources.Add(visual);
        }
    }

    private async Task Frames(int count)
    {
        for (int index = 0; index < count; index++)
        {
            await _source.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            _queries.Poll();
        }
    }

    internal async Task Finish(string csvPath)
    {
        int delay = (int)RenderingServer.GetRenderingDevice().GetFrameDelay();
        await Frames(delay + 6);
        _queries.Report(csvPath);
    }

    public void Dispose()
    {
        _surf.Resolution = Surf.SprayResolution.Full;
        _eye.Compositor = _originalFx;
        _surf.Layers = _originalLayers;
        foreach (var visual in _litSources)
            if (GodotObject.IsInstanceValid(visual)) visual.Layers &= ~TimingLayer;
        _view.QueueFree();
        ShoreSprayResolveEffect.MeasureGpu = _originalMeasure;
        _depth.Release();
        _surf.Resolution = _originalMode;
    }
}
