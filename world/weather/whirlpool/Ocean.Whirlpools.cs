using Godot;
using System;
using Watcher.Domain.Voyage;

public partial class Ocean
{
    private static class WhirlpoolUniform
    {
        internal static readonly StringName Count = "whirlpool_count";
        internal static readonly StringName Bounds = "whirlpool_bounds";
        internal static readonly StringName Slots = "whirlpool_slots";
        internal static readonly StringName VerticalBound = "whirlpool_vertical_bound";
        internal static readonly StringName Optical = "whirlpool_optical";
    }

    internal static readonly string[] WhirlpoolShaderInputs =
    [
        "whirlpool_count", "whirlpool_bounds", "whirlpool_slots", "whirlpool_vertical_bound", "whirlpool_optical",
    ];

    private readonly WhirlpoolSlot[] _whirlpoolSlots = new WhirlpoolSlot[WhirlpoolSettings.HardSlotLimit];
    private readonly Vector4[] _whirlpoolPacked = new Vector4[WhirlpoolSettings.HardSlotLimit * 4];
    private int _whirlpoolCount;
    private Vector4 _whirlpoolBounds = new(1e9f, 1e9f, -1e9f, -1e9f);
    private float _whirlpoolVerticalBound;
    private Vector4 _whirlpoolOptical = Vector4.One;
    private Vector3 _whirlpoolSkyFill = new(0.31f, 0.39f, 0.43f);
    private Vector3 _whirlpoolSunDir = Vector3.Up;
    private Vector3 _whirlpoolSunIrradiance = Vector3.One;

    internal int ActiveWhirlpoolCount => _whirlpoolCount;
    internal ReadOnlySpan<WhirlpoolSlot> ActiveWhirlpools => _whirlpoolSlots.AsSpan(0, _whirlpoolCount);
    internal IWhirlpoolController WhirlpoolController { get; set; }
    internal (Vector3 SkyFill, Vector3 SunDirection, Vector3 SunIrradiance) ScatteringLight =>
        (_whirlpoolSkyFill, _whirlpoolSunDir, _whirlpoolSunIrradiance);

    private void RecordWhirlpoolLight(Vector3 skyFill, Vector3 sunDir, Vector3 sunIrradiance)
    {
        _whirlpoolSkyFill = skyFill;
        _whirlpoolSunDir = sunDir;
        _whirlpoolSunIrradiance = sunIrradiance;
    }

    internal void SetWhirlpoolOpticalParameters(Vector4 optical)
    {
        if (!optical.IsFinite()) throw new ArgumentOutOfRangeException(nameof(optical));
        if (_whirlpoolOptical == optical) return;
        _whirlpoolOptical = optical;
        if (_water != null) _water.SetShaderParameter(WhirlpoolUniform.Optical, optical);
    }

    internal void PublishWhirlpools(ReadOnlySpan<WhirlpoolSlot> slots)
    {
        if (slots.Length > WhirlpoolSettings.HardSlotLimit)
            throw new ArgumentOutOfRangeException(nameof(slots), $"Whirlpool slot count exceeds hard limit {WhirlpoolSettings.HardSlotLimit}.");

        if (slots.Length == 0 && _whirlpoolCount == 0) return;

        float minX = 1e9f, minZ = 1e9f, maxX = -1e9f, maxZ = -1e9f;
        float maxVertical = 0f;

        for (int i = 0; i < slots.Length; i++)
        {
            ref readonly var slot = ref slots[i];
            slot.Validate();
            _whirlpoolSlots[i] = slot;
            PackWhirlpoolSlot(i, in slot);

            float r = slot.OuterRadius;
            minX = Mathf.Min(minX, slot.ChartX - r);
            minZ = Mathf.Min(minZ, slot.ChartZ - r);
            maxX = Mathf.Max(maxX, slot.ChartX + r);
            maxZ = Mathf.Max(maxZ, slot.ChartZ + r);
            float vertical = Mathf.Max(slot.Depth, slot.RimHeight) * slot.Strength;
            maxVertical = Mathf.Max(maxVertical, vertical);
        }

        _whirlpoolCount = slots.Length;
        _whirlpoolBounds = slots.Length > 0 ? new(minX, minZ, maxX, maxZ) : new(1e9f, 1e9f, -1e9f, -1e9f);
        float verticalBound = slots.Length > 0 ? Mathf.Ceil(maxVertical + 1f) : 0f;
        bool boundChanged = verticalBound != _whirlpoolVerticalBound;
        _whirlpoolVerticalBound = verticalBound;
        _shoreQueryVersion++;

        BindWhirlpoolsToAllMaterials(publishSlots: slots.Length > 0);
        if (boundChanged) RefreshCombinedCullingBounds();
    }

    internal void ClearWhirlpools()
    {
        if (_whirlpoolCount == 0) return;
        PublishWhirlpools(ReadOnlySpan<WhirlpoolSlot>.Empty);
    }

    private void PackWhirlpoolSlot(int index, in WhirlpoolSlot slot)
    {
        int offset = index * 4;
        _whirlpoolPacked[offset] = new(slot.ChartX, slot.ChartZ, slot.OuterRadius, slot.CoreRatio);
        _whirlpoolPacked[offset + 1] = new(slot.Depth, slot.RimHeight, slot.Strength, slot.Phase);
        _whirlpoolPacked[offset + 2] = new(slot.EllipseCos, slot.EllipseSin, slot.InvAspect, slot.PackedSeedArms);
        _whirlpoolPacked[offset + 3] = new(slot.SignedSwirlSpeed, slot.RadialSpeed, slot.FoamIntensity, slot.WaveDamping);
    }

    private void BindWhirlpoolsToAllMaterials(bool publishSlots)
    {
        BindWhirlpoolsToMaterial(_water, publishSlots);
        for (int i = _hillMaterials.Count - 1; i >= 0; i--)
        {
            var material = _hillMaterials[i];
            if (!IsInstanceValid(material)) { _hillMaterials.RemoveAt(i); continue; }
            if (!ReferenceEquals(material, _water)) BindWhirlpoolsToMaterial(material, publishSlots);
        }
    }

    private void BindWhirlpoolsToMaterial(ShaderMaterial material, bool publishSlots = true)
    {
        if (!IsInstanceValid(material)) return;
        material.SetShaderParameter(WhirlpoolUniform.Count, _whirlpoolCount);
        material.SetShaderParameter(WhirlpoolUniform.Bounds, _whirlpoolBounds);
        material.SetShaderParameter(WhirlpoolUniform.VerticalBound, _whirlpoolVerticalBound);
        material.SetShaderParameter(WhirlpoolUniform.Optical, _whirlpoolOptical);
        if (publishSlots && _whirlpoolCount > 0)
            material.SetShaderParameter(WhirlpoolUniform.Slots, _whirlpoolPacked);
    }

    private WhirlpoolSurfaceSample SampleWhirlpoolSurface(Vector2 coastXz, float span)
    {
        if (_whirlpoolCount == 0) return new(0f, 0f, 0f, 1f);
        Vector2 chart = HillChartPosition(coastXz);
        if (chart.X < _whirlpoolBounds.X || chart.X > _whirlpoolBounds.Z
            || chart.Y < _whirlpoolBounds.Y || chart.Y > _whirlpoolBounds.W)
            return new(0f, 0f, 0f, 1f);
        return WhirlpoolField.SampleSurface(_whirlpoolSlots.AsSpan(0, _whirlpoolCount), chart.X, chart.Y, span);
    }

    internal WhirlpoolFlowSample SampleWhirlpoolFlowAtWorld(Vector2 worldXz)
    {
        if (_whirlpoolCount == 0) return default;
        RefreshFrame();
        return SampleWhirlpoolFlowAtCoast(TransformToCoastXZ(worldXz));
    }

    private WhirlpoolFlowSample SampleWhirlpoolFlowAtCoast(Vector2 coastXz)
    {
        if (_whirlpoolCount == 0) return default;
        Vector2 chart = HillChartPosition(coastXz);
        if (chart.X < _whirlpoolBounds.X || chart.X > _whirlpoolBounds.Z
            || chart.Y < _whirlpoolBounds.Y || chart.Y > _whirlpoolBounds.W)
            return default;
        return WhirlpoolField.SampleFlow(_whirlpoolSlots.AsSpan(0, _whirlpoolCount), chart.X, chart.Y);
    }

    private Vector2 WhirlpoolCoastVelocity(Vector2 coastXz)
    {
        if (_whirlpoolCount == 0) return Vector2.Zero;
        var flow = SampleWhirlpoolFlowAtCoast(coastXz);
        if (flow.VelocityX == 0f && flow.VelocityZ == 0f) return Vector2.Zero;
        // Convert chart-space velocity to coast-space direction using inverse of _hillChartAxes (orthonormal).
        return new(
            _hillChartAxes.X * flow.VelocityX + _hillChartAxes.Z * flow.VelocityZ,
            _hillChartAxes.Y * flow.VelocityX + _hillChartAxes.W * flow.VelocityZ);
    }

    private void RefreshCombinedCullingBounds()
    {
        if (_baseCullingBounds == null) return;
        var combined = new Vector2(_hillBound.X + _publishedOffshoreRiseCeiling + _whirlpoolVerticalBound + _rogueWaveVerticalBound + _ringWaveVerticalBound, _hillBound.Y);
        if (_ringWaveBoostBound > 0f)
        {
            float wave = _oceanFft.PublishedDisplacementBound().Length();
            var orbit = new Vector2(wave, wave * _choppiness) + _hillBound;
            combined += (orbit * _ringWaveBoostBound).Ceil();
        }
        SetHillCullingBounds(combined);
    }
}
