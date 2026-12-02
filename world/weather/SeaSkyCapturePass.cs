using Godot;
using System;
using System.Linq;

internal sealed class SeaSkyCapturePass
{
    private const string CaptureShader = "res://world/weather/sea_sky_cache.gdshader";
    private const float KilometersPerMeter = 0.001f;
    private static readonly StringName Observer = "observer_km";
    private static readonly StringName Side = "cache_side";
    private static readonly StringName PouchField = "pouch_field";
    private static readonly StringName PouchCoverage = "mammatus_cover";
    private static readonly StringName PouchPatchCount = "mammatus_patch_count";
    private static readonly StringName Lightning = "lightning";
    private static readonly StringName FlashCount = "storm_flash_count";
    private static readonly StringName RainEnabled = "rain_field_enabled";
    private static readonly StringName RainInfluenceCount = "rain_field_influence_count";
    private readonly ShaderMaterial _source;
    private readonly StringName[] _inputs;

    internal ShaderMaterial Material { get; }

    internal SeaSkyCapturePass(ShaderMaterial source, int side)
    {
        _source = source;
        Material = new ShaderMaterial { Shader = LoadShader() };
        _inputs = Material.Shader.GetShaderUniformList().Select(input => input.AsGodotDictionary()["name"].AsStringName())
            .Where(name => name != Observer && name != Side).ToArray();
        Material.SetShaderParameter(Side, (float)side);
    }

    internal static Shader LoadShader() => GD.Load<Shader>(CaptureShader)
        ?? throw new InvalidOperationException("The sea sky capture shader is missing.");

    internal void CopyFromSky(Vector3 observer)
    {
        foreach (var name in _inputs)
        {
            using var value = _source.GetShaderParameter(name);
            Material.SetShaderParameter(name, value);
        }
        Material.SetShaderParameter(Observer, observer * KilometersPerMeter);
    }

    internal void IgnoreLightning()
    {
        Material.SetShaderParameter(Lightning, 0f);
        Material.SetShaderParameter(FlashCount, 0);
    }

    internal bool HasLiveInputs()
    {
        if (UsesLiveRainTable()) return true;
        bool usesPouches = UsesPouches();
        foreach (var name in _inputs)
        {
            if (name == PouchField && !usesPouches) continue;
            using var value = _source.GetShaderParameter(name);
            if (value.VariantType == Variant.Type.Object && value.AsGodotObject() is ViewportTexture or Texture2Drd)
                return true;
        }
        return false;
    }

    private bool UsesLiveRainTable()
    {
        // A moving influence updates its image in place between atlas tiles.
        using var enabled = _source.GetShaderParameter(RainEnabled);
        using var count = _source.GetShaderParameter(RainInfluenceCount);
        return enabled.AsBool() && count.AsInt32() > 0;
    }

    private bool UsesPouches()
    {
        using var coverage = _source.GetShaderParameter(PouchCoverage);
        using var patches = _source.GetShaderParameter(PouchPatchCount);
        return coverage.AsSingle() > 0f || patches.AsInt32() > 0;
    }
}
