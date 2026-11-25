using Godot;
using System;
using System.Linq;

internal sealed class ShoreSprayHalfView : IDisposable
{
    private const int Divisor = 2;
    private readonly Surf _owner;
    private readonly CoastalSprayDraw _draw;
    private readonly MultiMeshInstance3D _sheets;
    private readonly Camera3D _capture;
    private readonly ShoreSprayViewLayers _layers;
    private readonly CaptureLighting _lighting = new();
    private readonly ShoreSprayExposure _exposure = new();
    private readonly Godot.Environment _unlit = new() { BackgroundMode = Godot.Environment.BGMode.Color };
    private readonly ShoreSprayResolveEffect _resolve = new();
    private readonly ShoreSprayCaptureEffect _handoff = new();
    private Camera3D _observer;
    private Compositor _original, _installed;
    private bool _enabled;
    internal SubViewport Viewport { get; }

    internal ShoreSprayHalfView(Surf owner, CoastalSprayDraw draw)
    {
        _owner = owner;
        _draw = draw;
        Viewport = new SubViewport { Name = "ShoreSprayHalf", TransparentBg = true, UseHdr2D = true,
            OwnWorld3D = false, World3D = owner.GetWorld3D(), Msaa3D = Godot.Viewport.Msaa.Disabled,
            UseTaa = false, ScreenSpaceAA = Godot.Viewport.ScreenSpaceAAEnum.Disabled,
            UseDebanding = false, DebugDraw = Godot.Viewport.DebugDrawEnum.InternalBuffer,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        _owner.AddChild(Viewport);
        _handoff.Destination = _resolve;
        _capture = new Camera3D { CullMask = ShoreSprayViewLayers.Capture, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
            Compositor = new Compositor { CompositorEffects = [_handoff] } };
        Viewport.AddChild(_capture);
        _sheets = new MultiMeshInstance3D { Name = "HalfSpraySheets", Visible = false,
            Layers = ShoreSprayViewLayers.Capture, MaterialOverride = draw.BindOffscreen(),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = owner.CustomAabb };
        _owner.AddChild(_sheets);
        _layers = new ShoreSprayViewLayers(owner);
    }

    internal void SetEnabled(bool enabled)
    {
        if (_enabled == enabled) return;
        _enabled = enabled;
        if (enabled)
        {
            _draw.CopyOffscreenInputs();
            RenderingServer.FramePreDraw += Sync;
            Sync();
        }
        else
        {
            RenderingServer.FramePreDraw -= Sync;
            Deactivate();
        }
    }

    private void Sync()
    {
        var source = _owner.GetViewport();
        var eye = source.GetCamera3D();
        if (eye == null || !_owner.IsVisibleInTree() || source.Disable3D || (eye.CullMask & _owner.Layers) == 0)
        {
            if (_observer != null) Deactivate();
            return;
        }
        if (eye != _observer || eye.Compositor != _installed) Attach(eye);
        _layers.Apply(eye, _capture);
        if (_sheets.Multimesh != _owner.Multimesh) _sheets.Multimesh = _owner.Multimesh;
        _sheets.Visible = true;
        ConfigureCapture(eye);
        Viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
    }

    private void ConfigureCapture(Camera3D eye)
    {
        var source = eye.GetViewport();
        // Godot truncates the scaled scene dimensions before allocating the 3D buffers.
        var pixels = (Vector2I)(source.GetTexture().GetSize() * source.Scaling3DScale);
        var target = ((pixels + Vector2I.One) / Divisor).Max(Vector2I.One * Divisor);
        if (Viewport.Size != target) Viewport.Size = target;
        if (Viewport.World3D != eye.GetWorld3D()) Viewport.World3D = eye.GetWorld3D();
        WaterlineView.AlignProjection(_capture, eye, eye.Far);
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
        _observer = eye;
        _original = eye.Compositor;
        var inherited = _original ?? _owner.GetTree().Root.FindChildren("*", "WorldEnvironment", true, false)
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
        _resolve.ResetSource();
    }

    private void Deactivate()
    {
        Detach();
        _layers.Restore();
        _sheets.Visible = false;
        Viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
    }

    public void Dispose()
    {
        SetEnabled(false);
        _layers.Dispose();
        _resolve.ReleaseOnRenderThread();
        // A detached Surf can be rebound in the same frame, before the deletion queue drains.
        _owner.RemoveChild(_sheets);
        _owner.RemoveChild(Viewport);
        _sheets.QueueFree();
        Viewport.QueueFree();
    }
}
