using Godot;
using System;
using System.Linq;

[Tool]
public partial class SeaSkyReflection : Node
{
    private const int Side = 96;
    private const float RefreshSeconds = 0.20f;
    private const float RecenterMeters = 60f;
    private const float SunCutCosine = 0.995f;
    private const float KilometersPerMeter = 0.001f;
    private static readonly StringName Observer = "observer_km";
    private static readonly StringName Lightning = "lightning";
    private static readonly StringName LightningPosition = "lightning_cloud_km";
    private static readonly StringName Blend = "sea_sky_blend";
    private static readonly StringName PreviousMap = "sea_sky_previous";
    private static readonly StringName CurrentMap = "sea_sky_current";
    private static readonly StringName MapBound = "sea_sky_bound";
    private readonly SubViewport[] _maps = new SubViewport[2];
    private ShaderMaterial _source, _pass, _water;
    private StringName[] _inputs;
    private int _latest;
    private bool _valid;
    private float _age, _sampleClock, _sampleFlash;
    private Vector3 _sampleEye, _sampleSun, _sampleFlashPosition;
    private WeatherPreset _samplePreset;

    public void Bind(ShaderMaterial sky, ShaderMaterial water)
    {
        ArgumentNullException.ThrowIfNull(sky);
        ArgumentNullException.ThrowIfNull(water);
        if (sky.Shader == null || water.Shader == null) throw new ArgumentException("Sky and water need their shaders.");
        if (_pass != null) throw new InvalidOperationException("The sea sky reflection already has a source.");
        _source = sky;
        _water = water;
        _pass = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/sea_sky_cache.gdshader") };
        _inputs = _pass.Shader.GetShaderUniformList().Select(input => input.AsGodotDictionary()["name"].AsStringName())
            .Where(name => name != Observer).ToArray();
        for (int i = 0; i < _maps.Length; i++)
        {
            var map = new SubViewport { Name = $"SkyMap{i}", Size = new Vector2I(Side, Side),
                Disable3D = true, UseHdr2D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
            map.AddChild(new ColorRect { Size = map.Size, Material = _pass });
            AddChild(map);
            _maps[i] = map;
        }
    }

    internal void Invalidate() => _valid = false;

    public void Update(Vector3 eye, Vector3 sun, WeatherPreset preset, float cloudClock, float frameSeconds)
    {
        if (_pass == null) throw new InvalidOperationException("Bind the sky before capturing its reflection.");
        if (!eye.IsFinite() || !sun.IsNormalized() || !float.IsFinite(cloudClock) || !(frameSeconds >= 0f && float.IsFinite(frameSeconds)))
            throw new ArgumentException("Sky capture requires a finite observer, unit sun and valid clocks.");
        _age += frameSeconds;
        float flash = _source.GetShaderParameter(Lightning).AsSingle();
        var flashPosition = _source.GetShaderParameter(LightningPosition).AsVector3();
        bool flashChanged = flash != _sampleFlash || (flash > 0f && flashPosition != _sampleFlashPosition);
        bool pausedSeek = cloudClock == _sampleClock && !sun.IsEqualApprox(_sampleSun);
        bool cut = !_valid || preset != _samplePreset || pausedSeek || sun.Dot(_sampleSun) < SunCutCosine
            || eye.DistanceSquaredTo(_sampleEye) > RecenterMeters * RecenterMeters || flashChanged;
        if (cut || (_age >= RefreshSeconds && cloudClock != _sampleClock))
        {
            Publish(eye, cut);
            _sampleEye = eye;
            _sampleSun = sun;
            _sampleFlash = flash;
            _sampleFlashPosition = flashPosition;
            _sampleClock = cloudClock;
            _samplePreset = preset;
            _age = 0;
            _valid = true;
        }
        _water.SetShaderParameter(Blend, Mathf.Min(_age / RefreshSeconds, 1f));
    }

    private void Publish(Vector3 eye, bool cut)
    {
        foreach (var name in _inputs)
            _pass.SetShaderParameter(name, _source.GetShaderParameter(name));
        _pass.SetShaderParameter(Observer, eye * KilometersPerMeter);
        int previous = _latest;
        _latest = 1 - previous;
        _maps[_latest].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _water.SetShaderParameter(PreviousMap, _maps[cut ? _latest : previous].GetTexture());
        _water.SetShaderParameter(CurrentMap, _maps[_latest].GetTexture());
        _water.SetShaderParameter(MapBound, true);
    }
}
