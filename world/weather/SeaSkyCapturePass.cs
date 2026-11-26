using Godot;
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
    private readonly ShaderMaterial _source;
    private readonly StringName[] _inputs;

    internal ShaderMaterial Material { get; }

    internal SeaSkyCapturePass(ShaderMaterial source, int side)
    {
        _source = source;
        Material = new ShaderMaterial { Shader = GD.Load<Shader>(CaptureShader) };
        _inputs = Material.Shader.GetShaderUniformList().Select(input => input.AsGodotDictionary()["name"].AsStringName())
            .Where(name => name != Observer && name != Side).ToArray();
        Material.SetShaderParameter(Side, (float)side);
    }

    internal void CopyFromSky(Vector3 observer)
    {
        foreach (var name in _inputs) Material.SetShaderParameter(name, _source.GetShaderParameter(name));
        Material.SetShaderParameter(Observer, observer * KilometersPerMeter);
    }

    internal void IgnoreLightning() => Material.SetShaderParameter(Lightning, 0f);

    internal bool HasLiveInputs()
    {
        foreach (var name in _inputs)
        {
            if (name == PouchField && !UsesPouches()) continue;
            var value = _source.GetShaderParameter(name);
            if (value.VariantType == Variant.Type.Object && value.AsGodotObject() is ViewportTexture or Texture2Drd)
                return true;
        }
        return false;
    }

    private bool UsesPouches() => _source.GetShaderParameter(PouchCoverage).AsSingle() > 0f
        || _source.GetShaderParameter(PouchPatchCount).AsInt32() > 0;
}
