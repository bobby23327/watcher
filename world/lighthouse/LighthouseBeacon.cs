using Godot;
using System;
using SeaState = WatchStation.SeaState;

[GlobalClass]
public partial class LighthouseBeacon : Node3D, IEnvironmentPlayback
{
    public enum OpticalFilter
    {
        Amber,
        Ultraviolet,
        Infrared,
    }

    [Signal]
    public delegate void PowerChangedEventHandler(bool enabled);

    [Signal]
    public delegate void FilterChangedEventHandler(OpticalFilter opticalFilter);

    public static readonly Godot.Collections.Array<Color> FilterColors = new() { new Color("#fff0c2"), new Color("#8780ff"), new Color("#f24837") };
    public static readonly Color UnlitGlass = new Color("#7eaaa7");
    public const string CrystalMaterial = "Prismatic flint glass";
    public const string WickMaterial = "Beacon filament";
    private const float PrismSurfaceAlpha = 0.24f;
    private const float PrismScatterEnergy = 0.06f;
    private const float IncandescentWickEnergy = 7.0f;
    private const float SpillSkirtWeight = 0.48f;
    private const float DaylightSpillFraction = 0.45f;
    private const float NightContrastSunHeight = -0.16f;
    private const float DayContrastSunHeight = 0.25f;
    private static readonly StringName DaylightParameter = "daylight";
    [Export]
    public Shader ArcFilamentShader { get; set; }
    [Export(PropertyHint.Range, "0.0,12.0,0.1,suffix:rpm")]
    public float RotationsPerMinute { get; set; } = 2.2f;
    [Export(PropertyHint.Range, "0.1,40.0,0.1,suffix:s")]
    public float WeatherTransitionSeconds { get; set; } = 5.5f;
    private bool _powered = true;
    [Export]
    public bool Powered
    {
        get => _powered;
        set
        {
            if (_powered == value)
                return;
            _powered = value;
            if (IsNodeReady())
            {
                ApplyOptics();
            }
            EmitSignal(SignalName.PowerChanged, value);
        }
    }
    private OpticalFilter _currentOpticalFilter = OpticalFilter.Amber;
    [Export]
    public OpticalFilter CurrentOpticalFilter
    {
        get => _currentOpticalFilter;
        set
        {
            if (!Enum.IsDefined(typeof(OpticalFilter), value))
                throw new InvalidOperationException("Unknown lighthouse optical filter.");
            if (_currentOpticalFilter == value)
                return;
            _currentOpticalFilter = value;
            if (IsNodeReady())
            {
                ApplyOptics();
            }
            EmitSignal(SignalName.FilterChanged, (int)value);
        }
    }
    private MeshInstance3D _beam;
    private MeshInstance3D _aperture;
    private ShaderMaterial _apertureMaterial;
    private MarineFog _marineFog;
    private ShaderMaterial _beamMaterial;
    internal ShaderMaterial BeamScattering => _beamMaterial;
    internal void SetOffshoreHandoff(bool active) => _beamMaterial.SetShaderParameter("offshore_handoff", active);
    private LanternWindowTransmission _window;
    private SpotLight3D _projector;
    private SpotLight3D _lensExit;
    private SpotLight3D _lowerSpill;
    private float _nightSpillEnergy;
    private OmniLight3D _chamberLight;
    private StandardMaterial3D _crystal;
    private ShaderMaterial _wick;
    private Vector2 _atmosphere = Vector2.Zero;
    private SeaState _weather = SeaState.BlueHour;
    private Tween _weatherTransition;
    private float _environmentRate = 1;
    public float EnvironmentRate
    {
        set
        {
            _environmentRate = value;
            if (_weatherTransition?.IsValid() == true) _weatherTransition.SetSpeedScale(value);
        }
    }
    private float _volumetricReach = -1.0f;
    private bool _supportsVolumetricFog;

    public override void _Ready()
    {
        _beam = GetNode<MeshInstance3D>("%Beam");
        _beamMaterial = _beam.MaterialOverride as ShaderMaterial
            ?? throw new InvalidOperationException("The beam requires its scattering material.");
        _marineFog = GetNode<MarineFog>("%MarineFog");
        _projector = GetNode<SpotLight3D>("%Projector");
        BindBeamOptics();
        _lensExit = GetNode<SpotLight3D>("%LensExit");
        _lowerSpill = GetNode<SpotLight3D>("%LowerSpill");
        _nightSpillEnergy = _lowerSpill.LightEnergy;
        _chamberLight = GetNode<OmniLight3D>("%ChamberLight");
        _supportsVolumetricFog = RenderingServer.GetCurrentRenderingMethod() == "forward_plus";
        BindOpticalSurfaces();
        ApplyOptics();
        ApplySolarDaylight(_daylight);
        ScatterLight(_weather.AtmosphereBlend());
    }

    private void BindOpticalSurfaces()
    {
        var surfaces = GetNode<Node3D>("%PrismAssembly").FindChildren("*", "MeshInstance3D", true, false);
        if (surfaces.Count != 1)
            throw new InvalidOperationException("The Fresnel rotor must supply one authored optical mesh.");
        var prismMesh = (MeshInstance3D)surfaces[0];
        for (int index = 0; index < prismMesh.Mesh.GetSurfaceCount(); index++)
        {
            BindMaterial(prismMesh, index);
        }
        if (_crystal == null || _wick == null)
            throw new InvalidOperationException("The rotor requires both cut glass and an arc-lamp filament.");
    }

    private void BindBeamOptics()
    {
        _aperture = GetNode<MeshInstance3D>("%LensAperture");
        _apertureMaterial = _aperture.MaterialOverride as ShaderMaterial
            ?? throw new InvalidOperationException("The lens aperture requires its directional radiance material.");
        var hull = _beam.Mesh as CylinderMesh
            ?? throw new InvalidOperationException("The beam requires a closed tapered optical envelope.");
        if (hull.TopRadius <= 0 || hull.BottomRadius < hull.TopRadius || hull.Height <= 0)
            throw new InvalidOperationException("The beam envelope must widen from a nonzero lens aperture.");
        var centeredHull = new Transform3D(new Basis(Vector3.Right, Mathf.Pi * 0.5f), Vector3.Forward * (hull.Height * 0.5f));
        _beam.Transform = _projector.Transform * centeredHull;
        _beamMaterial.SetShaderParameter("beam_shape", new Vector3(hull.TopRadius, hull.BottomRadius, hull.Height));
        _beamMaterial.SetShaderParameter("projector_attenuation", _projector.SpotAttenuation);
        _beamMaterial.SetShaderParameter("projector_range", _projector.SpotRange);
        if (_projector.DistanceFadeEnabled)
            _beamMaterial.SetShaderParameter("projector_view_fade",
                new Vector2(_projector.DistanceFadeBegin, _projector.DistanceFadeBegin + _projector.DistanceFadeLength));
        _marineFog.BindBeam(_beamMaterial);
        _window = new LanternWindowTransmission(GetNode<MeshInstance3D>("../LanternRoom/WindowUprights"),
            _projector, _beamMaterial, hull);
        _window.Update();
    }

    public Error SetWeather(SeaState state)
    {
        if (!Enum.IsDefined(state))
            return Error.InvalidParameter;
        if (state == _weather)
            return Error.Ok;
        _weather = state;
        if (IsNodeReady())
        {
            TransitionAtmosphere(state.AtmosphereBlend());
        }
        return Error.Ok;
    }

    private void TransitionAtmosphere(Vector2 target)
    {
        if (_weatherTransition != null)
        {
            _weatherTransition.Kill();
        }
        _weatherTransition = CreateTween().SetSpeedScale(_environmentRate).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        _weatherTransition.TweenMethod(Callable.From<Vector2>(ScatterLight), _atmosphere, target, WeatherTransitionSeconds);
    }

    private void ScatterLight(Vector2 blend)
    {
        _atmosphere = blend;
        _beamMaterial.SetShaderParameter("marine_air", blend);
        _marineFog.SetWeatherBlend(blend);
    }

    public override void _Process(double deltaSeconds)
    {
        UpdateBeamReach();
        float delta = (float)deltaSeconds * _environmentRate;
        if (Powered)
        {
            RotateY(Mathf.Tau * RotationsPerMinute * delta / 60.0f);
            _window.Update();
        }
    }

    private void UpdateBeamReach()
    {
        var environment = GetViewport().GetCamera3D()?.Environment ?? GetWorld3D().Environment;
        float reach = _supportsVolumetricFog && environment?.VolumetricFogEnabled == true
            ? environment.VolumetricFogLength : 0.0f;
        if (_volumetricReach == reach)
            return;
        _volumetricReach = reach;
        _beamMaterial.SetShaderParameter("volumetric_reach", reach);
    }

    private void BindMaterial(MeshInstance3D prisms, int index)
    {
        var original = prisms.GetActiveMaterial(index) as StandardMaterial3D;
        if (original == null)
            return;
        if (original.ResourceName == CrystalMaterial)
        {
            _crystal = (StandardMaterial3D)original.Duplicate();
            _crystal.Metallic = 0.0f;
            _crystal.AlbedoColor = new Color(_crystal.AlbedoColor, PrismSurfaceAlpha);
            prisms.SetSurfaceOverrideMaterial(index, _crystal);
        }
        else if (original.ResourceName == WickMaterial)
        {
            _wick = new ShaderMaterial
            {
                Shader = ArcFilamentShader ?? throw new InvalidOperationException("The lamp requires its arc emission shader.")
            };
            prisms.SetSurfaceOverrideMaterial(index, _wick);
        }
    }

    private void ApplyOptics()
    {
        var color = FilterColors[(int)CurrentOpticalFilter];
        _beam.Visible = Powered;
        _aperture.Visible = Powered;
        _apertureMaterial.SetShaderParameter("optical_tint", color);
        _projector.Visible = Powered;
        _lensExit.Visible = Powered;
        _chamberLight.Visible = Powered;
        var skirt = CurrentOpticalFilter == OpticalFilter.Amber ? new Color("#f29930") : color.Darkened(0.15f);
        _projector.LightColor = CurrentOpticalFilter == OpticalFilter.Amber ? color.Lerp(skirt, 0.38f) : color;
        _lowerSpill.LightColor = color.Lerp(skirt, SpillSkirtWeight);
        _lensExit.LightColor = color.Lerp(skirt, 0.24f);
        _chamberLight.LightColor = color;
        _beamMaterial.SetShaderParameter("beam_color", color);
        _beamMaterial.SetShaderParameter("skirt_color", skirt);
        var prism = UnlitGlass.Darkened(0.48f).Lerp(color.Darkened(0.54f), 0.28f);
        TintPrism(prism);
        _wick.SetShaderParameter("arc_tint", color);
        _wick.SetShaderParameter("arc_radiance", Powered ? IncandescentWickEnergy : 0.0f);
    }

    public void SetSolarAltitude(float altitude) => SetExteriorDaylight(altitude, 1f);

    internal void SetExteriorDaylight(float altitude, float skyTransmission)
    {
        if (!float.IsFinite(altitude) || altitude < -1f || altitude > 1f)
            throw new ArgumentOutOfRangeException(nameof(altitude));
        if (!float.IsFinite(skyTransmission) || skyTransmission is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(skyTransmission));
        float daylight = skyTransmission * Mathf.SmoothStep(NightContrastSunHeight, DayContrastSunHeight, altitude);
        if (_daylight == daylight) return;
        _daylight = daylight;
        ApplySolarDaylight(daylight);
    }

    private void ApplySolarDaylight(float daylight)
    {
        _lowerSpill.LightEnergy = _nightSpillEnergy * Mathf.Lerp(1.0f, DaylightSpillFraction, daylight);
        _beamMaterial.SetShaderParameter(DaylightParameter, daylight);
        _apertureMaterial.SetShaderParameter(DaylightParameter, daylight);
    }

    private void TintPrism(Color tint)
    {
        _crystal.EmissionEnabled = Powered;
        _crystal.Emission = tint;
        _crystal.EmissionEnergyMultiplier = PrismScatterEnergy;
        _crystal.AlbedoColor = new Color(Powered ? tint : UnlitGlass, PrismSurfaceAlpha);
    }
}
