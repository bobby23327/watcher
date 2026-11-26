using Godot;
using System;
using System.Threading.Tasks;

public partial class PhysicalAtmosphereTest : AsyncSceneTest
{
    private static readonly Vector3 Noon = new(0.94f, 0.34f, 0f);
    private const int HorizonRow = 12;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Atmosphere lookups require a rendering device.");
        var sky = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/sky.gdshader") };
        var atmosphere = new MaritimeAtmosphere(Root, sky);
        atmosphere.Configure(MaritimeAtmosphereMode.Physical, true, true, 0.5f);
        await Bake(atmosphere);
        CheckSky(sky);
        CheckAerial(sky);
        CheckPalette(atmosphere);
        CheckProbeShader(atmosphere, sky);
        await CheckRefraction();
        atmosphere.Configure(MaritimeAtmosphereMode.Painted, false, false, 0f);
        Require(!atmosphere.UsesPhysicalLook && sky.GetShaderParameter("atmosphere_mode").AsInt32() == 0,
            "Painted atmosphere must stop sampling dynamic lookups.");
        Quit();
    }

    private async Task Bake(MaritimeAtmosphere atmosphere)
    {
        const int RenderDeadline = 12;
        for (int frame = 0; frame < RenderDeadline && !atmosphere.UsesPhysicalLook; frame++)
        {
            atmosphere.Update(Noon.Normalized(), 40f, Vector2.Zero);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        Require(atmosphere.UsesPhysicalLook, "Transmittance, scattering and camera tables did not publish.");
    }

    private static void CheckSky(ShaderMaterial sky)
    {
        using var skyView = Map(sky, "atmosphere_sky_view");
        const int AtLowElevation = 43;
        var sunward = skyView.GetPixel(0, AtLowElevation);
        var antisolar = skyView.GetPixel(skyView.GetWidth() - 1, AtLowElevation);
        GD.Print($"Physical sky sunward {sunward}, antisolar {antisolar}.");
        Require(sunward.R > antisolar.R * 1.2f && antisolar.B > 0f,
            "The sky lookup must retain blue scatter and show a brighter sunward sector.");
    }

    private static void CheckAerial(ShaderMaterial sky)
    {
        using var lookup = Map(sky, "atmosphere_aerial");
        const int MiddleSlice = 12;
        const int AerialSliceHeight = 24;
        var near = lookup.GetPixel(0, HorizonRow);
        var middle = lookup.GetPixel(0, MiddleSlice * AerialSliceHeight + HorizonRow);
        var distant = lookup.GetPixel(0, lookup.GetHeight() - HorizonRow);
        GD.Print($"Air transmittance near {near.A:F4}, middle {middle.A:F4}, distant {distant.A:F4}.");
        Require(Mathf.Abs(near.A - 1f) < 0.005f && near.R < 0.005f
            && near.A > middle.A && middle.A > distant.A && distant.R > near.R,
            "Aerial lookup must start clear and accumulate extinction and in-scattering with distance.");
    }

    private static void CheckPalette(MaritimeAtmosphere atmosphere)
    {
        Color dawn = new("#ffc4ae"), dusk = new("#ffb578");
        Color middle = atmosphere.Palette(dawn, dusk, 0.5f);
        Require(atmosphere.Palette(dawn, dusk, 0f) == dawn && atmosphere.Palette(dawn, dusk, 1f) == dusk
            && middle.G < dawn.G && middle.G > dusk.G,
            "Perceptual interpolation must preserve both authored endpoints and a finite intermediate colour.");
    }

    private static void CheckProbeShader(MaritimeAtmosphere atmosphere, ShaderMaterial sky)
    {
        var original = sky.Shader;
        sky.SetShaderParameter("compositor_clouds", true);
        var lookup = sky.GetShaderParameter("atmosphere_aerial").As<Texture2D>();
        atmosphere.SetAerialCompositorEnabled(true);
        Require(sky.Shader != original && sky.GetShaderParameter("atmosphere_aerial_compositor").AsBool()
            && sky.GetShaderParameter("atmosphere_aerial").As<Texture2D>() == lookup
            && sky.GetShaderParameter("compositor_clouds").AsBool(),
            "The probe shader lost the active weather parameters.");
        atmosphere.SetAerialCompositorEnabled(false);
        Require(sky.Shader == original && sky.GetShaderParameter("atmosphere_aerial").As<Texture2D>() == lookup,
            "Disabling the compositor must recover the original shader with its optical lookup.");
    }

    private async Task CheckRefraction()
    {
        var material = new ShaderMaterial {
            Shader = GD.Load<Shader>("res://tests/physical_atmosphere_disc.gdshader") };
        material.SetShaderParameter("solar_direction", Vector3.Back);
        var view = new SubViewport { Size = new Vector2I(160, 1), Disable3D = true,
            UseHdr2D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Once };
        Root.AddChild(view);
        view.AddChild(new ColorRect { Material = material, Size = view.Size });
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var geometric = view.GetTexture().GetImage();
        var trueDisc = MeasureDisc(geometric);
        material.SetShaderParameter("atmosphere_apparent_disc", true);
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var apparent = view.GetTexture().GetImage();
        var apparentDisc = MeasureDisc(apparent);
        GD.Print($"Centre/width geometric {trueDisc}, refracted {apparentDisc}.");
        Require(apparentDisc.X > trueDisc.X + 20f && apparentDisc.Y < trueDisc.Y,
            "Refraction must raise the disc and compress the vertical extent near the horizon.");
    }

    private static Vector2 MeasureDisc(Image image)
    {
        int first = 0;
        int last = image.GetWidth() - 1;
        while (first < last && image.GetPixel(first, 0).R < 0.5f) first++;
        while (last > first && image.GetPixel(last, 0).R < 0.5f) last--;
        return new Vector2(0.5f * (first + last), last - first + 1);
    }

    private static Image Map(ShaderMaterial sky, string uniform) =>
        sky.GetShaderParameter(uniform).As<Texture2D>().GetImage();

    private static void Require(bool passes, string failure)
    {
        if (!passes) throw new InvalidOperationException(failure);
    }
}
