using Godot;
using System;

internal static class SeaInkAssets
{
    internal static Theme Theme => InkUiTheme.BaseTheme;
    internal static Shader ModalInk => InkModalRenderer.LoadModalShader();
    internal static Shader PreviewAperture => InkModalRenderer.LoadApertureShader();

    internal static T Load<T>(string path) where T : Resource => GD.Load<T>(path)
        ?? throw new InvalidOperationException($"Missing UI resource '{path}'.");

    internal static ColorRect Surface(ShaderMaterial material) => new()
    {
        MouseFilter = Control.MouseFilterEnum.Ignore,
        Material = material,
    };
}
