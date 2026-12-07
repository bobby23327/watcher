using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

[Tool]
internal partial class ShoreSprayHalfView : SubViewport
{
    private const int Divisor = 2;
    private static readonly ConditionalWeakTable<SceneTree, HashSet<ShoreSprayHalfView>> ActiveViews = new();
    private readonly List<ShoreSprayEmitter> _emitters = new();
    private readonly CaptureLighting _lighting = new();
    private readonly ShoreSprayExposure _exposure = new();
    private readonly Godot.Environment _unlit = new() { BackgroundMode = Godot.Environment.BGMode.Color };
    private readonly ShoreSprayResolveEffect _resolve = new();
    private readonly ShoreSprayCaptureEffect _handoff = new();
    private Camera3D _capture;
    private ShoreSprayViewLayers _layers;
    private Camera3D _observer;
    private Compositor _original, _installed;
    private Viewport _source;
    private HashSet<ShoreSprayHalfView> _activeViews;
    private bool _updating;

    internal static ShoreSprayEmitter Register(Surf owner, CoastalSprayDraw draw) =>
        Register(owner, draw.BindOffscreen(), ShoreSprayViewLayers.Source.Coast, draw);

    internal static ShoreSprayEmitter RegisterLaunch(MultiMeshInstance3D owner, ShaderMaterial material) =>
        Register(owner, material, ShoreSprayViewLayers.Source.Launch, null);

    private static ShoreSprayEmitter Register(MultiMeshInstance3D owner, ShaderMaterial material,
        ShoreSprayViewLayers.Source stage, CoastalSprayDraw coast)
    {
        var source = owner.GetViewport();
        var shared = source.GetChildren().OfType<ShoreSprayHalfView>()
            .FirstOrDefault(view => !view.IsQueuedForDeletion());
        if (shared == null)
        {
            shared = new ShoreSprayHalfView();
            shared.Initialize(source, owner.GetWorld3D());
        }
        var emitter = new ShoreSprayEmitter(owner, material, shared, stage, coast);
        shared._emitters.Add(emitter);
        return emitter;
    }

    private void Initialize(Viewport source, World3D world)
    {
        _source = source;
        Name = "ShoreSprayHalf";
        TransparentBg = true;
        UseHdr2D = true;
        OwnWorld3D = false;
        World3D = world;
        Msaa3D = Msaa.Disabled;
        UseTaa = false;
        ScreenSpaceAA = ScreenSpaceAAEnum.Disabled;
        UseDebanding = false;
        DebugDraw = DebugDrawEnum.InternalBuffer;
        RenderTargetUpdateMode = UpdateMode.Disabled;
        _handoff.Destination = _resolve;
        _capture = new Camera3D { CullMask = ShoreSprayViewLayers.CaptureMask,
            PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off,
            Compositor = new Compositor { CompositorEffects = [_handoff] } };
        AddChild(_capture);
        source.AddChild(this);
        var tree = source.GetTree();
        _layers = new ShoreSprayViewLayers(tree);
        _activeViews = ActiveViews.GetOrCreateValue(tree);
    }

    internal void Refresh()
    {
        if (_layers == null) return;
        SetUpdating(_emitters.Exists(emitter => emitter.Enabled));
        Sync();
    }

    private void SetUpdating(bool enabled)
    {
        if (enabled == _updating) return;
        if (enabled)
        {
            _activeViews.Add(this);
            RenderingServer.FramePreDraw += Sync;
        }
        else
        {
            RenderingServer.FramePreDraw -= Sync;
            _activeViews.Remove(this);
        }
        _updating = enabled;
    }

    internal void Unregister(ShoreSprayEmitter emitter)
    {
        _emitters.Remove(emitter);
        if (_layers == null) return;
        Refresh();
        if (_emitters.Count == 0) QueueFree();
    }

    private void Sync()
    {
        var eye = _source.GetCamera3D();
        bool useCapture = TryPlanCapture(eye, out var visible);
        _resolve.Mist = UpdateEmitters(eye, useCapture, out bool nativeMist);
        if (!useCapture)
        {
            if (_observer != null) Deactivate();
            return;
        }
        if (eye != _observer || eye.Compositor != _installed) Attach(eye);
        _layers.Apply(eye, _capture, visible, nativeMist);
        ConfigureCapture(eye);
        RenderTargetUpdateMode = UpdateMode.Always;
    }

    private bool TryPlanCapture(Camera3D eye, out ShoreSprayViewLayers.VisibleSources visible)
    {
        visible = default;
        if (eye == null || !CanDrawAir()) return false;
        // Each source has one private layer pair per world. Use native layers if the routes cannot share it.
        foreach (var emitter in _emitters)
            if (!visible.TryInclude(emitter.Source, emitter.PublicLayersFor(eye))) return false;
        if (visible.IsEmpty) return false;
        var world = eye.GetWorld3D();
        foreach (var other in _activeViews)
            if (other != this && other.HasVisibleEmitters(world)) return false;
        return true;
    }

    private bool HasVisibleEmitters(World3D world)
    {
        if (!CanDrawAir()) return false;
        var observer = _source.GetCamera3D();
        if (observer == null || observer.GetWorld3D() != world) return false;
        foreach (var emitter in _emitters)
            if (emitter.PublicLayersFor(observer) != 0) return true;
        return false;
    }

    private bool CanDrawAir() => !_source.Disable3D && !CoastalSubmersion.CoversAirView(_source);

    private CoastalMistVolume.Capture UpdateEmitters(Camera3D eye, bool useCapture, out bool nativeMist)
    {
        nativeMist = false;
        CoastalMistVolume.Capture nearestMist = null;
        foreach (var emitter in _emitters)
        {
            if (!emitter.Sync(eye, useCapture)) continue;
            nativeMist |= emitter.DrawsNativeMist;
            var field = emitter.MistFor(eye);
            if (field != null && (nearestMist == null || field.DistanceSquared < nearestMist.DistanceSquared)) nearestMist = field;
        }
        return nearestMist;
    }

    private void ConfigureCapture(Camera3D eye)
    {
        // Godot truncates the scaled scene dimensions before allocating the 3D buffers.
        var pixels = (Vector2I)(_source.GetTexture().GetSize() * _source.Scaling3DScale);
        var target = ((pixels + Vector2I.One) / Divisor).Max(Vector2I.One * Divisor);
        if (Size != target) Size = target;
        if (World3D != eye.GetWorld3D()) World3D = eye.GetWorld3D();
        var previousPose = _capture.GlobalTransform;
        WaterlineView.AlignProjection(_capture, eye, eye.Far);
        // The current capture must match the receiver even when the pose changes during FramePreDraw.
        if (_capture.GlobalTransform != previousPose) _capture.ForceUpdateTransform();
        _exposure.Apply(eye, _capture);
        // The receiving scene already integrates the volumetric fog field; the spray keeps distance fog.
        var air = _lighting.GetFor(eye, includeVolumeFog: false) ?? _unlit;
        air.BackgroundMode = Godot.Environment.BGMode.Color;
        air.BackgroundColor = Colors.Black;
        if (_capture.Environment != air) _capture.Environment = air;
    }

    private void Attach(Camera3D eye)
    {
        Detach();
        _resolve.ResetSource();
        _observer = eye;
        _original = eye.Compositor;
        var inherited = _original ?? _source.GetTree().Root.FindChildren("*", "WorldEnvironment", true, false)
            .OfType<WorldEnvironment>().FirstOrDefault(w => w.GetViewport().FindWorld3D() == eye.GetWorld3D()
                && w.Compositor != null)?.Compositor;
        Godot.Collections.Array<CompositorEffect> effects = [_resolve];
        if (inherited != null) effects.AddRange(inherited.CompositorEffects);
        _installed = new Compositor { CompositorEffects = effects };
        _resolve.Target = RenderingServer.ViewportGetRenderTarget(eye.GetViewport().GetViewportRid());
        eye.Compositor = _installed;
    }

    private void Detach()
    {
        if (GodotObject.IsInstanceValid(_observer) && _observer.Compositor == _installed) _observer.Compositor = _original;
        _original = _installed = null;
        _observer = null;
    }

    private void Deactivate()
    {
        Detach();
        _layers.Restore();
        RenderTargetUpdateMode = UpdateMode.Disabled;
        _resolve.ReleaseCaptureOnRenderThread();
    }

    public override void _ExitTree()
    {
        SetUpdating(false);
        Detach();
        _layers?.Dispose();
        _layers = null;
        _resolve.ReleaseOnRenderThread();
    }
}
