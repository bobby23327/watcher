using Godot;
using System;

internal static class SeaInkAssets
{
    private const string Root = "res://game/ui/skin/";
    internal static Theme Theme => Load<Theme>(Root + "sea_ink_theme.tres");
    internal static Shader Brass => Load<Shader>(Root + "etched_brass.gdshader");
    internal static Shader PreviewAperture => Load<Shader>(Root + "ink_aperture.gdshader");
    internal static ShaderMaterial Ink => Load<ShaderMaterial>(Root + "sea_ink_material.tres");

    internal static T Load<T>(string path) where T : Resource => GD.Load<T>(path)
        ?? throw new InvalidOperationException($"Missing sea-ink UI resource '{path}'.");

    internal static ColorRect Surface(ShaderMaterial material) => new()
    {
        MouseFilter = Control.MouseFilterEnum.Ignore,
        Material = material,
    };
}
