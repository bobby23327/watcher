using Godot;
using System;
using Watcher.Domain.Voyage;

public partial class Ocean
{
    private static class RogueWaveUniform
    {
        internal static readonly StringName Count = "rogue_wave_count";
        internal static readonly StringName Bounds = "rogue_wave_bounds";
        internal static readonly StringName Slots = "rogue_wave_slots";
        internal static readonly StringName VerticalBound = "rogue_wave_vertical_bound";
        internal static readonly StringName Optical = "rogue_wave_optical";
    }

    internal static readonly string[] RogueWaveShaderInputs =
    [
        "rogue_wave_count", "rogue_wave_bounds", "rogue_wave_slots", "rogue_wave_vertical_bound", "rogue_wave_optical",
    ];

    private readonly RogueWaveSlot[] _rogueWaveSlots = new RogueWaveSlot[RogueWaveSettings.HardSlotLimit];
    private readonly Vector4[] _rogueWavePacked = new Vector4[RogueWaveSettings.HardSlotLimit * 4];
    private int _rogueWaveCount;
    private Vector4 _rogueWaveBounds = new(1e9f, 1e9f, -1e9f, -1e9f);
    private float _rogueWaveVerticalBound;
    private Vector4 _rogueWaveOptical = Vector4.One;

    internal int ActiveRogueWaveCount => _rogueWaveCount;
    internal ReadOnlySpan<RogueWaveSlot> ActiveRogueWaves => _rogueWaveSlots.AsSpan(0, _rogueWaveCount);
    internal IRogueWaveController RogueWaveController { get; set; }
    internal IWaveRhythmController WaveRhythmController { get; set; }

    internal void SetRogueWaveOpticalParameters(Vector4 optical)
    {
        if (!optical.IsFinite()) throw new ArgumentOutOfRangeException(nameof(optical));
        if (_rogueWaveOptical == optical) return;
        _rogueWaveOptical = optical;
        if (_water != null) _water.SetShaderParameter(RogueWaveUniform.Optical, optical);
    }

    internal void PublishRogueWaves(ReadOnlySpan<RogueWaveSlot> slots)
    {
        if (slots.Length > RogueWaveSettings.HardSlotLimit)
            throw new ArgumentOutOfRangeException(nameof(slots), $"Rogue wave slot count exceeds hard limit {RogueWaveSettings.HardSlotLimit}.");

        if (slots.Length == 0 && _rogueWaveCount == 0) return;

        float minX = 1e9f, minZ = 1e9f, maxX = -1e9f, maxZ = -1e9f;

        for (int i = 0; i < slots.Length; i++)
        {
            ref readonly var slot = ref slots[i];
            slot.Validate();
            _rogueWaveSlots[i] = slot;
            PackRogueWaveSlot(i, in slot);

            RogueWaveField.ComputeBounds(in slot, out float bMinX, out float bMinZ, out float bMaxX, out float bMaxZ);
            minX = Mathf.Min(minX, bMinX);
            minZ = Mathf.Min(minZ, bMinZ);
            maxX = Mathf.Max(maxX, bMaxX);
            maxZ = Mathf.Max(maxZ, bMaxZ);

        }

        _rogueWaveCount = slots.Length;
        _rogueWaveBounds = slots.Length > 0 ? new(minX, minZ, maxX, maxZ) : new(1e9f, 1e9f, -1e9f, -1e9f);
        float verticalBound = slots.Length > 0 ? RogueWaveCullingHeight(slots) : 0f;
        bool boundChanged = verticalBound != _rogueWaveVerticalBound;
        _rogueWaveVerticalBound = verticalBound;
        _shoreQueryVersion++;

        BindRogueWavesToAllMaterials(publishSlots: slots.Length > 0);
        if (boundChanged) RefreshCombinedCullingBounds();
    }

    private float RogueWaveCullingHeight(ReadOnlySpan<RogueWaveSlot> slots)
    {
        float ambient = HillMacroOnly ? 0f : _oceanFft.PublishedDisplacementBound().Y;
        if (HillSurfaceActive)
            ambient *= Mathf.Max(1f, HillConfig.WaveAmpScale) * (1f + HillConfig.CrestCouplingStrength);
        // A ring wave can publish later in the same step and multiply the ambient gain.
        ambient *= 1f + RingWaveSlot.MaxWaveBoost;
        return Mathf.Ceil(RogueWaveField.ComputeVerticalBound(slots, ambient) + 1f);
    }

    internal void ClearRogueWaves()
    {
        if (_rogueWaveCount == 0) return;
        PublishRogueWaves(ReadOnlySpan<RogueWaveSlot>.Empty);
    }

    private void PackRogueWaveSlot(int index, in RogueWaveSlot slot)
    {
        int offset = index * 4;
        _rogueWavePacked[offset] = new(slot.ChartX, slot.ChartZ, slot.DirX, slot.DirZ);
        _rogueWavePacked[offset + 1] = new(slot.HalfLength, slot.HalfThickness, slot.Height, slot.TroughDepth);
        _rogueWavePacked[offset + 2] = new(slot.Strength, slot.Phase, slot.SeedFraction, slot.Steepness);
        _rogueWavePacked[offset + 3] = new(slot.FoamIntensity, slot.SprayIntensity, slot.ChopIntensity, slot.WaveBoost);
    }

    private void BindRogueWavesToAllMaterials(bool publishSlots)
    {
        BindRogueWavesToMaterial(_water, publishSlots);
        for (int i = _hillMaterials.Count - 1; i >= 0; i--)
        {
            var material = _hillMaterials[i];
            if (!IsInstanceValid(material)) { _hillMaterials.RemoveAt(i); continue; }
            if (!ReferenceEquals(material, _water)) BindRogueWavesToMaterial(material, publishSlots);
        }
    }

    private void BindRogueWavesToMaterial(ShaderMaterial material, bool publishSlots = true)
    {
        if (!IsInstanceValid(material)) return;
        material.SetShaderParameter(RogueWaveUniform.Count, _rogueWaveCount);
        material.SetShaderParameter(RogueWaveUniform.Bounds, _rogueWaveBounds);
        material.SetShaderParameter(RogueWaveUniform.VerticalBound, _rogueWaveVerticalBound);
        material.SetShaderParameter(RogueWaveUniform.Optical, _rogueWaveOptical);
        if (publishSlots && _rogueWaveCount > 0)
            material.SetShaderParameter(RogueWaveUniform.Slots, _rogueWavePacked);
    }

    private RogueWaveSurfaceSample SampleRogueWaveSurface(Vector2 coastXz, float span)
    {
        if (_rogueWaveCount == 0) return new(0f, 0f, 0f, 1f, 0f);
        Vector2 chart = HillChartPosition(coastXz);
        if (chart.X < _rogueWaveBounds.X || chart.X > _rogueWaveBounds.Z
            || chart.Y < _rogueWaveBounds.Y || chart.Y > _rogueWaveBounds.W)
            return new(0f, 0f, 0f, 1f, 0f);
        return RogueWaveField.SampleSurface(_rogueWaveSlots.AsSpan(0, _rogueWaveCount), chart.X, chart.Y, span);
    }

    internal RogueWaveFlowSample SampleRogueWaveFlowAtWorld(Vector2 worldXz)
    {
        if (_rogueWaveCount == 0) return default;
        RefreshFrame();
        return SampleRogueWaveFlowAtCoast(TransformToCoastXZ(worldXz));
    }

    private RogueWaveFlowSample SampleRogueWaveFlowAtCoast(Vector2 coastXz)
    {
        if (_rogueWaveCount == 0) return default;
        Vector2 chart = HillChartPosition(coastXz);
        if (chart.X < _rogueWaveBounds.X || chart.X > _rogueWaveBounds.Z
            || chart.Y < _rogueWaveBounds.Y || chart.Y > _rogueWaveBounds.W)
            return default;
        return RogueWaveField.SampleFlow(_rogueWaveSlots.AsSpan(0, _rogueWaveCount), chart.X, chart.Y);
    }

    private Vector2 RogueWaveCoastVelocity(Vector2 coastXz)
    {
        if (_rogueWaveCount == 0) return Vector2.Zero;
        var flow = SampleRogueWaveFlowAtCoast(coastXz);
        if (flow.VelocityX == 0f && flow.VelocityZ == 0f) return Vector2.Zero;
        return new(
            _hillChartAxes.X * flow.VelocityX + _hillChartAxes.Z * flow.VelocityZ,
            _hillChartAxes.Y * flow.VelocityX + _hillChartAxes.W * flow.VelocityZ);
    }
}
