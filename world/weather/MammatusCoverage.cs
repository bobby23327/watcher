using Godot;
using System;

/// <summary>A world-space cloud footprint with an optional soft edge inside its radius.</summary>
public readonly record struct MammatusPatch(Vector2 CenterMeters, float RadiusMeters, float Strength, float FeatherMeters)
{
    public MammatusPatch(Vector2 centerMeters, float radiusMeters, float strength) :
        this(centerMeters, radiusMeters, strength, radiusMeters * 0.25f) { }

    internal void Validate()
    {
        if (!CenterMeters.IsFinite()) throw new ArgumentOutOfRangeException(nameof(CenterMeters));
        if (!float.IsFinite(RadiusMeters) || RadiusMeters <= 0f)
            throw new ArgumentOutOfRangeException(nameof(RadiusMeters));
        if (!float.IsFinite(Strength) || Strength < 0f || Strength > 1f)
            throw new ArgumentOutOfRangeException(nameof(Strength));
        if (!float.IsFinite(FeatherMeters) || FeatherMeters < 0f || FeatherMeters > RadiusMeters)
            throw new ArgumentOutOfRangeException(nameof(FeatherMeters));
    }

    internal float At(Vector2 worldMeters)
    {
        float distance = worldMeters.DistanceTo(CenterMeters);
        if (FeatherMeters == 0f) return distance < RadiusMeters ? Strength : 0f;
        return Strength * (1f - Mathf.SmoothStep(RadiusMeters - FeatherMeters, RadiusMeters, distance));
    }

    internal Vector4 ShaderValue => new(CenterMeters.X * 0.001f, CenterMeters.Y * 0.001f, RadiusMeters * 0.001f, Strength);
}

internal sealed class MammatusCoverage
{
    // Keep in sync with the fixed uniform array in mammatus.gdshaderinc.
    internal const int MaxPatches = 4;
    private const float KilometresPerMetre = 0.001f;
    private const float FrontDistanceScaleKm = 2.8f;
    private const float FrontExtent = 1.44f;
    private const float FrontFeather = 0.30f;
    private const float FrontRippleAmplitude = 0.12f;
    private static readonly Vector2 FrontRipplePerKm = new(0.83f, 1.24f);
    private static readonly StringName Front = "mammatus_cover";
    private static readonly StringName ChartOrigin = "mammatus_chart_origin_km";
    private static readonly StringName PatchCount = "mammatus_patch_count";
    private static readonly StringName Patches = "mammatus_patches";
    private static readonly StringName Feather = "mammatus_feather_km";
    private readonly MammatusPatch[] _patches = new MammatusPatch[MaxPatches];
    private readonly Vector4[] _uniforms = new Vector4[MaxPatches];
    private readonly float[] _featherKm = new float[MaxPatches];
    private Vector2 _chartOriginKm;
    private int _count;
    private float _global;
    private bool _published;
    internal bool Active { get; private set; }

    internal void SetVoyageOrigin(ShaderMaterial sky, Vector2 chartOriginMeters)
    {
        ArgumentNullException.ThrowIfNull(sky);
        if (!chartOriginMeters.IsFinite()) throw new ArgumentOutOfRangeException(nameof(chartOriginMeters));
        _chartOriginKm = chartOriginMeters * KilometresPerMetre;
        sky.SetShaderParameter(ChartOrigin, _chartOriginKm);
    }

    internal bool Publish(ShaderMaterial sky, float globalCover, ReadOnlySpan<MammatusPatch> patches)
    {
        ArgumentNullException.ThrowIfNull(sky);
        if (!float.IsFinite(globalCover) || globalCover < 0f || globalCover > 1f)
            throw new ArgumentOutOfRangeException(nameof(globalCover));
        if (patches.Length > MaxPatches) throw new ArgumentOutOfRangeException(nameof(patches));
        bool globalChanged = !_published || _global != globalCover;
        bool localsChanged = !_published || !patches.SequenceEqual(_patches.AsSpan(0, _count));
        if (!globalChanged && !localsChanged) return false;
        foreach (var patch in patches) patch.Validate();
        if (globalChanged) sky.SetShaderParameter(Front, globalCover);
        if (localsChanged) PublishPatches(sky, patches);
        _global = globalCover;
        Active = globalCover > 0f;
        foreach (var patch in patches) Active |= patch.Strength > 0f;
        _published = true;
        return true;
    }

    private void PublishPatches(ShaderMaterial sky, ReadOnlySpan<MammatusPatch> patches)
    {
        patches.CopyTo(_patches);
        for (int i = 0; i < patches.Length; i++)
        {
            _uniforms[i] = patches[i].ShaderValue;
            _featherKm[i] = patches[i].FeatherMeters * KilometresPerMetre;
        }
        sky.SetShaderParameter(Patches, _uniforms);
        sky.SetShaderParameter(Feather, _featherKm);
        sky.SetShaderParameter(PatchCount, patches.Length);
        _count = patches.Length;
    }

    internal float OvercastAt(Vector2 worldMeters, Vector2 cloudDriftKm, Vector2 cellAxis)
    {
        if (!worldMeters.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldMeters));
        if (!cloudDriftKm.IsFinite()) throw new ArgumentOutOfRangeException(nameof(cloudDriftKm));
        if (!cellAxis.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(cellAxis));
        float cover = GlobalFrontAt(worldMeters * KilometresPerMetre, cloudDriftKm, cellAxis);
        for (int i = 0; i < _count; i++) cover = Mathf.Max(cover, _patches[i].At(worldMeters));
        return cover;
    }

    private float GlobalFrontAt(Vector2 worldKm, Vector2 cloudDriftKm, Vector2 cellAxis)
    {
        if (_global is 0f or 1f) return _global;
        // The chart anchors the front, while the cloud drift carries its ripples.
        var chartKm = worldKm + _chartOriginKm;
        var advected = worldKm - cloudDriftKm;
        float arrival = chartKm.Dot(cellAxis) / (FrontDistanceScaleKm + chartKm.Length());
        arrival += FrontRippleAmplitude * Mathf.Sin(advected.X * FrontRipplePerKm.X + Mathf.Sin(advected.Y * FrontRipplePerKm.Y));
        return Mathf.SmoothStep(arrival - FrontFeather, arrival + FrontFeather, Mathf.Lerp(-FrontExtent, FrontExtent, _global));
    }
}
