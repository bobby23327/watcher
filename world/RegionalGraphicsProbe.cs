using Godot;
using System;
using System.Collections.Generic;
using Environment = Godot.Environment;

internal sealed class RegionalGraphicsProbe
{
    private const int ProbePixels = 48;
    private const int PositionalShadowPixels = 128;
    private const float CameraNear = 0.05f;
    private const float FramingMargin = 0.2f;
    private const float SoftShadowRadius = 0.53f;
    private const float SpotAngle = 55f;
    private static readonly Vector3 ViewDirection = new Vector3(1f, 0.7f, 1f).Normalized();
    private static readonly Vector3 SunRotation = new(-55f, 35f, 0f);

    private readonly Camera3D _camera;
    private readonly DirectionalLight3D _sun;
    private readonly List<OmniLight3D> _omni = [];
    private readonly List<Rid> _volumes = [];
    private readonly SpotLight3D _spot;
    private Node3D _batch;

    internal SubViewport View { get; }

    internal RegionalGraphicsProbe(Viewport root, RegionalGraphicsSources sources, Camera3D observer = null)
    {
        View = new SubViewport
        {
            Name = "RegionalGraphicsWarmup", Size = new(ProbePixels, ProbePixels), OwnWorld3D = true,
            GuiDisableInput = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            Msaa3D = root.Msaa3D, UseHdr2D = root.UseHdr2D, MeshLodThreshold = 0f,
            PositionalShadowAtlas16Bits = root.PositionalShadowAtlas16Bits,
            PositionalShadowAtlasSize = sources.SpotShadows || sources.OmniShadows.Count > 0 ? PositionalShadowPixels : 0
        };
        _camera = CreateCamera(root, observer ?? root.GetCamera3D());
        View.AddChild(_camera);
        _sun = CreateSun();
        View.AddChild(_sun);
        foreach (var mode in sources.OmniShadows) AddOmni(mode);
        if (sources.SpotShadows)
        {
            _spot = new SpotLight3D { SpotAngle = SpotAngle, ShadowEnabled = true };
            View.AddChild(_spot);
        }
    }

    private static Camera3D CreateCamera(Viewport root, Camera3D active)
    {
        var world = root.FindWorld3D();
        var environment = active?.Environment ?? world.Environment ?? world.FallbackEnvironment;
        var attachments = new CompositorEffect
        {
            NeedsNormalRoughness = environment?.SsaoEnabled == true || environment?.SsilEnabled == true || environment?.SsrEnabled == true,
            NeedsSeparateSpecular = environment?.SsrEnabled == true,
            NeedsMotionVectors = root.UseTaa || root.Scaling3DMode is Viewport.Scaling3DModeEnum.Fsr2 or Viewport.Scaling3DModeEnum.MetalfxTemporal
        };
        RequireCompositorAttachments(active?.Compositor, attachments);
        return new Camera3D
        {
            Current = true, Environment = new Environment(),
            Compositor = new Compositor { CompositorEffects = [attachments] }
        };
    }

    private static void RequireCompositorAttachments(Compositor source, CompositorEffect attachments)
    {
        if (source == null) return;
        foreach (var effect in source.CompositorEffects)
        {
            if (effect?.Enabled != true) continue;
            attachments.NeedsNormalRoughness |= effect.NeedsNormalRoughness;
            attachments.NeedsSeparateSpecular |= effect.NeedsSeparateSpecular;
            attachments.NeedsMotionVectors |= effect.NeedsMotionVectors;
        }
    }

    private static DirectionalLight3D CreateSun() => new()
    {
        DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
        RotationDegrees = SunRotation, LightAngularDistance = SoftShadowRadius,
        ShadowEnabled = true, Visible = false
    };

    private void AddOmni(OmniLight3D.ShadowMode mode)
    {
        var light = new OmniLight3D { OmniShadowMode = mode, ShadowEnabled = true };
        _omni.Add(light);
        View.AddChild(light);
    }

    internal void ClearMeshes()
    {
        if (_batch == null) return;
        View.RemoveChild(_batch);
        _batch.QueueFree();
        _batch = null;
        if (_camera.Environment.VolumetricFogEnabled) _camera.Environment.VolumetricFogEnabled = false;
    }

    internal Node3D Meshes => _batch;

    internal void AddMesh(RegionalGraphicsSources.MeshSource source, int start, int count) =>
        AddGeometry(source.CreateProbe(start, count));

    internal void AddGeometry(Node3D sample)
    {
        if (_batch == null)
        {
            _batch = new Node3D { Name = "Meshes" };
            View.AddChild(_batch);
        }
        _batch.AddChild(sample);
    }

    internal void DrawFog(FogVolume volume)
    {
        _camera.Environment.VolumetricFogEnabled = true;
        AddGeometry(volume);
        View.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    internal void AddVolume(RegionalGraphicsSources.Volume source)
    {
        // A VoxelGI node rewrites the baked exposure on the shared data when assigned.
        var instance = RenderingServer.InstanceCreate2(source.Data.GetRid(), View.FindWorld3D().Scenario);
        if (!instance.IsValid) throw new InvalidOperationException("Cannot create the staged VoxelGI render instance.");
        _volumes.Add(instance);
        RenderingServer.InstanceSetLayerMask(instance, source.Layers);
        RenderingServer.InstanceSetTransform(instance, source.Pose);
    }

    internal void ReleaseVolumes()
    {
        foreach (var instance in _volumes) RenderingServer.FreeRid(instance);
        _volumes.Clear();
    }

    internal void Frame(Aabb bounds, bool drawShadows)
    {
        float radius = bounds.Size.Length() * 0.5f + FramingMargin;
        var center = bounds.GetCenter();
        var eye = center + ViewDirection * (2f * radius);
        _camera.SetOrthogonal(2f * radius, CameraNear, 3f * radius + CameraNear);
        _camera.Position = eye;
        _camera.LookAt(center);
        _sun.Visible = drawShadows;
        _sun.DirectionalShadowMaxDistance = _camera.Far;
        FramePositionalLights(drawShadows, eye, center, _camera.Far);
    }

    private void FramePositionalLights(bool visible, Vector3 eye, Vector3 center, float range)
    {
        foreach (var light in _omni)
        {
            light.Visible = visible;
            light.Position = eye;
            light.OmniRange = range;
        }
        if (_spot == null) return;
        _spot.Visible = visible;
        _spot.Position = eye;
        _spot.LookAt(center);
        _spot.SpotRange = range;
    }
}
