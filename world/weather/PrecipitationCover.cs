using Godot;
using System;
using System.Collections.Generic;

internal sealed class PrecipitationCover : IDisposable
{
    private const float Span = 64, Near = 0.1f, Far = 144, RefreshDistance = 2;
    private static readonly Aabb Volume = new(new(-Span / 2, -Span / 2, -Far), new(Span, Span, Far - Near));
    private static readonly float RefreshCosine = Mathf.Cos(Mathf.DegToRad(4));
    internal static readonly StringName DepthUniform = "precipitation_depth";
    internal static readonly StringName CaptureUniform = "rain_capture";
    private static readonly StringName ViewUniform = "rain_view";
    private static readonly Vector3 Capture = new(1f / Span, Far, 1f / (Far - Near));
    private readonly SubViewport _viewport, _movingView;
    private readonly Camera3D _camera, _movingCamera;
    private readonly RainDepthLayers _scene;
    private readonly PrecipitationDepthEffect _depth = new(), _movingDepth = new();
    private readonly HashSet<ShaderMaterial> _receivers;
    private Vector3? _center;
    private Vector3 _direction;
    private Transform3D _rainView;
    private bool _hadMoving;
    internal int StaticCaptureRequests { get; private set; }
    internal int MovingCaptureRequests { get; private set; }

    internal PrecipitationCover(Node3D owner, HashSet<ShaderMaterial> receivers, Shader[] transparentShaders, Node3D[] movingRoots)
    {
        _receivers = receivers;
        _depth.Initialize();
        _movingDepth.ShareMovingLayer(_depth);
        var world = owner.GetWorld3D();
        (_viewport, _camera) = MakeView(owner, world, "PrecipitationDepth", RainDepthLayers.StaticLayer, _depth);
        (_movingView, _movingCamera) = MakeView(owner, world, "PrecipitationMovingDepth", RainDepthLayers.MovingLayer, _movingDepth);
        _scene = new RainDepthLayers(owner, transparentShaders, movingRoots);
    }

    private static (SubViewport, Camera3D) MakeView(Node owner, World3D world, string name, uint layer, CompositorEffect effect)
    {
        var viewport = new SubViewport { Name = name, World3D = world, Size = Vector2I.One * PrecipitationDepthEffect.Side,
            GuiDisableInput = true, PositionalShadowAtlasSize = 0, DebugDraw = Viewport.DebugDrawEnum.Unshaded,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        var camera = new Camera3D { CullMask = layer, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
            Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color },
            Compositor = new Compositor { CompositorEffects = [effect] } };
        RenderingServer.ViewportSetDisable2D(viewport.GetViewportRid(), true);
        camera.SetOrthogonal(Span, Near, Far);
        viewport.AddChild(camera);
        owner.AddChild(viewport);
        return (viewport, camera);
    }

    internal void SetMovingRoofs(Node3D[] roofs) => _scene.SetMovingRoofs(roofs);

    internal void BindVoyageCoasts(VoyageStreaming coasts) => _scene.BindVoyageCoasts(coasts);

    internal void UnbindVoyageCoasts(VoyageStreaming coasts) => _scene.UnbindVoyageCoasts(coasts);

    internal void TrackVoyageObstacles(Node3D root) => _scene.TrackVoyageObstacles(root);

    internal void Refresh(Vector3 eye, Vector2 wind)
    {
        var direction = new Vector3(wind.X, -Weather.RainFallSpeed, wind.Y).Normalized();
        bool moved = _center is not { } center || eye.DistanceSquaredTo(center) >= RefreshDistance * RefreshDistance
            || direction.Dot(_direction) <= RefreshCosine;
        var changes = _scene.FlushChanges();
        if (moved) MoveCameras(eye, direction);
        if (changes.Stationary) _scene.SynchronizeStatic();
        if (moved || changes.Stationary)
        {
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            StaticCaptureRequests++;
        }
        if (moved || changes.Moving) RefreshMoving();
    }

    private void MoveCameras(Vector3 eye, Vector3 direction)
    {
        bool firstCapture = !_center.HasValue;
        _center = eye;
        _direction = direction;
        _camera.GlobalTransform = _movingCamera.GlobalTransform =
            new Transform3D(Basis.LookingAt(direction, Vector3.Back), eye - direction * (Far * 0.5f));
        _rainView = _camera.GlobalTransform.AffineInverse();
        foreach (var material in _receivers)
        {
            if (firstCapture) Publish(material);
            else material.SetShaderParameter(ViewUniform, _rainView);
        }
    }

    private void RefreshMoving()
    {
        bool visible = _scene.SynchronizeMoving(_rainView, Volume);
        // When the last leaf leaves the projection one empty capture clears its old silhouette.
        if (visible || _hadMoving)
        {
            _movingView.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            MovingCaptureRequests++;
        }
        _hadMoving = visible;
    }

    internal void Publish(ShaderMaterial receiver)
    {
        if (!_center.HasValue) return;
        receiver.SetShaderParameter(DepthUniform, _depth.Depth);
        receiver.SetShaderParameter(ViewUniform, _rainView);
        receiver.SetShaderParameter(CaptureUniform, Capture);
    }

    public void Dispose()
    {
        foreach (var material in _receivers)
        {
            material.SetShaderParameter(CaptureUniform, Vector3.Zero);
            material.SetShaderParameter(DepthUniform, default(Variant));
        }
        _viewport.RenderTargetUpdateMode = _movingView.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        _scene.Dispose();
        _movingView.QueueFree();
        _viewport.QueueFree();
        _depth.Release();
    }
}
