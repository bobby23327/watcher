using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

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
    private const int HaloFloats = VoyageInstanceTransform.FloatCount + 8;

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
    private readonly float[] _haloBuffer;
    private readonly OmniLight3D[] _spillPool;
    private readonly Node3D _owner;
    private int _visibleHalos;
    private Vector4 _publishedAtmosphere = new(-1f, -1f, -1f, -1f);
    private Vector4 _publishedOpticEnv = new(-1f, -1f, -1f, -1f);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Halo(VoyageInstanceTransform Pose, Color Signal, Color Optic);
    private readonly record struct Spill(VoyageBuoyLight Light, Vector3 Position, float DistanceSquared);
    private readonly record struct Frame(int Count, bool Dirty, bool Optic, Spill First, Spill Second);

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
        _haloBuffer = new float[Math.Max(1, buoyCount) * HaloFloats];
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
        float maxHeight = 16f + Ocean.MaxOffshoreRiseM;
        var min = new Vector3(first.X, -8f, first.Y);
        var max = new Vector3(first.X, maxHeight, first.Y);
        foreach (var placement in layout.Placements)
        {
            min = min.Min(new Vector3(placement.Anchor.X, -8f, placement.Anchor.Y));
            max = max.Max(new Vector3(placement.Anchor.X, maxHeight, placement.Anchor.Y));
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
        SetVisibleHalos(0);
        foreach (var spill in _spillPool)
            if (spill.Visible) spill.Visible = false;
    }

    internal void Present(double time, NavigationLightAtmosphere atmosphere, Vector3 cameraWorldPos)
    {
        var frame = Collect(time, cameraWorldPos);
        if (frame.Count > 0) PublishSignalAtmosphere(atmosphere);
        if (frame.Optic) PublishOpticAtmosphere(atmosphere);
        if (frame.Dirty) _haloBatch.Buffer = _haloBuffer;
        SetVisibleHalos(frame.Count);
        PresentSpill(_spillPool[0], frame.First, atmosphere.Daylight);
        PresentSpill(_spillPool[1], frame.Second, atmosphere.Daylight);
    }

    private Frame Collect(double time, Vector3 cameraWorldPos)
    {
        int activeHalos = 0;
        bool updatedOptic = false, dirty = false;
        Spill first = new(null, default, SpillActivationMeters * SpillActivationMeters), second = first;
        const float opticRangeSq = OpticUpdateRangeMeters * OpticUpdateRangeMeters;
        var toLocal = _owner.GlobalTransform.AffineInverse();
        var slots = MemoryMarshal.Cast<float, Halo>(_haloBuffer.AsSpan());

        foreach (var light in _lights)
        {
            float intensity = light.Evaluate(time);
            if (intensity <= 0f)
            {
                if (light.NeedsOpticReset) light.SyncOptic(0f, inOpticRange: false);
                continue;
            }
            Vector3 worldPos = light.WorldPosition;
            float distSq = cameraWorldPos.DistanceSquaredTo(worldPos);
            bool inOpticRange = distSq <= opticRangeSq;
            light.SyncOptic(intensity, inOpticRange);
            updatedOptic |= inOpticRange;
            if (light.SignalHiddenForTest) continue;
            var local = toLocal * worldPos;
            dirty |= WriteHalo(ref slots[activeHalos++], light, local, intensity);
            if (distSq < second.DistanceSquared) TrackNearestSpill(new(light, local, distSq), ref first, ref second);
        }
        return new(activeHalos, dirty, updatedOptic, first, second);
    }

    private void SetVisibleHalos(int count)
    {
        if (_visibleHalos == count) return;
        _haloBatch.VisibleInstanceCount = count;
        if ((_visibleHalos > 0) != (count > 0)) _halos.Visible = count > 0;
        _visibleHalos = count;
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

    private static bool WriteHalo(ref Halo slot, VoyageBuoyLight light, Vector3 position, float intensity)
    {
        var color = light.LinearSignalColor;
        var next = new Halo(new(Basis.Identity, position), new(color.R, color.G, color.B, intensity), light.OpticCustomData);
        if (slot == next) return false;
        slot = next;
        return true;
    }

    private static void TrackNearestSpill(Spill candidate, ref Spill first, ref Spill second)
    {
        if (candidate.DistanceSquared < first.DistanceSquared)
        {
            second = first;
            first = candidate;
        }
        else second = candidate;
    }

    private static void PresentSpill(OmniLight3D spill, Spill candidate, float daylight)
    {
        var light = candidate.Light;
        if (light == null || light.Intensity <= 0.01f)
        {
            if (spill.Visible) spill.Visible = false;
            return;
        }
        float distance = Mathf.Sqrt(candidate.DistanceSquared);
        float fade = 1f - Mathf.SmoothStep(SpillFadeStartMeters, SpillActivationMeters, distance);
        float energy = SpillPeakEnergy * light.CandelaScale * light.Intensity * fade * Mathf.Lerp(1f, 0.35f, daylight);
        if (energy <= 0.005f)
        {
            if (spill.Visible) spill.Visible = false;
            return;
        }
        if (spill.Position != candidate.Position) spill.Position = candidate.Position;
        if (spill.LightColor != light.SpillColor) spill.LightColor = light.SpillColor;
        if (spill.LightEnergy != energy) spill.LightEnergy = energy;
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
