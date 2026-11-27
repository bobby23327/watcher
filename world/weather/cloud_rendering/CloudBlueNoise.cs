using Godot;
using System;

internal static class CloudBlueNoise
{
    internal const int CheckerboardPhases = 4;
    private const int SpatialSide = 32;
    private const int SliceColumns = 8;
    private const int SliceCount = 32;
    private const string AtlasPath = "res://world/weather/cloud_rendering/cloud_blue_noise.png";
    private static Texture2D _atlas;

    internal static Texture2D Atlas => _atlas ??= LoadAtlas();

    private static Texture2D LoadAtlas()
    {
        var texture = GD.Load<Texture2D>(AtlasPath);
        var expected = new Vector2(SpatialSide * SliceColumns, SpatialSide * SliceCount / SliceColumns);
        if (texture == null || texture.GetSize() != expected)
            throw new InvalidOperationException("The cloud blue noise atlas must match the tracing kernel's layout.");
        return texture;
    }

    internal readonly record struct Cursor(int Frame, float Clock)
    {
        internal int Slice => Frame / CheckerboardPhases;

        // A pixel normally gets traced once per checkerboard cycle. Each phase must see the same slice.
        internal Cursor Advance(float clock) => Clock == clock
            ? this
            : new((Frame + 1) % (CheckerboardPhases * SliceCount), clock);
    }
}
