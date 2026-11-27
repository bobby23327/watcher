using Godot;
using System;
using System.Threading.Tasks;

public partial class OffshoreBeamBoundsTest : AsyncSceneTest
{
    protected override Task RunTest()
    {
        var size = new Vector2I(800, 600);
        CheckBounds("behind", new(-0.5f, 0.5f), new(-0.25f, 0.25f), new(-4f, -2f), size, default);
        CheckBounds("in front", new(-0.5f, 0.5f), new(-0.25f, 0.25f), new(2f, 4f), size, new(299, 261, 202, 78));
        CheckBounds("crosses outside frame", new(2f, 3f), new(-0.25f, 0.25f), new(-1f, 1f), size, default);
        CheckBounds("crosses within frame", new(-0.2f, 0.2f), new(0.5f, 1f), new(-1f, 1f), size, new(0, 449, 800, 151));
        CheckBounds("surrounds eye", new(-0.5f, 0.5f), new(-0.25f, 0.25f), new(-1f, 1f), size, new(Vector2I.Zero, size));
        GD.Print("Offshore beam hull bounds passed.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckBounds(string label, Vector2 x, Vector2 y, Vector2 w, Vector2I size, Rect2I expected)
    {
        Span<Vector4> corners = stackalloc Vector4[8];
        for (int i = 0; i < corners.Length; ++i)
            corners[i] = new(x[i & 1], y[(i >> 1) & 1], 0, w[i >> 2]);
        var bounds = OffshoreBeamGpu.ProjectHullBounds(corners, size);
        if (bounds != expected) throw new InvalidOperationException($"Offshore beam {label}: {bounds} != {expected}.");
    }
}
