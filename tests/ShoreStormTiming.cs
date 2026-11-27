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
    private readonly ShoreStormTimingDepth _opaque, _afterWater;
    private readonly MultiMeshInstance3D _sheets, _crests, _nativeCrests;
    private readonly ShoreStormTimingQueries _queries = new();
    private readonly HashSet<(string, int)> _keys = [];
    private readonly HashSet<(string, Surf.SprayResolution)> _warm = [];
    private readonly List<VisualInstance3D> _litSources = [];
    private readonly List<Light3D> _illuminating = [];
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
        _originalMeasure = ShoreSprayResolveEffect.MeasureGpu;
        _surf.Resolution = Surf.SprayResolution.Full;
        _view = CreateView();
        _opaque = Recorder(CompositorEffect.EffectCallbackTypeEnum.PreTransparent);
        _afterWater = Recorder(CompositorEffect.EffectCallbackTypeEnum.PostTransparent);
        _probe = CreateCamera();
        _view.AddChild(_probe);
        _view.AddChild(DepthPlate());
        _sheets = ProbeSheets();
        _view.AddChild(_sheets);
        _nativeCrests = _surf.GetNode<MultiMeshInstance3D>("SurgeCrests");
        _crests = new MultiMeshInstance3D { Layers = TimingLayer, CustomAabb = _surf.CustomAabb,
            MaterialOverride = _sheets.MaterialOverride, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _view.AddChild(_crests);
        ShoreSprayResolveEffect.MeasureGpu = true;
    }

    private ShoreStormTimingDepth Recorder(CompositorEffect.EffectCallbackTypeEnum stage) => new() {
        ExpectedSize = _view.Size, EffectCallbackType = stage,
        ExpectedTarget = RenderingServer.ViewportGetRenderTarget(_view.GetViewportRid()) };

    private SubViewport CreateView()
    {
        var view = new SubViewport { Name = "NativeSprayTiming", Size = (Vector2I)_source.GetTexture().GetSize(),
            World3D = _eye.GetWorld3D(), Msaa3D = _source.Msaa3D, Scaling3DScale = 1,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        _source.AddChild(view);
        return view;
    }

    private Camera3D CreateCamera()
    {
        Godot.Collections.Array<CompositorEffect> effects = [_opaque, _afterWater];
        var begin = CompositorEffect.EffectCallbackTypeEnum.PreTransparent;
        var end = CompositorEffect.EffectCallbackTypeEnum.PostTransparent;
        foreach (var stage in new[] { begin, end })
            effects.Add(new ShoreStormTimingMarker { Queries = _queries, EffectCallbackType = stage });
        return new Camera3D { Name = "ClippedNativeSpray", CullMask = TimingLayer,
            PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
            Environment = _eye.Environment, Attributes = _eye.Attributes, Compositor = new Compositor { CompositorEffects = effects } };
    }

    private MeshInstance3D DepthPlate()
    {
        // The transparent water writes hardware depth before the production spray draws.
        var material = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type spatial;
            render_mode unshaded, cull_disabled, fog_disabled;
            uniform sampler2D frozen_depth : filter_nearest, repeat_disable;
            void vertex() { POSITION = vec4(VERTEX.xy, 1.0, 1.0); }
            void fragment() { DEPTH = textureLod(frozen_depth, SCREEN_UV, 0.0).r; }
            """ } };
        material.SetShaderParameter("frozen_depth", _afterWater.Snapshot);
        return new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One * 2 }, Layers = TimingLayer,
            MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(Vector3.One * -10000, Vector3.One * 20000), IgnoreOcclusionCulling = true };
    }

    private MultiMeshInstance3D ProbeSheets()
    {
        var shader = GD.Load<Shader>("res://tests/ShoreStormTimingNative.gdshader")
            ?? throw new InvalidOperationException("Missing spray replay shader.");
        var material = new ShaderMaterial { Shader = shader, RenderPriority = _surf.MaterialOverride.RenderPriority };
        material.SetShaderParameter("opaque_depth", _opaque.Snapshot);
        return new MultiMeshInstance3D { Layers = TimingLayer, MaterialOverride = material, CustomAabb = _surf.CustomAabb,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    private void CopyNativeInputs()
    {
        var material = (ShaderMaterial)_sheets.MaterialOverride;
        var native = (ShaderMaterial)_surf.MaterialOverride;
        foreach (var field in material.Shader.GetShaderUniformList())
        {
            StringName name = field.AsGodotDictionary()["name"].AsStringName();
            if (name != "opaque_depth") material.SetShaderParameter(name, native.GetShaderParameter(name));
        }
        _sheets.Multimesh = _surf.Multimesh;
        _sheets.GlobalTransform = _surf.GlobalTransform;
        _crests.Multimesh = _nativeCrests.Multimesh;
        _crests.GlobalTransform = _nativeCrests.GlobalTransform;
        _crests.Visible = _nativeCrests.IsVisibleInTree();
    }

    internal async Task Measure(string scene, int sample)
    {
        if (string.IsNullOrWhiteSpace(scene) || sample < 0 || !_keys.Add((scene, sample)))
            throw new ArgumentException($"Invalid or repeated spray timing key {scene}/{sample}.");
        var start = sample % 2 == 0 ? Surf.SprayResolution.Full : Surf.SprayResolution.Half;
        var other = start == Surf.SprayResolution.Full ? Surf.SprayResolution.Half : Surf.SprayResolution.Full;
        await PrepareFrozenDepth();
        await MeasureMode(scene, sample, start);
        await MeasureMode(scene, sample, other);
        _surf.Resolution = Surf.SprayResolution.Full;
    }

    private async Task MeasureMode(string scene, int sample, Surf.SprayResolution mode)
    {
        _surf.Resolution = mode;
        CopyNativeInputs();
        _sheets.Visible = mode == Surf.SprayResolution.Full;
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        if (mode == Surf.SprayResolution.Half) PrepareHalf();
        bool first = _warm.Add((scene, mode));
        await Frames(first ? PipelineWarmupFrames : ModeSettleFrames);
        if (mode == Surf.SprayResolution.Full && first) await ValidateNativeDraw();
        Rid view = mode == Surf.SprayResolution.Half ? _surf.HalfSprayViewport.GetViewportRid() : default;
        _queries.Request(scene, sample, mode, view);
        await Frames(2);
        _queries.CheckIssued();
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
    }

    private async Task PrepareFrozenDepth()
    {
        _surf.Resolution = Surf.SprayResolution.Full;
        WaterlineView.AlignProjection(_probe, _eye, _eye.Far);
        _probe.Environment = _eye.Environment;
        _probe.Attributes = _eye.Attributes;
        MarkLighting();
        // The opaque scene and the depth-writing ocean are identical for both modes of this frozen shot.
        _probe.CullMask = _eye.CullMask;
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        await CaptureDepthPair();
        _probe.CullMask = TimingLayer;
    }

    private async Task CaptureDepthPair()
    {
        int priorOpaque = _opaque.Publications, priorWater = _afterWater.Publications;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            _opaque.RequestSnapshot();
            _afterWater.RequestSnapshot();
        }));
        int limit = (int)RenderingServer.GetRenderingDevice().GetFrameDelay() + ModeSettleFrames;
        for (int frame = 0; frame < limit && (_opaque.Publications == priorOpaque || _afterWater.Publications == priorWater); frame++)
            await Frames(1);
        if (_opaque.Publications != priorOpaque + 1 || _afterWater.Publications != priorWater + 1 ||
            _opaque.CapturedFrame != _afterWater.CapturedFrame)
            throw new InvalidOperationException($"Missing paired source depth. Opaque {_opaque.Publications}/{priorOpaque} at {_opaque.CapturedFrame}, " +
                $"water {_afterWater.Publications}/{priorWater} at {_afterWater.CapturedFrame}.");
    }

    private void PrepareHalf()
    {
        var view = _surf.HalfSprayViewport ?? throw new InvalidOperationException("Missing half spray view.");
        if (view.Size != (_opaque.ExpectedSize + Vector2I.One) / 2)
            throw new InvalidOperationException($"Half spray size {view.Size} does not match native {_opaque.ExpectedSize}.");
        RenderingServer.ViewportSetMeasureRenderTime(view.GetViewportRid(), true);
    }

    private async Task ValidateNativeDraw()
    {
        var visible = Viewport.RenderInfoType.Visible;
        var draws = Viewport.RenderInfo.DrawCallsInFrame;
        int on = _view.GetRenderInfo(visible, draws);
        _sheets.Visible = false;
        await Frames(ModeSettleFrames);
        int off = _view.GetRenderInfo(visible, draws);
        _sheets.Visible = true;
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
            if (visual is Light3D light && (light.LightCullMask & _surf.Layers) != 0 &&
                (light.LightCullMask & TimingLayer) == 0)
            {
                light.LightCullMask |= TimingLayer;
                _illuminating.Add(light);
            }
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
        foreach (var visual in _litSources)
            if (GodotObject.IsInstanceValid(visual)) visual.Layers &= ~TimingLayer;
        foreach (var light in _illuminating)
            if (GodotObject.IsInstanceValid(light)) light.LightCullMask &= ~TimingLayer;
        _view.QueueFree();
        ShoreSprayResolveEffect.MeasureGpu = _originalMeasure;
        _opaque.Release();
        _afterWater.Release();
        _surf.Resolution = _originalMode;
    }
}
