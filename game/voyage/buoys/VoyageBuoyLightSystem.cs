using Godot;
using System;
using System.Collections.Generic;

internal sealed class VoyageBuoyLightSystem
{
    private const int SpillPoolSize = 2;
    private const float SpillRangeMeters = 11f;
    private const float SpillActivationMeters = 95f;
    private const float SpillFadeStartMeters = 62f;
    private const float SpillPeakEnergy = 1.15f;
    private const float SpillVolumetricEnergy = 0.65f;
    private const float OpticUpdateRangeMeters = 260f;
    private const float HaloBoundsMarginMeters = 96f;

    private static readonly StringName AtmosphereSignal = "atmosphere_signal";
    private static readonly StringName OpticEnvironment = "optic_environment";

    private readonly struct LanternHardware(CylinderMesh post, CylinderMesh foot, CylinderMesh lens, CylinderMesh cap)
    {
        internal CylinderMesh Post { get; } = post;
        internal CylinderMesh Foot { get; } = foot;
        internal CylinderMesh Lens { get; } = lens;
        internal CylinderMesh Cap { get; } = cap;
    }

    private readonly List<VoyageBuoyLight> _lights = [];
    private readonly ShaderMaterial _signalMaterial;
    private readonly ShaderMaterial _opticMaterial;
    private readonly StandardMaterial3D _ironMaterial;
    private readonly LanternHardware _sparHardware;
    private readonly LanternHardware _drumHardware;
    private readonly MultiMesh _haloBatch;
    private readonly MultiMeshInstance3D _halos;
    private readonly OmniLight3D[] _spillPool;
    private readonly Node3D _owner;
    private Vector4 _publishedAtmosphere = new(-1f, -1f, -1f, -1f);
    private Vector4 _publishedOpticEnv = new(-1f, -1f, -1f, -1f);

    internal VoyageBuoyLightSystem(Node3D owner, VoyageBuoyAssets assets, int buoyCount)
    {
        _owner = owner;
        _signalMaterial = new ShaderMaterial
        {
            Shader = assets.Signal,
            // Draw after the transparent sea surface so wave crests and islands mask the signal via depth test.
            RenderPriority = 2
        };
        _opticMaterial = new ShaderMaterial { Shader = assets.Optic };
        _ironMaterial = new StandardMaterial3D { AlbedoColor = new("#45382c"), Metallic = 0.54f, Roughness = 0.79f };
        _sparHardware = CreateLanternHardware(0.085f, 0.092f);
        _drumHardware = CreateLanternHardware(0.53f, 0.12f);
        (_haloBatch, _halos) = CreateHaloBatch(owner, _signalMaterial, buoyCount);
        _spillPool = CreateSpillPool(owner);
    }

    private static (MultiMesh Batch, MultiMeshInstance3D Node) CreateHaloBatch(
        Node3D owner, ShaderMaterial material, int buoyCount)
    {
        var batch = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            UseCustomData = true,
            Mesh = new QuadMesh { Size = new(2f, 2f) },
            InstanceCount = Math.Max(1, buoyCount),
            VisibleInstanceCount = 0
        };
        var node = new MultiMeshInstance3D
        {
            Name = "SignalHalos",
            Multimesh = batch,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false
        };
        owner.AddChild(node);
        return (batch, node);
    }

    private static OmniLight3D[] CreateSpillPool(Node3D owner)
    {
        var pool = new OmniLight3D[SpillPoolSize];
        for (int index = 0; index < pool.Length; index++)
        {
            var spill = new OmniLight3D
            {
                Name = $"BuoySpill_{index}",
                Visible = false,
                OmniRange = SpillRangeMeters,
                OmniAttenuation = 1.85f,
                LightVolumetricFogEnergy = SpillVolumetricEnergy,
                ShadowEnabled = false
            };
            owner.AddChild(spill);
            pool[index] = spill;
        }
        return pool;
    }

    internal ShaderMaterial OpticMaterial => _opticMaterial;
    internal StandardMaterial3D IronMaterial => _ironMaterial;

    internal (CylinderMesh Post, CylinderMesh Foot, CylinderMesh Lens, CylinderMesh Cap) HardwareFor(bool onSpar)
    {
        var kit = onSpar ? _sparHardware : _drumHardware;
        return (kit.Post, kit.Foot, kit.Lens, kit.Cap);
    }

    internal void Register(VoyageBuoyLight light) => _lights.Add(light);

    internal void UpdateBounds(VoyageBuoyLayout layout)
    {
        if (layout.Placements.Length == 0) return;
        Vector2 first = layout.Placements[0].Anchor;
        var min = new Vector3(first.X, -8f, first.Y);
        var max = new Vector3(first.X, 16f, first.Y);
        foreach (var placement in layout.Placements)
        {
            min = min.Min(new Vector3(placement.Anchor.X, -8f, placement.Anchor.Y));
            max = max.Max(new Vector3(placement.Anchor.X, 16f, placement.Anchor.Y));
        }
        var bounds = new Aabb(min, max - min).Grow(HaloBoundsMarginMeters);
        _haloBatch.CustomAabb = bounds;
        _halos.CustomAabb = bounds;
    }

    internal void ResetInterpolation()
    {
        _haloBatch.ResetInstancesPhysicsInterpolation();
        foreach (var spill in _spillPool) spill.ResetPhysicsInterpolation();
    }

    internal void SetEnabled(bool enabled)
    {
        if (enabled) return;
        _haloBatch.VisibleInstanceCount = 0;
        _halos.Visible = false;
        foreach (var spill in _spillPool) spill.Visible = false;
    }

    internal void Present(double time, NavigationLightAtmosphere atmosphere, Vector3 cameraWorldPos)
    {
        int activeHalos = 0;
        bool updatedOptic = false;
        VoyageBuoyLight nearest0 = null, nearest1 = null;
        float distSq0 = SpillActivationMeters * SpillActivationMeters;
        float distSq1 = distSq0;
        const float opticRangeSq = OpticUpdateRangeMeters * OpticUpdateRangeMeters;

        foreach (var light in _lights)
        {
            float intensity = light.Evaluate(time);
            // Skip all engine interop for dark buoys whose optic has already settled to zero.
            if (intensity <= 0f && !light.NeedsOpticReset) continue;

            Vector3 worldPos = light.WorldPosition;
            float distSq = cameraWorldPos.DistanceSquaredTo(worldPos);
            bool inOpticRange = distSq <= opticRangeSq;
            light.SyncOptic(intensity, inOpticRange);
            if (inOpticRange && intensity > 0f) updatedOptic = true;
            if (intensity <= 0f || light.SignalHiddenForTest) continue;

            WriteHaloInstance(activeHalos++, light, _owner.ToLocal(worldPos), intensity);
            if (distSq < distSq1)
                TrackNearestSpill(light, distSq, ref nearest0, ref distSq0, ref nearest1, ref distSq1);
        }

        if (activeHalos > 0) PublishSignalAtmosphere(atmosphere);
        if (updatedOptic) PublishOpticAtmosphere(atmosphere);
        if (activeHalos > 0 || _halos.Visible)
        {
            _haloBatch.VisibleInstanceCount = activeHalos;
            _halos.Visible = activeHalos > 0;
        }
        ApplySpillLight(_spillPool[0], nearest0, distSq0, atmosphere.Daylight);
        ApplySpillLight(_spillPool[1], nearest1, distSq1, atmosphere.Daylight);
    }

    private void PublishSignalAtmosphere(NavigationLightAtmosphere atmosphere)
    {
        var packed = new Vector4(atmosphere.ExtinctionPerMetre, atmosphere.Daylight, atmosphere.HazeScatter, 0f);
        if (packed.DistanceSquaredTo(_publishedAtmosphere) < 1e-10f) return;
        _publishedAtmosphere = packed;
        _signalMaterial.SetShaderParameter(AtmosphereSignal, packed);
    }

    private void PublishOpticAtmosphere(NavigationLightAtmosphere atmosphere)
    {
        var opticEnv = new Vector4(atmosphere.Daylight, atmosphere.HazeScatter, 0f, 0f);
        if (opticEnv.DistanceSquaredTo(_publishedOpticEnv) < 1e-8f) return;
        _publishedOpticEnv = opticEnv;
        _opticMaterial.SetShaderParameter(OpticEnvironment, opticEnv);
    }

    private void WriteHaloInstance(int index, VoyageBuoyLight light, Vector3 localPos, float intensity)
    {
        var color = light.LinearSignalColor;
        _haloBatch.SetInstanceTransform(index, new(Basis.Identity, localPos));
        _haloBatch.SetInstanceColor(index, new(color.R, color.G, color.B, intensity));
        _haloBatch.SetInstanceCustomData(index, light.OpticCustomData);
    }

    private static void TrackNearestSpill(VoyageBuoyLight candidate, float distSq,
        ref VoyageBuoyLight nearest0, ref float distSq0, ref VoyageBuoyLight nearest1, ref float distSq1)
    {
        if (distSq < distSq0)
        {
            nearest1 = nearest0;
            distSq1 = distSq0;
            nearest0 = candidate;
            distSq0 = distSq;
        }
        else
        {
            nearest1 = candidate;
            distSq1 = distSq;
        }
    }

    private void ApplySpillLight(OmniLight3D spill, VoyageBuoyLight light, float distSq, float daylight)
    {
        if (light == null || light.Intensity <= 0.01f)
        {
            if (spill.Visible) spill.Visible = false;
            return;
        }
        float distance = Mathf.Sqrt(distSq);
        float fade = 1f - Mathf.SmoothStep(SpillFadeStartMeters, SpillActivationMeters, distance);
        float energy = SpillPeakEnergy * light.CandelaScale * light.Intensity * fade * Mathf.Lerp(1f, 0.35f, daylight);
        if (energy <= 0.005f)
        {
            if (spill.Visible) spill.Visible = false;
            return;
        }
        spill.Position = _owner.ToLocal(light.WorldPosition);
        spill.LightColor = light.SpillColor;
        spill.LightEnergy = energy;
        if (!spill.Visible) spill.Visible = true;
    }

    private static LanternHardware CreateLanternHardware(float poleHeight, float radius)
    {
        float poleRadius = radius * 0.55f;
        return new(
            new CylinderMesh { TopRadius = poleRadius, BottomRadius = poleRadius, Height = poleHeight, RadialSegments = 12 },
            new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = VoyageBuoyLight.CapHeight, RadialSegments = 12 },
            new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = VoyageBuoyLight.LensHeight, RadialSegments = 14 },
            new CylinderMesh { TopRadius = radius * 1.14f, BottomRadius = radius * 1.14f, Height = VoyageBuoyLight.CapHeight, RadialSegments = 12 });
    }
}
