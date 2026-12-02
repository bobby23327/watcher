using Godot;
using System;

[GlobalClass]
public partial class CoastalWaterOptics : Resource
{
    private const float DecimalExtinction = 2.302585f;
    private const float SquallSightFactor = 0.72f;
    private const float AirToWaterIndex = 1f / 1.333f;
    private const float VisibilityLimit = 1.7f;
    private static readonly Vector3 ExtinctionRatios = new(3.8f, 1f, 0.72f);
    public static readonly Color ShallowAmbient = new Color("#9cc5bd");
    public static readonly Color DeepAmbient = new Color("#6295a7");
    private static readonly Shader BackgroundShader = GD.Load<Shader>("res://world/weather/submersion/water_background.gdshader");
    private static readonly StringName ScatterColor = "scatter_color";
    [ExportGroup("Visibility at ten percent contrast")]
    [Export(PropertyHint.Range, "1.0,120.0,0.5,suffix:m")]
    public float ShallowVisibility { get; set; } = 24.0f;
    [Export(PropertyHint.Range, "1.0,100.0,0.5,suffix:m")]
    public float DeepVisibility { get; set; } = 13.0f;
    [Export(PropertyHint.Range, "1.0,80.0,0.5,suffix:m")]
    public float DepthScale { get; set; } = 13.0f;
    [Export]
    public Color ShallowScatter { get; set; } = new Color("#386b87");
    [Export]
    public Color DeepScatter { get; set; } = new Color("#0d1e36");
    [Export]
    public Color AnomalyScatter { get; set; } = new Color("#30384a");

    internal readonly record struct Medium(Vector3 Extinction, Vector3 Scatter, float DownwellingScale)
    {
        internal float FarDistance => VisibilityLimit * DecimalExtinction / Extinction.Y;
    }

    public Godot.Environment MakeCameraEnvironment(Godot.Environment air, bool spectralFog = false)
    {
        var water = (Godot.Environment)air.Duplicate(false);
        water.BackgroundMode = Godot.Environment.BGMode.Color;
        water.BackgroundColor = Colors.Black;
        water.Sky = null;
        if (!spectralFog) SetFallbackSky(water);
        water.AmbientLightSource = Godot.Environment.AmbientSource.Color;
        water.AmbientLightSkyContribution = 0.0f;
        water.ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled;
        water.SsrEnabled = false;
        water.FogEnabled = !spectralFog;
        water.FogMode = Godot.Environment.FogModeEnum.Exponential;
        water.FogAerialPerspective = 0.0f;
        water.FogSkyAffect = 0.0f;
        water.FogSunScatter = 0.0f;
        water.FogHeightDensity = 0.0f;
        water.VolumetricFogEnabled = false;
        water.VolumetricFogDensity = 0f;
        water.VolumetricFogEmission = Colors.Black;
        return water;
    }

    private void SetFallbackSky(Godot.Environment water)
    {
        var backdrop = new ShaderMaterial { Shader = BackgroundShader };
        backdrop.SetShaderParameter(ScatterColor, ShallowScatter);
        water.BackgroundMode = Godot.Environment.BGMode.Sky;
        water.Sky = new Sky { SkyMaterial = backdrop, RadianceSize = Sky.RadianceSizeEnum.Size32 };
        water.BackgroundColor = ShallowScatter;
    }

    internal Medium Apply(Godot.Environment water, Godot.Environment air, float depth, Vector2 weatherMix)
    {
        if (!float.IsFinite(DepthScale) || DepthScale <= 0)
            throw new InvalidOperationException("Water optics needs a positive finite depth scale.");
        var depthWeight = 1.0f - Mathf.Exp(-depth / DepthScale);
        var reach = Mathf.Lerp(ShallowVisibility, DeepVisibility, depthWeight);
        var clarity = Mathf.Lerp(1.0f, SquallSightFactor, weatherMix.X);
        var visibility = reach * clarity;
        if (!float.IsFinite(visibility) || visibility <= 0)
            throw new InvalidOperationException("Water optics needs positive finite visibility.");
        var tint = ShallowScatter.Lerp(DeepScatter, depthWeight);
        tint = tint.Lerp(AnomalyScatter, weatherMix.Y * 0.42f);
        var illumination = Mathf.Clamp(air.AmbientLightEnergy, 0.12f, 1.4f);
        float extinction = DecimalExtinction / visibility;
        if (water.FogEnabled) ApplyFallbackFog(water, tint, illumination, extinction);
        water.AmbientLightColor = ShallowAmbient.Lerp(DeepAmbient, depthWeight);
        water.AmbientLightEnergy = illumination * Mathf.Lerp(1.12f, 0.72f, depthWeight);
        water.TonemapExposure = air.TonemapExposure;
        if (water.TonemapMode != air.TonemapMode)
            water.TonemapMode = air.TonemapMode;
        if (water.AdjustmentEnabled != air.AdjustmentEnabled)
            water.AdjustmentEnabled = air.AdjustmentEnabled;
        return new(ExtinctionRatios * extinction, ScatterRadiance(tint, air.AmbientLightColor, illumination), 1f / clarity);
    }

    private static Vector3 ScatterRadiance(Color tint, Color skyFill, float illumination)
    {
        var sky = LinearRgb(skyFill);
        float peak = Mathf.Max(0.04f, sky[(int)sky.MaxAxisIndex()]);
        var chroma = Vector3.One.Lerp(sky / peak, 0.38f);
        return LinearRgb(tint) * chroma * illumination;
    }

    private static Vector3 LinearRgb(Color color)
    {
        var linear = color.SrgbToLinear();
        return new Vector3(linear.R, linear.G, linear.B);
    }

    private static void ApplyFallbackFog(Godot.Environment water, Color tint, float illumination, float extinction)
    {
        water.FogDensity = extinction;
        water.FogLightColor = tint;
        water.FogLightEnergy = illumination;
        if (water.BackgroundColor != tint)
        {
            ((ShaderMaterial)water.Sky.SkyMaterial).SetShaderParameter(ScatterColor, tint);
            water.BackgroundColor = tint;
        }
        water.BackgroundEnergyMultiplier = illumination;
    }

    internal static (Vector3 Direction, float Energy) RefractedSun(DirectionalLight3D sun)
    {
        var direction = sun.GlobalBasis.Z.Normalized();
        var horizontal = new Vector2(direction.X, direction.Z) * AirToWaterIndex;
        return (new Vector3(horizontal.X, Mathf.Sqrt(1f - horizontal.LengthSquared()), horizontal.Y),
            sun.Visible ? Mathf.Clamp(sun.LightEnergy, 0f, 1f) : 0f);
    }
}
