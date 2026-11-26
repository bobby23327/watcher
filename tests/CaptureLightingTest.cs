using Godot;
using System;
using System.Threading.Tasks;
using Environment = Godot.Environment;

public partial class CaptureLightingTest : AsyncSceneTest
{
    private static readonly StringName[] Weather = ["sky", "ambient_light_source", "ambient_light_sky_contribution",
        "ambient_light_color", "ambient_light_energy", "background_energy_multiplier", "fog_light_color",
        "fog_light_energy", "fog_sky_affect", "fog_aerial_perspective", "fog_density", "fog_enabled",
        "volumetric_fog_enabled", "volumetric_fog_density"];

    protected override Task RunTest()
    {
        var first = new CaptureLighting();
        var second = new CaptureLighting();
        var day = new Environment { Sky = new Sky(), GlowEnabled = true };
        var a = AddObserver(day);
        var b = AddObserver(day);
        var left = first.GetFor(a);
        var right = second.GetFor(b, false);
        if (left == day || left == right || left.GlowEnabled)
            throw new InvalidOperationException("Reflections must own separate copies with lens effects disabled.");
        for (int frame = 0; frame < 20; frame++)
        {
            float previous = right.FogDensity;
            SetWeather(day, frame);
            if (first.GetFor(a) != left || right.FogDensity != previous)
                throw new InvalidOperationException("Updating one viewport changed the identity or state of another.");
            AssertWeather(day, left, true);
            AssertWeather(day, second.GetFor(b, false), false);
        }
        CheckStableCopy(day, left, first, a);
        CheckExternalChange(day, left, first, a);
        CheckSourceSwitch(first, a, left, day);
        GD.Print("Capture lighting passed across two viewports, source changes, overrides and adjacent floats.");
        Quit();
        return Task.CompletedTask;
    }

    private Camera3D AddObserver(Environment environment)
    {
        var view = new SubViewport { OwnWorld3D = true };
        Root.AddChild(view);
        var camera = new Camera3D { Environment = environment };
        view.AddChild(camera);
        return camera;
    }

    private static void SetWeather(Environment env, int frame)
    {
        float blend = frame / 20f;
        env.AmbientLightSource = frame % 2 == 0 ? Environment.AmbientSource.Color : Environment.AmbientSource.Sky;
        env.AmbientLightColor = new Color(blend, 0.8f, 0.3f, 1);
        env.AmbientLightEnergy = 0.2f + blend;
        env.AmbientLightSkyContribution = 1 - blend;
        env.BackgroundEnergyMultiplier = 0.5f + blend;
        env.FogLightColor = new Color(0.3f, blend, 0.9f, 1);
        env.FogLightEnergy = 1.1f - blend;
        env.FogSkyAffect = blend;
        env.FogAerialPerspective = 1 - blend;
        env.FogDensity = blend * 0.1f;
        env.FogEnabled = frame % 3 != 0;
        env.VolumetricFogEnabled = frame % 4 != 0;
        env.VolumetricFogDensity = blend * 0.05f;
    }

    private static void CheckStableCopy(Environment source, Environment copy, CaptureLighting lighting, Camera3D eye)
    {
        int changes = 0;
        void OnPropertyListChanged() => changes++;
        copy.PropertyListChanged += OnPropertyListChanged;
        for (int i = 0; i < 64; i++) lighting.GetFor(eye);
        if (changes != 0) throw new InvalidOperationException("The static capture reissued property notifications.");
        source.AmbientLightSource = source.AmbientLightSource == Environment.AmbientSource.Color
            ? Environment.AmbientSource.Sky : Environment.AmbientSource.Color;
        lighting.GetFor(eye);
        copy.PropertyListChanged -= OnPropertyListChanged;
        if (changes == 0) throw new InvalidOperationException("Changing the capture light source must update its properties.");
    }

    private static void CheckExternalChange(Environment source, Environment copy, CaptureLighting lighting, Camera3D eye)
    {
        var fog = source.FogLightColor;
        fog.B = 0f;
        source.FogLightColor = fog;
        lighting.GetFor(eye);
        fog.B = BitConverter.Int32BitsToSingle(int.MinValue);
        copy.FogLightColor = fog;
        var altered = source.AmbientLightColor;
        altered.R = MathF.BitIncrement(altered.R);
        copy.AmbientLightColor = altered;
        copy.FogDensity = MathF.BitIncrement(source.FogDensity);
        copy.Sky = null;
        copy.FogEnabled = !source.FogEnabled;
        AssertWeather(source, lighting.GetFor(eye, false), false);
        AssertWeather(source, lighting.GetFor(eye, true), true);
    }

    private static void CheckSourceSwitch(CaptureLighting lighting, Camera3D eye, Environment oldCopy, Environment oldSource)
    {
        eye.Environment = null;
        var fallback = new Environment { FogEnabled = true, Sky = new Sky() };
        eye.GetWorld3D().Environment = fallback;
        var next = lighting.GetFor(eye);
        if (next == oldCopy) throw new InvalidOperationException("Changing the source must replace the capture.");
        AssertWeather(fallback, next, true);
        eye.GetWorld3D().Environment = null;
        eye.GetWorld3D().FallbackEnvironment = null;
        if (lighting.GetFor(eye) != null) throw new InvalidOperationException("No lighting source must clear the capture.");
        eye.GetWorld3D().FallbackEnvironment = fallback;
        AssertWeather(fallback, lighting.GetFor(eye), true);
        eye.Environment = oldSource;
        AssertWeather(oldSource, lighting.GetFor(eye, false), false);
    }

    private static void AssertWeather(Environment source, Environment copy, bool allowVolumetric)
    {
        foreach (var property in Weather)
        {
            Variant expected = property == "volumetric_fog_enabled"
                ? (Variant)(allowVolumetric && source.VolumetricFogEnabled) : source.Get(property);
            Variant actual = copy.Get(property);
            if (!Equal(expected, actual))
                throw new InvalidOperationException($"Capture property {property} differs: expected {expected}, got {actual}.");
        }
    }

    private static bool Equal(Variant a, Variant b)
    {
        if (a.VariantType != b.VariantType) return false;
        if (a.VariantType == Variant.Type.Float)
            return BitConverter.DoubleToInt64Bits(a.AsDouble()) == BitConverter.DoubleToInt64Bits(b.AsDouble());
        if (a.VariantType == Variant.Type.Nil) return true;
        if (a.VariantType == Variant.Type.Object) return a.AsGodotObject() == b.AsGodotObject();
        if (a.VariantType == Variant.Type.Int) return a.AsInt64() == b.AsInt64();
        if (a.VariantType == Variant.Type.Bool) return a.AsBool() == b.AsBool();
        if (a.VariantType != Variant.Type.Color) throw new InvalidOperationException($"Unknown {a.VariantType} property.");
        var x = a.AsColor();
        var y = b.AsColor();
        for (int channel = 0; channel < 4; channel++)
            if (BitConverter.SingleToInt32Bits(x[channel]) != BitConverter.SingleToInt32Bits(y[channel])) return false;
        return true;
    }
}
