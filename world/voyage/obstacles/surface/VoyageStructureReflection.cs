using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class VoyageStructureReflection : Node
{
    private const string CaptureShaderPath = "res://world/voyage/obstacles/surface/voyage_structure_reflection_capture.gdshader";
    private const float MinimumEyeHeight = 0.08f;
    private const float MaximumEyePoseLagMeters = 32f;
    private const float FadeInSeconds = 0.16f;
    private const float CropSlopePadding = 0.025f;
    private const float FarPlane = 1_600f;
    private static readonly Vector2I CaptureSize = new(320, 180);
    private static readonly Vector2I IdleSize = new(2, 2);
    private static readonly StringName View = "voyage_structure_reflection_view", Strength = "voyage_structure_reflection_strength",
        Projection = "voyage_structure_reflection_projection", EyeAndReach = "voyage_structure_reflection_eye_reach";
    private static readonly StringName SeaLevel = "sea_level", SkyFill = "sea_sky_fill",
        ToSun = "sea_scatter_to_sun", Sunlight = "sea_scatter_irradiance", Fog = "fog_tint_density";
    private readonly Dictionary<Node3D, VoyageStructureReflectionSource> _sources = [];
    private readonly List<Node3D> _retired = [];
    private readonly List<VoyageStructureReflectionSource> _visible = [];
    private SubViewport _view;
    private Camera3D _mirror;
    private ShaderMaterial _capture, _receiver;
    private Rid _destination;
    private ulong _presentation;
    private float _arrival;
    private bool _canRender;

    public override void _Ready() => _canRender = DisplayServer.GetName() != "headless" && RenderingServer.GetRenderingDevice() != null;

    public override void _ExitTree()
    {
        ReleaseSources();
        UnbindReceiver();
    }

    internal void Present(Camera3D observer, ShaderMaterial water, float seaLevel, IReadOnlyList<Node3D> visuals, float delta)
    {
        ArgumentNullException.ThrowIfNull(water);
        ArgumentNullException.ThrowIfNull(visuals);
        if (!float.IsFinite(seaLevel)) throw new ArgumentOutOfRangeException(nameof(seaLevel));
        if (!float.IsFinite(delta) || delta < 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!_canRender || visuals.Count == 0 || !CanReflect(observer, seaLevel, out var eye))
        {
            Clear(water);
            return;
        }
        var frame = VoyageStructureReflectionFrame.FromObserver(observer, eye, seaLevel);
        var bounds = SelectSources(observer, visuals, frame, out float weight, out float reach);
        if (_visible.Count == 0)
        {
            SuspendCapture();
            return;
        }
        if (_view == null) CreateCapture();
        Draw(observer, water, frame, bounds, reach);
        _arrival = delta == 0f ? 1f : Mathf.MoveToward(_arrival, 1f, delta / FadeInSeconds);
        water.SetShaderParameter(Strength, _arrival * weight);
    }

    internal void Clear(ShaderMaterial water)
    {
        ArgumentNullException.ThrowIfNull(water);
        ReleaseSources();
        SuspendCapture();
    }

    private static bool CanReflect(Camera3D observer, float seaLevel, out Transform3D eye)
    {
        eye = default;
        if (!IsInstanceValid(observer) || !observer.IsInsideTree() || observer.Projection == Camera3D.ProjectionType.Orthogonal)
            return false;
        eye = observer.GetCameraTransform();
        // The render pose can still belong to the previous chart origin after a camera interpolation reset.
        var offset = eye.Basis.X * observer.HOffset + eye.Basis.Y * observer.VOffset;
        float lagSquared = (eye.Origin - offset).DistanceSquaredTo(observer.GlobalPosition);
        return lagSquared < MaximumEyePoseLagMeters * MaximumEyePoseLagMeters && eye.Origin.Y > seaLevel + MinimumEyeHeight;
    }

    private Rect2 SelectSources(Camera3D observer, IReadOnlyList<Node3D> visuals, VoyageStructureReflectionFrame frame,
        out float weight, out float reach)
    {
        weight = reach = 0f;
        Rect2 bounds = default;
        _visible.Clear();
        ++_presentation;
        var world = observer.GetWorld3D();
        for (int i = 0; i < visuals.Count; i++)
        {
            var visual = visuals[i];
            if (!IsCandidate(visual, world)) continue;
            var source = SourceFor(visual);
            if (source.SeenAt == _presentation) continue;
            source.SeenAt = _presentation;
            if (!source.TryFit(visual.GlobalTransform, frame, out var region, out float amount, out float range))
            {
                source.Release();
                continue;
            }
            bounds = _visible.Count == 0 ? region : bounds.Merge(region);
            _visible.Add(source);
            weight = Mathf.Max(weight, amount);
            reach = Mathf.Max(reach, range);
        }
        ForgetMissingSources();
        return bounds;
    }

    private static bool IsCandidate(Node3D visual, World3D world) =>
        IsInstanceValid(visual) && visual.IsInsideTree() && !visual.IsQueuedForDeletion() &&
        visual.IsVisibleInTree() && visual.GetWorld3D() == world;

    private VoyageStructureReflectionSource SourceFor(Node3D visual)
    {
        if (_sources.TryGetValue(visual, out var source)) return source;
        source = new(visual);
        _sources.Add(visual, source);
        return source;
    }

    private void ForgetMissingSources()
    {
        _retired.Clear();
        foreach (var (visual, source) in _sources)
            if (source.SeenAt != _presentation) _retired.Add(visual);
        foreach (var visual in _retired)
        {
            _sources[visual].Release();
            _sources.Remove(visual);
        }
        _retired.Clear();
    }

    private void CreateCapture()
    {
        var shader = GD.Load<Shader>(CaptureShaderPath) ?? throw new InvalidOperationException($"Missing {CaptureShaderPath}.");
        _capture = new ShaderMaterial { Shader = shader };
        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black,
            TonemapMode = Godot.Environment.ToneMapper.Linear,
        };
        _view = new SubViewport
        {
            Name = "StructureReflectionView", World3D = new World3D { Environment = environment }, Size = CaptureSize,
            UseHdr2D = true, TransparentBg = true, GuiDisableInput = true, PositionalShadowAtlasSize = 0,
            UseDebanding = false, Msaa3D = Viewport.Msaa.Disabled, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };
        _mirror = new Camera3D
        {
            PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off,
            KeepAspect = Camera3D.KeepAspectEnum.Height
        };
        _view.AddChild(_mirror);
        AddChild(_view);
    }

    private void Draw(Camera3D observer, ShaderMaterial water, VoyageStructureReflectionFrame frame, Rect2 bounds, float reach)
    {
        _view.Size = CaptureSize;
        var region = bounds.Grow(CropSlopePadding);
        var aspect = (float)CaptureSize.X / CaptureSize.Y;
        float height = Mathf.Max(region.Size.Y, region.Size.X / aspect);
        _mirror.GlobalTransform = frame.MirrorPose;
        _mirror.SetFrustum(height * VoyageStructureReflectionFrame.NearPlane,
            region.GetCenter() * VoyageStructureReflectionFrame.NearPlane, VoyageStructureReflectionFrame.NearPlane, FarPlane);
        Rid world = _view.World3D.Scenario;
        Rid material = _capture.GetRid();
        foreach (var source in _visible) source.Present(world, material, frame);
        SyncLighting(observer, water, frame.Tide);
        BindReceiver(observer, water);
        var eye = frame.MirrorPose.Origin;
        var projection = _mirror.GetCameraProjection() * new Projection(frame.ToMirror);
        water.SetShaderParameter(Projection, projection);
        water.SetShaderParameter(EyeAndReach, new Vector4(eye.X, eye.Y, eye.Z, reach));
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    private void SyncLighting(Camera3D observer, ShaderMaterial water, float seaLevel)
    {
        _capture.SetShaderParameter(SeaLevel, seaLevel);
        _capture.SetShaderParameter(SkyFill, water.GetShaderParameter(SkyFill));
        _capture.SetShaderParameter(ToSun, water.GetShaderParameter(ToSun));
        _capture.SetShaderParameter(Sunlight, water.GetShaderParameter(Sunlight));
        var world = observer.GetWorld3D();
        var environment = observer.Environment ?? world.Environment ?? world.FallbackEnvironment;
        if (environment is not { FogEnabled: true })
        {
            _capture.SetShaderParameter(Fog, Vector4.Zero);
            return;
        }
        var fog = environment.FogLightColor.SrgbToLinear() * environment.FogLightEnergy;
        _capture.SetShaderParameter(Fog, new Vector4(fog.R, fog.G, fog.B, environment.FogDensity));
    }

    private void BindReceiver(Camera3D observer, ShaderMaterial water)
    {
        if (_receiver != water)
        {
            UnbindReceiver();
            _receiver = water;
            water.SetShaderParameter(View, _view.GetTexture());
        }
        Rid destination = observer.GetViewport().GetViewportRid();
        if (destination == _destination) return;
        RenderingServer.ViewportSetParentViewport(_view.GetViewportRid(), destination);
        _destination = destination;
    }

    private void SuspendCapture()
    {
        if (_view == null || _view.Size == IdleSize) return;
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        _view.Size = IdleSize;
        _arrival = 0f;
        UnbindReceiver();
    }

    private void ReleaseSources()
    {
        foreach (var source in _sources.Values) source.Release();
        _sources.Clear();
        _visible.Clear();
    }

    private void UnbindReceiver()
    {
        if (IsInstanceValid(_receiver))
        {
            _receiver.SetShaderParameter(Strength, 0f);
            _receiver.SetShaderParameter(View, default(Variant));
        }
        _receiver = null;
    }
}
