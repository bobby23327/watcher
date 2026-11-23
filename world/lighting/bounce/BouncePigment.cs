using Godot;
using System;

internal static class BouncePigment
{
    public static bool TransmitsLight(Material finish)
    {
        if (finish is BaseMaterial3D standard)
            return standard.Transparency != BaseMaterial3D.TransparencyEnum.Disabled;
        return finish is ShaderMaterial shader && shader.Shader.ResourcePath.EndsWith("/lantern_glass.gdshader");
    }

    public static StandardMaterial3D FromFinish(Material finish)
    {
        if (finish is StandardMaterial3D standard)
            return DiffusePigment(standard);
        if (finish is not ShaderMaterial shader)
            throw new InvalidOperationException($"Missing diffuse pigment on surface {finish?.ResourceName}.");
        return shader.Shader.ResourcePath.GetFile() switch
        {
            "plaster.gdshader" => new StandardMaterial3D { AlbedoColor = new Color("#a6a49a") },
            "patina.gdshader" => WeatheredMetal(shader),
            "painted_finish.gdshader" => new StandardMaterial3D
                { AlbedoTexture = shader.GetShaderParameter("pigment_map").As<Texture2D>() },
            _ => throw new InvalidOperationException($"No VoxelGI pigment for {shader.Shader.ResourcePath}.")
        };
    }

    private static StandardMaterial3D DiffusePigment(StandardMaterial3D surface)
    {
        var pigment = surface.AlbedoColor.SrgbToLinear() * (1.0f - surface.Metallic);
        pigment.A = 1.0f;
        return new StandardMaterial3D { AlbedoColor = pigment.LinearToSrgb(), AlbedoTexture = surface.AlbedoTexture };
    }

    private static StandardMaterial3D WeatheredMetal(ShaderMaterial finish)
    {
        var metal = finish.GetShaderParameter("pigment").AsColor().SrgbToLinear();
        var oxide = finish.GetShaderParameter("deposit").AsColor().SrgbToLinear();
        var oxidizedArea = finish.GetShaderParameter("pitting").AsSingle() * 0.5f;
        var diffuseFraction = 1.0f - finish.GetShaderParameter("metalness").AsSingle();
        var diffuse = (metal * diffuseFraction).Lerp(oxide, oxidizedArea);
        return new StandardMaterial3D { AlbedoColor = diffuse.LinearToSrgb() };
    }
}
