using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class VoyageStructureReflection : Node
{
    internal const string CaptureShaderPath = "res://world/voyage/obstacles/surface/voyage_structure_reflection_capture.gdshader";
    private const float MinimumEyeHeight = 0.08f;
    private const float MaximumEyePoseLagMeters = 32f;
    private const float FadeInSeconds = 0.16f;
    private const float CropSlopePadding = 0.025f;
    private const float FarPlane = 1_600f;
    internal const ulong OffscreenRetentionMillis = 300;
    private static readonly Vector2I CaptureSize = new(320, 180);
    private static readonly Vector2I IdleSize = new(2, 2);
    private static readonly StringName View = "voyage_structure_reflection_view", Strength = "voyage_structure_reflection_strength",
        Projection = "voyage_structure_reflection_projection", EyeAndReach = "voyage_structure_reflection_eye_reach";
    private static readonly StringName SeaLevel = "sea_level", SkyFill = "sea_sky_fill",
        ToSun = "sea_scatter_to_sun", Sunlight = "sea_scatter_irradiance", Fog = "fog_tint_density";
    private static Shader _captureShader;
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
    private bool _captureDirty;
    private ulong? _idleSince;
    private (Transform3D Pose, Rect2 Region)? _framing;
    private (Godot.Projection Projection, Vector4 EyeAndReach)? _publishedReceiver;
    private Godot.Projection _captureProjection;
    private CaptureLighting? _lighting;
    private float? _strength;

    private readonly record struct CaptureLighting(float Tide, Vector3? Sky, Vector3? Sun, Vector4? Irradiance, Vector4 Fog);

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
        ulong now = Time.GetTicksMsec();
        if (!_canRender || visuals.Count == 0 || !CanReflect(observer, seaLevel, out var eye))
        {
            _visible.Clear();
            ++_presentation;
            ForgetMissingSources(now);
            SuspendCapture(now);
            return;
        }
        var frame = VoyageStructureReflectionFrame.FromObserver(observer, eye, seaLevel);
        var bounds = SelectSources(observer, visuals, frame, now, out float weight, out float reach);
        if (_visible.Count == 0)
        {
            SuspendCapture(now);
            return;
        }
        if (_view == null) CreateCapture();
        _idleSince = null;
        Draw(observer, water, frame, bounds, reach, now);
        _arrival = delta == 0f ? 1f : Mathf.MoveToward(_arrival, 1f, delta / FadeInSeconds);
        float strength = _arrival * weight;
        if (_strength == strength) return;
        water.SetShaderParameter(Strength, strength);
        _strength = strength;
    }

    internal void Clear(ShaderMaterial water)
    {
        ArgumentNullException.ThrowIfNull(water);
        ReleaseSources();
        SuspendCapture(Time.GetTicksMsec());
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

    private Rect2 SelectSources(Camera3D observer, IReadOnlyList<Node3D> visuals, VoyageStructureReflectionFrame frame, ulong now,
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
            source.LastSeenMillis = now;
            if (!source.TryFit(visual.GlobalTransform, frame, out var region, out float amount, out float range))
            {
                _captureDirty |= source.Suspend(now);
                continue;
            }
            bounds = _visible.Count == 0 ? region : bounds.Merge(region);
            _visible.Add(source);
            weight = Mathf.Max(weight, amount);
            reach = Mathf.Max(reach, range);
        }
        ForgetMissingSources(now);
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

    private void ForgetMissingSources(ulong now)
    {
        _retired.Clear();
        foreach (var (visual, source) in _sources)
        {
            if (source.SeenAt == _presentation) continue;
            if (IsInstanceValid(visual) && visual.IsInsideTree() && !visual.IsQueuedForDeletion() &&
                now - source.LastSeenMillis < OffscreenRetentionMillis)
                _captureDirty |= source.Suspend(now);
            else _retired.Add(visual);
        }
        foreach (var visual in _retired)
        {
            _captureDirty |= _sources[visual].Release();
            _sources.Remove(visual);
        }
        _retired.Clear();
    }

    private void CreateCapture()
    {
        _capture = CreateCaptureMaterial();
        _view = CreateCaptureViewport(out _mirror);
        AddChild(_view);
    }

    internal static ShaderMaterial CreateCaptureMaterial() => new()
    {
        Shader = _captureShader ??= GD.Load<Shader>(CaptureShaderPath)
            ?? throw new InvalidOperationException($"Missing {CaptureShaderPath}.")
    };

    internal static SubViewport DrawWarmup(Node host, MeshInstance3D sample)
    {
        var view = CreateCaptureViewport(out var mirror);
        sample.MaterialOverride = CreateCaptureMaterial();
        view.AddChild(sample);
        host.AddChild(view);
        mirror.Position = new Vector3(1.6f, -0.8f, 1.6f);
        mirror.LookAt(Vector3.Up * 0.45f);
        mirror.SetFrustum(0.12f, Vector2.Zero, VoyageStructureReflectionFrame.NearPlane, FarPlane);
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        return view;
    }

    private static SubViewport CreateCaptureViewport(out Camera3D mirror)
    {
        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black,
            TonemapMode = Godot.Environment.ToneMapper.Linear,
        };
        var view = new SubViewport
        {
            Name = "StructureReflectionView", World3D = new World3D { Environment = environment }, Size = CaptureSize,
            UseHdr2D = true, TransparentBg = true, GuiDisableInput = true, PositionalShadowAtlasSize = 0,
            UseDebanding = false, Msaa3D = Viewport.Msaa.Disabled, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };
        mirror = new Camera3D
        {
            PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off,
            KeepAspect = Camera3D.KeepAspectEnum.Height
        };
        view.AddChild(mirror);
        return view;
    }

    private void Draw(Camera3D observer, ShaderMaterial water, VoyageStructureReflectionFrame frame, Rect2 bounds, float reach, ulong now)
    {
        FrameCapture(frame, bounds);
        Rid world = _view.World3D.Scenario;
        Rid material = _capture.GetRid();
        foreach (var source in _visible) _captureDirty |= source.Present(world, material, frame, now);
        _captureDirty |= SyncLighting(observer, water, frame.Tide);
        BindReceiver(observer, water);
        var eye = frame.MirrorPose.Origin;
        PublishReceiver(water, new(eye.X, eye.Y, eye.Z, reach));
        if (!_captureDirty) return;
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _captureDirty = false;
    }

    private void FrameCapture(VoyageStructureReflectionFrame frame, Rect2 bounds)
    {
        if (_view.Size != CaptureSize)
        {
            _view.Size = CaptureSize;
            _framing = null;
        }
        var region = bounds.Grow(CropSlopePadding);
        if (_framing == (frame.MirrorPose, region)) return;
        if (_framing?.Pose != frame.MirrorPose) _mirror.GlobalTransform = frame.MirrorPose;
        if (_framing?.Region != region)
        {
            var aspect = (float)CaptureSize.X / CaptureSize.Y;
            float height = Mathf.Max(region.Size.Y, region.Size.X / aspect);
            _mirror.SetFrustum(height * VoyageStructureReflectionFrame.NearPlane,
                region.GetCenter() * VoyageStructureReflectionFrame.NearPlane, VoyageStructureReflectionFrame.NearPlane, FarPlane);
        }
        _framing = (frame.MirrorPose, region);
        _captureProjection = _mirror.GetCameraProjection() * new Godot.Projection(frame.ToMirror);
        _captureDirty = true;
    }

    private void PublishReceiver(ShaderMaterial water, Vector4 eyeAndReach)
    {
        if (_publishedReceiver?.Projection != _captureProjection) water.SetShaderParameter(Projection, _captureProjection);
        if (_publishedReceiver?.EyeAndReach != eyeAndReach) water.SetShaderParameter(EyeAndReach, eyeAndReach);
        _publishedReceiver = (_captureProjection, eyeAndReach);
    }

    private bool SyncLighting(Camera3D observer, ShaderMaterial water, float tide)
    {
        var sky = water.GetShaderParameter(SkyFill);
        var sun = water.GetShaderParameter(ToSun);
        var irradiance = water.GetShaderParameter(Sunlight);
        var next = new CaptureLighting(tide, AsVec3(sky), AsVec3(sun),
            irradiance.VariantType == Variant.Type.Nil ? null : irradiance.AsVector4(), ReadFog(observer));
        if (_lighting == next) return false;
        if (_lighting == null || _lighting.Value.Tide != next.Tide) _capture.SetShaderParameter(SeaLevel, next.Tide);
        if (_lighting == null || _lighting.Value.Sky != next.Sky) _capture.SetShaderParameter(SkyFill, sky);
        if (_lighting == null || _lighting.Value.Sun != next.Sun) _capture.SetShaderParameter(ToSun, sun);
        if (_lighting == null || _lighting.Value.Irradiance != next.Irradiance) _capture.SetShaderParameter(Sunlight, irradiance);
        if (_lighting == null || _lighting.Value.Fog != next.Fog) _capture.SetShaderParameter(Fog, next.Fog);
        _lighting = next;
        return true;
    }

    private static Vector3? AsVec3(Variant value) => value.VariantType == Variant.Type.Nil ? null : value.AsVector3();

    private static Vector4 ReadFog(Camera3D observer)
    {
        var world = observer.GetWorld3D();
        var environment = observer.Environment ?? world.Environment ?? world.FallbackEnvironment;
        if (environment is not { FogEnabled: true }) return Vector4.Zero;
        var fog = environment.FogLightColor.SrgbToLinear() * environment.FogLightEnergy;
        return new(fog.R, fog.G, fog.B, environment.FogDensity);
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

    private void SuspendCapture(ulong now)
    {
        if (_view == null) return;
        if (_idleSince == null)
        {
            _idleSince = now;
            _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            _arrival = 0f;
            UnbindReceiver();
        }
        if (now - _idleSince.Value >= OffscreenRetentionMillis && _view.Size != IdleSize) _view.Size = IdleSize;
    }

    private void ReleaseSources()
    {
        foreach (var source in _sources.Values) _captureDirty |= source.Release();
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
        _strength = null;
        _publishedReceiver = null;
    }
}
