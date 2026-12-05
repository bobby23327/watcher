using Godot;
using System;
using System.Collections.Generic;

public enum MaritimeAtmosphereMode
{
    Painted,
    Physical,
}

internal sealed class MaritimeAtmosphere
{
    private static readonly StringName UniformAtmosphereAerial = "atmosphere_aerial";
    private static readonly StringName UniformAtmosphereAerialCompositor = "atmosphere_aerial_compositor";
    private static readonly StringName UniformAtmosphereApparentDisc = "atmosphere_apparent_disc";
    private static readonly StringName UniformAtmosphereMode = "atmosphere_mode";
    private static readonly StringName UniformAtmospherePass = "atmosphere_pass";
    private static readonly StringName UniformAtmospherePerceptualPalette = "atmosphere_perceptual_palette";
    private static readonly StringName UniformAtmosphereRainDirectionality = "atmosphere_rain_directionality";
    private static readonly StringName UniformAtmosphereSkyView = "atmosphere_sky_view";
    private static readonly StringName UniformCompositorClouds = "compositor_clouds";

    private enum Lookup { Transmittance, Multiscatter, SkyView, AerialPerspective }
    private enum BakeState { Pending, Transmittance, Multiscatter, Camera, Ready }

    private readonly record struct Map(SubViewport Viewport, ShaderMaterial Material)
    {
        internal Texture2D Texture => Viewport.GetTexture();
        internal void Request() => Viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    private const string LookupShader = "res://world/weather/atmosphere/lookups.gdshader";
    private const string DefaultSkyShader = "res://world/weather/sky.gdshader";
    private const string CompositedSkyShader = "res://world/weather/sky_composited.gdshader";
    private const string NativeProbeSky = "res://world/weather/atmosphere/sky_probes.gdshader";
    private const float KilometersPerMeter = 0.001f;
    private const float MinEyeAltitudeKm = 0.001f;
    private const float MaxEyeAltitudeKm = 1f;
    private const float SunCosineRefresh = 0.0015f;
    private const float SunCosineCut = 0.04f;
    private const float EyeHeightRefreshKm = 0.015f;
    private const ulong MinimumRefreshFrames = 4;
    private static readonly Vector2I TransmittanceSize = new(160, 48);
    private static readonly Vector2I MultiscatterSize = new(32, 32);
    private static readonly Vector2I SkyViewSize = new(144, 72);
    private static readonly Vector2I AerialSize = new(32, 24 * 24);

    private readonly Node _owner;
    private readonly ShaderMaterial _sky;
    private readonly Shader _initialSky;
    private readonly HashSet<ShaderMaterial> _consumers = new();
    private readonly Texture2D _emptyLookup;
    private Map _transmittance, _multiscatter, _skyView, _aerial;
    private BakeState _state;
    private ulong _lastBakeFrame;
    private float _lastSunCosine;
    private float _lastEyeHeight;
    private MaritimeAtmosphereMode _mode;
    private bool _apparentDisc;
    private bool _perceptualPalette;
    private bool _aerialCompositor;
    private float _rainDirectionality;

    internal MaritimeAtmosphere(Node owner, ShaderMaterial sky)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(sky);
        _owner = owner;
        _sky = sky;
        _initialSky = sky.Shader ?? throw new InvalidOperationException("The weather sky must contain a shader.");
        using var image = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        image.Fill(new Color(0f, 0f, 0f, 1f));
        _emptyLookup = ImageTexture.CreateFromImage(image);
        ApplyTo(sky);
    }

    internal bool UsesPhysicalLook => _mode == MaritimeAtmosphereMode.Physical && _state == BakeState.Ready;
    internal bool UsesAerialCompositor => _aerialCompositor;

    internal Color Palette(Color start, Color end, float weight) =>
        _perceptualPalette ? SolarPalette.Lerp(start, end, weight) : start.Lerp(end, weight);

    internal void SetAerialCompositorEnabled(bool enabled, bool voyageVisibility = false)
    {
        if (enabled)
        {
            if (_aerialCompositor) return;
            if (!voyageVisibility && !UsesPhysicalLook) throw new InvalidOperationException("Opaque aerial perspective requires ready physical lookups.");
            PrepareAerialCompositor();
            CloudShaderSource.Set(_sky, UniformAtmosphereAerialCompositor, true);
        }
        else if (_sky.Shader != _initialSky)
        {
            SetSkyShader(_initialSky);
        }
        else if (_aerialCompositor)
        {
            CloudShaderSource.Set(_sky, UniformAtmosphereAerialCompositor, false);
        }
        _aerialCompositor = enabled;
    }

    internal void PrepareAerialCompositor()
    {
        if (_sky.Shader.ResourcePath is NativeProbeSky or CompositedSkyShader) return;
        if (_sky.Shader.ResourcePath != DefaultSkyShader)
            throw new NotSupportedException("Opaque aerial perspective requires the maritime sky.");
        SetSkyShader(GD.Load<Shader>(NativeProbeSky)
            ?? throw new InvalidOperationException("The native fog probe shader is missing."));
    }

    internal void UseNativeCloudPreview(bool native)
    {
        if (_initialSky.ResourcePath == CompositedSkyShader)
        {
            var shader = native ? GD.Load<Shader>(DefaultSkyShader) : _initialSky;
            if (shader == null) throw new InvalidOperationException("The native cloud shader is missing.");
            if (_sky.Shader != shader) SetSkyShader(shader);
        }
        CloudShaderSource.Set(_sky, UniformCompositorClouds, !native);
        if (!native && _aerialCompositor) CloudShaderSource.Set(_sky, UniformAtmosphereAerialCompositor, true);
    }

    private void SetSkyShader(Shader shader)
    {
        var parameters = new Dictionary<StringName, Variant>();
        foreach (var uniform in shader.GetShaderUniformList())
        {
            var name = uniform.AsGodotDictionary()["name"].AsStringName();
            Variant value = _sky.GetShaderParameter(name);
            if (value.VariantType != Variant.Type.Nil) parameters.Add(name, value);
        }
        _sky.Shader = shader;
        foreach (var (name, value) in parameters)
            using (value) _sky.SetShaderParameter(name, value);
    }

    internal void Configure(MaritimeAtmosphereMode mode, bool apparentDisc, bool perceptualPalette, float rainDirectionality)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (!(rainDirectionality >= 0f && rainDirectionality <= 1f))
            throw new ArgumentOutOfRangeException(nameof(rainDirectionality));
        if (mode == _mode && apparentDisc == _apparentDisc && perceptualPalette == _perceptualPalette
            && rainDirectionality == _rainDirectionality) return;
        _mode = mode;
        _apparentDisc = apparentDisc;
        _perceptualPalette = perceptualPalette;
        _rainDirectionality = rainDirectionality;
        if (_mode != MaritimeAtmosphereMode.Physical) SetAerialCompositorEnabled(false);
        Publish();
    }

    internal void ApplyTo(ShaderMaterial target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (_consumers.Add(target)) Bind(target);
    }

    internal bool Update(Vector3 solarDirection, float eyeHeightMeters, Vector2 weather)
    {
        if (!solarDirection.IsFinite() || !solarDirection.IsNormalized())
            throw new ArgumentOutOfRangeException(nameof(solarDirection));
        if (!float.IsFinite(eyeHeightMeters)) throw new ArgumentOutOfRangeException(nameof(eyeHeightMeters));
        if (!weather.IsFinite() || weather != weather.Clamp(Vector2.Zero, Vector2.One))
            throw new ArgumentOutOfRangeException(nameof(weather));
        if (_mode != MaritimeAtmosphereMode.Physical || RenderingServer.GetRenderingDevice() == null) return false;
        var frame = (ulong)Engine.GetFramesDrawn();
        float heightKm = Mathf.Clamp(eyeHeightMeters * KilometersPerMeter, MinEyeAltitudeKm, MaxEyeAltitudeKm);
        if (_state != BakeState.Ready) return AdvanceBake(frame, heightKm, solarDirection.Y);
        float sunChange = Mathf.Abs(solarDirection.Y - _lastSunCosine);
        bool dirty = sunChange >= SunCosineRefresh || Mathf.Abs(heightKm - _lastEyeHeight) >= EyeHeightRefreshKm;
        if (!dirty || (sunChange < SunCosineCut && frame - _lastBakeFrame < MinimumRefreshFrames)) return false;
        RequestCameraLookup(heightKm, solarDirection.Y, frame);
        return true;
    }

    private bool AdvanceBake(ulong frame, float heightKm, float sunCosine)
    {
        if (_state != BakeState.Pending && frame == _lastBakeFrame) return false;
        switch (_state)
        {
            case BakeState.Pending:
                BuildMaps();
                _transmittance.Request();
                _state = BakeState.Transmittance;
                break;
            case BakeState.Transmittance:
                _multiscatter.Request();
                _state = BakeState.Multiscatter;
                break;
            case BakeState.Multiscatter:
                RequestCameraLookup(heightKm, sunCosine, frame);
                _state = BakeState.Camera;
                break;
            case BakeState.Camera:
                _state = BakeState.Ready;
                Publish();
                return true;
            default:
                throw new InvalidOperationException("Unexpected atmosphere bake stage.");
        }
        _lastBakeFrame = frame;
        return false;
    }

    private void BuildMaps()
    {
        var shader = GD.Load<Shader>(LookupShader) ?? throw new InvalidOperationException("Atmosphere lookup shader is missing.");
        _transmittance = MakeMap(shader, Lookup.Transmittance, TransmittanceSize);
        _multiscatter = MakeMap(shader, Lookup.Multiscatter, MultiscatterSize);
        _skyView = MakeMap(shader, Lookup.SkyView, SkyViewSize);
        _aerial = MakeMap(shader, Lookup.AerialPerspective, AerialSize);
        _multiscatter.Material.SetShaderParameter("sunlight_table", _transmittance.Texture);
        BindCameraInputs(_skyView);
        BindCameraInputs(_aerial);
    }

    private Map MakeMap(Shader shader, Lookup pass, Vector2I size)
    {
        var material = new ShaderMaterial { Shader = shader };
        CloudShaderSource.Set(material, UniformAtmospherePass, (int)pass);
        var viewport = new SubViewport { Name = $"Atmosphere{pass}", Size = size, Disable3D = true,
            UseHdr2D = true, TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        _owner.AddChild(viewport);
        viewport.AddChild(new ColorRect { Size = size, Material = material, MouseFilter = Control.MouseFilterEnum.Ignore });
        return new Map(viewport, material);
    }

    private void BindCameraInputs(Map map)
    {
        map.Material.SetShaderParameter("sunlight_table", _transmittance.Texture);
        map.Material.SetShaderParameter("multiply_scatter_table", _multiscatter.Texture);
    }

    private void RequestCameraLookup(float heightKm, float sunCosine, ulong frame)
    {
        SetView(_skyView, heightKm, sunCosine);
        SetView(_aerial, heightKm, sunCosine);
        _lastEyeHeight = heightKm;
        _lastSunCosine = sunCosine;
        _lastBakeFrame = frame;
    }

    private static void SetView(Map map, float heightKm, float sunCosine)
    {
        map.Material.SetShaderParameter("observer_altitude_km", heightKm);
        map.Material.SetShaderParameter("solar_cosine", sunCosine);
        map.Request();
    }

    private void Publish()
    {
        foreach (var material in _consumers) Bind(material);
    }

    private void Bind(ShaderMaterial material)
    {
        bool physical = UsesPhysicalLook;
        CloudShaderSource.Set(material, UniformAtmosphereMode, (int)(physical ? _mode : MaritimeAtmosphereMode.Painted));
        CloudShaderSource.Set(material, UniformAtmosphereApparentDisc, _apparentDisc);
        CloudShaderSource.Set(material, UniformAtmospherePerceptualPalette, _perceptualPalette);
        CloudShaderSource.Set(material, UniformAtmosphereRainDirectionality, _rainDirectionality);
        CloudShaderSource.Set(material, UniformAtmosphereSkyView, physical ? _skyView.Texture : _emptyLookup);
        CloudShaderSource.Set(material, UniformAtmosphereAerial, physical ? _aerial.Texture : _emptyLookup);
    }
}
