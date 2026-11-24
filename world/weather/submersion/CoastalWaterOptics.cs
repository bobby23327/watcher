using Godot;

[GlobalClass]
public partial class CoastalWaterOptics : Resource
{
    public const float DecimalExtinction = 2.302585f;
    public const float SquallSightFactor = 0.72f;
    public static readonly Color ShallowAmbient = new Color("#9cc5bd");
    public static readonly Color DeepAmbient = new Color("#6295a7");
    private static readonly Shader BackgroundShader = GD.Load<Shader>("res://world/weather/submersion/water_background.gdshader");
    private static readonly StringName ScatterColor = "scatter_color";
    [ExportGroup("Visibility at ten percent contrast")]
    [Export(PropertyHint.Range, "1.0,120.0,0.5,suffix:m")]
    public float ShallowVisibility { get; set; } = 45.0f;
    [Export(PropertyHint.Range, "1.0,100.0,0.5,suffix:m")]
    public float DeepVisibility { get; set; } = 21.0f;
    [Export(PropertyHint.Range, "1.0,80.0,0.5,suffix:m")]
    public float DepthScale { get; set; } = 13.0f;
    [Export]
    public Color ShallowScatter { get; set; } = new Color("#567c7b");
    [Export]
    public Color DeepScatter { get; set; } = new Color("#203945");
    [Export]
    public Color AnomalyScatter { get; set; } = new Color("#3b4659");

    public Godot.Environment MakeCameraEnvironment(Godot.Environment air)
    {
        var water = (Godot.Environment)air.Duplicate(false);
        // The far field already is the fog's limiting radiance. Drawing it directly also covers the first frame of a dive.
        var backdrop = new ShaderMaterial { Shader = BackgroundShader };
        backdrop.SetShaderParameter(ScatterColor, ShallowScatter);
        water.BackgroundMode = Godot.Environment.BGMode.Sky;
        water.Sky = new Sky { SkyMaterial = backdrop, RadianceSize = Sky.RadianceSizeEnum.Size32 };
        water.BackgroundColor = ShallowScatter;
        water.AmbientLightSource = Godot.Environment.AmbientSource.Color;
        water.AmbientLightSkyContribution = 0.0f;
        water.ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled;
        water.SsrEnabled = false;
        water.FogEnabled = true;
        water.FogMode = Godot.Environment.FogModeEnum.Exponential;
        water.FogAerialPerspective = 0.0f;
        water.FogSkyAffect = 0.0f;
        water.FogSunScatter = 0.0f;
        water.FogHeightDensity = 0.0f;
        water.VolumetricFogEnabled = false;
        return water;
    }

    public void Apply(Godot.Environment water, Godot.Environment air, float depth, Vector2 weatherMix)
    {
        var depthWeight = 1.0f - Mathf.Exp(-depth / DepthScale);
        var reach = Mathf.Lerp(ShallowVisibility, DeepVisibility, depthWeight);
        var visibility = reach * Mathf.Lerp(1.0f, SquallSightFactor, weatherMix.X);
        var tint = ShallowScatter.Lerp(DeepScatter, depthWeight);
        tint = tint.Lerp(AnomalyScatter, weatherMix.Y * 0.42f);
        var illumination = Mathf.Clamp(air.AmbientLightEnergy, 0.12f, 1.4f);
        water.FogDensity = DecimalExtinction / visibility;
        water.FogLightColor = tint;
        water.FogLightEnergy = illumination;
        if (water.BackgroundColor != tint)
        {
            ((ShaderMaterial)water.Sky.SkyMaterial).SetShaderParameter(ScatterColor, tint);
            water.BackgroundColor = tint;
        }
        water.BackgroundEnergyMultiplier = illumination;
        water.AmbientLightColor = ShallowAmbient.Lerp(DeepAmbient, depthWeight);
        water.AmbientLightEnergy = illumination * Mathf.Lerp(1.12f, 0.72f, depthWeight);
        water.TonemapExposure = air.TonemapExposure;
        if (water.TonemapMode != air.TonemapMode)
            water.TonemapMode = air.TonemapMode;
        if (water.AdjustmentEnabled != air.AdjustmentEnabled)
            water.AdjustmentEnabled = air.AdjustmentEnabled;
    }
}
