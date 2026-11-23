using Godot;
using System;

[GlobalClass]
public partial class LighthouseBeacon : Node3D
{
    public enum OpticalFilter
    {
        Amber,
        Ultraviolet,
        Infrared,
    }

    public enum MarineState
    {
        BlueHour,
        Squall,
        DeadCalm,
    }

    [Signal]
    public delegate void PowerChangedEventHandler(bool enabled);

    [Signal]
    public delegate void FilterChangedEventHandler(OpticalFilter opticalFilter);

    public static readonly Godot.Collections.Array<Color> FilterColors = new() { new Color("#fff0c2"), new Color("#8780ff"), new Color("#f24837") };
    public static readonly Color UnlitGlass = new Color("#7eaaa7");
    public static readonly Color UnlitWick = new Color("#5d5345");
    public const string CrystalMaterial = "Prismatic flint glass";
    public const string WickMaterial = "Beacon filament";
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
    private SpotLight3D _projector;
    private OmniLight3D _chamberLight;
    private StandardMaterial3D _crystal;
    private StandardMaterial3D _wick;
    private Vector2 _atmosphere = Vector2.Zero;
    private MarineState _weather = MarineState.BlueHour;
    private Tween _weatherTransition;

    public override void _Ready()
    {
        _beam = GetNode<MeshInstance3D>("%Beam");
        _projector = GetNode<SpotLight3D>("%Projector");
        _chamberLight = GetNode<OmniLight3D>("%ChamberLight");
        var surfaces = GetNode<Node3D>("%PrismAssembly").FindChildren("*", "MeshInstance3D", true, false);
        if (surfaces.Count != 1)
        {
            RejectOptic("The Fresnel rotor must supply one authored optical mesh.");
            return;
        }
        var prismMesh = (MeshInstance3D)surfaces[0];
        for (int index = 0; index < prismMesh.Mesh.GetSurfaceCount(); index++)
        {
            BindMaterial(prismMesh, index);
        }
        if (_crystal == null || _wick == null)
        {
            RejectOptic("The rotor requires both cut glass and an arc-lamp filament.");
            return;
        }
        ApplyOptics();
        ScatterLight(TargetAtmosphere());
    }

    public Error SetWeather(int mode)
    {
        if (!Enum.IsDefined(typeof(MarineState), mode))
        {
            GD.PushError(string.Format("Unknown marine state for lighthouse scattering: {0}", mode));
            return Error.InvalidParameter;
        }
        if (mode == (int)_weather)
            return Error.Ok;
        _weather = (MarineState)mode;
        if (IsNodeReady())
        {
            TransitionAtmosphere();
        }
        return Error.Ok;
    }

    private Vector2 TargetAtmosphere()
    {
        return new Vector2(_weather == MarineState.Squall ? 1 : 0, _weather == MarineState.DeadCalm ? 1 : 0);
    }

    private void TransitionAtmosphere()
    {
        if (_weatherTransition != null)
        {
            _weatherTransition.Kill();
        }
        _weatherTransition = CreateTween().SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        _weatherTransition.TweenMethod(Callable.From<Vector2>(ScatterLight), _atmosphere, TargetAtmosphere(), WeatherTransitionSeconds);
    }

    private void ScatterLight(Vector2 blend)
    {
        _atmosphere = blend;
        var material = (ShaderMaterial)_beam.MaterialOverride;
        material.SetShaderParameter("marine_air", blend);
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        if (Powered)
        {
            RotateY(Mathf.Tau * RotationsPerMinute * delta / 60.0f);
        }
    }

    private void BindMaterial(MeshInstance3D prisms, int index)
    {
        var original = prisms.GetActiveMaterial(index) as StandardMaterial3D;
        if (original == null || original.ResourceName is not (CrystalMaterial or WickMaterial))
            return;
        var local = (StandardMaterial3D)original.Duplicate();
        prisms.SetSurfaceOverrideMaterial(index, local);
        if (original.ResourceName == CrystalMaterial)
        {
            _crystal = local;
        }
        else
        {
            _wick = local;
        }
    }

    private void RejectOptic(string reason)
    {
        SetProcess(false);
        GD.PushError(reason);
        GetTree().Quit((int)Error.InvalidData);
    }

    private void ApplyOptics()
    {
        var color = FilterColors[(int)CurrentOpticalFilter];
        _beam.Visible = Powered;
        _projector.Visible = Powered;
        _chamberLight.Visible = Powered;
        _projector.LightColor = color;
        var skirt = CurrentOpticalFilter == OpticalFilter.Amber ? new Color("#f29930") : color.Darkened(0.15f);
        GetNode<SpotLight3D>("%LowerSpill").LightColor = skirt;
        _chamberLight.LightColor = color;
        var atmosphericBeam = (ShaderMaterial)_beam.MaterialOverride;
        atmosphericBeam.SetShaderParameter("beam_color", color);
        atmosphericBeam.SetShaderParameter("skirt_color", skirt);
        TintGlass(_crystal, color.Lerp(UnlitGlass, 0.36f), 0.75f, UnlitGlass);
        TintGlass(_wick, color, 2.6f, UnlitWick);
    }

    public void SetSolarAltitude(float altitude)
    {
        var material = (ShaderMaterial)_beam.MaterialOverride;
        material.SetShaderParameter("daylight", Mathf.SmoothStep(-0.16f, 0.25f, altitude));
    }

    private void TintGlass(StandardMaterial3D material, Color tint, float energy, Color dormant)
    {
        material.EmissionEnabled = Powered;
        material.Emission = tint;
        material.EmissionEnergyMultiplier = energy;
        material.AlbedoColor = new Color(Powered ? tint : dormant, material.AlbedoColor.A);
    }
}
