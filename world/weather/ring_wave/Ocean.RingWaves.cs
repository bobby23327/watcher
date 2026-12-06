using Godot;
using System;
using Watcher.Domain.Voyage;

public partial class Ocean
{
    private static class RingWaveUniform
    {
        internal static readonly StringName Count = "ring_wave_count", Slots = "ring_wave_slots";
        internal static readonly StringName Bounds = "ring_wave_bounds", Optical = "ring_wave_optical";
        internal static readonly StringName VerticalBound = "ring_wave_vertical_bound", BoostBound = "ring_wave_boost_bound";
    }

    internal static readonly string[] RingWaveShaderInputs =
    [
        "ring_wave_count", "ring_wave_bounds", "ring_wave_slots", "ring_wave_vertical_bound", "ring_wave_boost_bound", "ring_wave_optical",
    ];

    private const int RingWaveVectorsPerSlot = 4;
    private const float RingWaveCrestBoundMultiplier = 2f;
    private const float RingWaveReboundBoundMeters = 4f;
    private int _ringWaveCount;
    private RingWaveSlot[] _ringWaveSlots;
    private Vector4[] _ringWavePacked;
    private Vector4 _ringWaveBounds;
    private float _ringWaveVerticalBound, _ringWaveBoostBound;
    private Vector4 _ringWaveOptical = Vector4.One;

    internal int ActiveRingWaveCount => _ringWaveCount;
    internal ReadOnlySpan<RingWaveSlot> ActiveRingWaves => _ringWaveSlots.AsSpan(0, _ringWaveCount);
    internal ILeviathanController LeviathanController { get; set; }

    internal void SetRingWaveOpticalParameters(Vector4 optical)
    {
        if (!optical.IsFinite()) throw new ArgumentOutOfRangeException(nameof(optical));
        if (_ringWaveOptical == optical) return;
        _ringWaveOptical = optical;
        if (_ringWaveCount > 0 && IsInstanceValid(_water)) _water.SetShaderParameter(RingWaveUniform.Optical, optical);
    }

    internal void PublishRingWaves(ReadOnlySpan<RingWaveSlot> slots)
    {
        if (slots.Length > RingWaveSettings.HardSlotLimit) throw new ArgumentOutOfRangeException(nameof(slots));
        if (slots.IsEmpty)
        {
            ClearRingWaves();
            return;
        }

        var (bounds, vertical, boost) = MeasureRingWaveBounds(slots);
        _ringWaveSlots ??= new RingWaveSlot[RingWaveSettings.HardSlotLimit];
        _ringWavePacked ??= new Vector4[RingWaveSettings.HardSlotLimit * RingWaveVectorsPerSlot];
        slots.CopyTo(_ringWaveSlots);
        for (int i = 0; i < slots.Length; i++) PackRingWaveSlot(i, in _ringWaveSlots[i]);

        bool cullingChanged = vertical != _ringWaveVerticalBound || boost != _ringWaveBoostBound;
        _ringWaveCount = slots.Length;
        _ringWaveBounds = bounds;
        _ringWaveVerticalBound = vertical;
        _ringWaveBoostBound = boost;
        _shoreQueryVersion++;
        BindRingWavesToAllMaterials();
        if (cullingChanged) RefreshCombinedCullingBounds();
    }

    internal void ClearRingWaves()
    {
        if (_ringWaveCount == 0) return;
        _ringWaveCount = 0;
        _ringWaveBounds = default;
        _ringWaveVerticalBound = 0f;
        _ringWaveBoostBound = 0f;
        _shoreQueryVersion++;
        BindRingWavesToAllMaterials();
        RefreshCombinedCullingBounds();
    }

    private static (Vector4 Bounds, float Vertical, float Boost) MeasureRingWaveBounds(ReadOnlySpan<RingWaveSlot> slots)
    {
        float minX = float.PositiveInfinity, minZ = float.PositiveInfinity;
        float maxX = float.NegativeInfinity, maxZ = float.NegativeInfinity;
        float vertical = 0f, boost = 0f;
        foreach (ref readonly var slot in slots)
        {
            slot.Validate();
            RingWaveField.ComputeBounds(in slot, out float left, out float near, out float right, out float far);
            minX = MathF.Min(minX, left);
            minZ = MathF.Min(minZ, near);
            maxX = MathF.Max(maxX, right);
            maxZ = MathF.Max(maxZ, far);

            // The upper envelope includes both crests, their lobes and the rebound. Concurrent slots sum their heights.
            float rise = RingWaveCrestBoundMultiplier * (slot.Height * slot.Strength)
                + RingWaveReboundBoundMeters * (slot.ImpactBoilStrength * slot.Strength);
            float fall = slot.TroughDepth * slot.Strength + slot.ImpactCraterDepth * slot.Strength;
            vertical += MathF.Max(rise, fall);
            if (slot.Strength > 0f && slot.Height > 0f) boost = MathF.Max(boost, slot.WaveBoost);
        }

        Vector4 bounds = new(minX, minZ, maxX, maxZ);
        if (!bounds.IsFinite() || !float.IsFinite(vertical)) throw new ArgumentOutOfRangeException(nameof(slots));
        return (bounds, MathF.Ceiling(vertical), boost);
    }

    private void PackRingWaveSlot(int index, in RingWaveSlot slot)
    {
        int offset = index * RingWaveVectorsPerSlot;
        _ringWavePacked[offset] = new(slot.ChartX, slot.ChartZ, slot.RadiusMeters, slot.HalfThicknessMeters);
        _ringWavePacked[offset + 1] = new(slot.Height, slot.TroughDepth, slot.ImpactBoilStrength, slot.ImpactCraterDepth);
        _ringWavePacked[offset + 2] = new(slot.Strength, slot.Phase, slot.SeedFraction, slot.Steepness);
        _ringWavePacked[offset + 3] = new(slot.FoamIntensity, slot.SprayIntensity, slot.WaveBoost, 0f);
    }

    private void BindRingWavesToAllMaterials()
    {
        BindRingWavesToMaterial(_water);
        for (int i = _hillMaterials.Count - 1; i >= 0; i--)
        {
            var material = _hillMaterials[i];
            if (!IsInstanceValid(material)) { _hillMaterials.RemoveAt(i); continue; }
            if (!ReferenceEquals(material, _water)) BindRingWavesToMaterial(material);
        }
    }

    private void BindRingWavesToMaterial(ShaderMaterial material)
    {
        if (!IsInstanceValid(material)) return;
        if (_ringWaveCount > 0)
        {
            material.SetShaderParameter(RingWaveUniform.Bounds, _ringWaveBounds);
            material.SetShaderParameter(RingWaveUniform.VerticalBound, _ringWaveVerticalBound);
            material.SetShaderParameter(RingWaveUniform.BoostBound, _ringWaveBoostBound);
            material.SetShaderParameter(RingWaveUniform.Slots, _ringWavePacked);
            material.SetShaderParameter(RingWaveUniform.Optical, _ringWaveOptical);
        }
        material.SetShaderParameter(RingWaveUniform.Count, _ringWaveCount);
    }

    private bool TryGetRingWaveChart(Vector2 coastXz, out Vector2 chart)
    {
        if (_ringWaveCount == 0) { chart = default; return false; }
        chart = HillChartPosition(coastXz);
        return chart.X >= _ringWaveBounds.X && chart.X <= _ringWaveBounds.Z
            && chart.Y >= _ringWaveBounds.Y && chart.Y <= _ringWaveBounds.W;
    }

    private RingWaveSurfaceSample SampleRingWaveSurface(Vector2 coastXz, float span)
    {
        if (!TryGetRingWaveChart(coastXz, out var chart)) return new(0f, 0f, 0f, 1f, 0f);
        return RingWaveField.SampleSurface(ActiveRingWaves, chart.X, chart.Y, span);
    }

    internal RingWaveFlowSample SampleRingWaveFlowAtWorld(Vector2 worldXz)
    {
        if (_ringWaveCount == 0) return default;
        var flow = SampleRingWaveFlowAtCoast(ToCoastXZ(worldXz));
        var velocity = RingWaveChartToCoast(flow.VelocityX, flow.VelocityZ);
        var outward = RingWaveChartToCoast(flow.OutwardDirX, flow.OutwardDirZ);
        var worldVelocity = _frame.ToWorldDirection(new(velocity.X, velocity.Y));
        var worldOutward = _frame.ToWorldDirection(new(outward.X, outward.Y));
        return flow with { VelocityX = worldVelocity.X, VelocityZ = worldVelocity.Y,
            OutwardDirX = worldOutward.X, OutwardDirZ = worldOutward.Y };
    }

    private RingWaveFlowSample SampleRingWaveFlowAtCoast(Vector2 coastXz)
    {
        if (!TryGetRingWaveChart(coastXz, out var chart)) return default;
        return RingWaveField.SampleFlow(ActiveRingWaves, chart.X, chart.Y);
    }

    private Vector2 RingWaveChartToCoast(float x, float z) =>
        new(_hillChartAxes.X * x + _hillChartAxes.Z * z, _hillChartAxes.Y * x + _hillChartAxes.W * z);
}
