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

    internal readonly record struct PhaseSlices
    {
        private readonly Vector4 _clocks;
        internal Vector4 SliceIndices { get; }

        // Keep all four checkerboard phases on the same STBN time slice per cycle so adjacent
        // half-pixels retain spatial blue-noise anti-correlation in the 2×2 resolve filter.
        internal PhaseSlices(float clock)
            : this(Vector4.Zero, new Vector4(clock, clock, clock, clock)) { }

        private PhaseSlices(Vector4 slices, Vector4 clocks)
        {
            SliceIndices = slices;
            _clocks = clocks;
        }

        internal PhaseSlices Advance(int phase, float clock)
        {
            // Multiple phases can draw during one weather tick. Each visits the complete atlas at its own pace.
            if (_clocks[phase] == clock) return this;
            var slices = SliceIndices;
            var clocks = _clocks;
            slices[phase] = (slices[phase] + 1) % SliceCount;
            clocks[phase] = clock;
            return new(slices, clocks);
        }
    }
}
