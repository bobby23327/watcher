using Godot;
using System.IO;

[GlobalClass]
public partial class IslandHlodProfile : Resource
{
    [Export(PropertyHint.File, "*.scn,*.tscn")] public string MiddleScene { get; set; } = "";
    [Export] public Aabb VisualBounds { get; set; }
    [Export] public float FarErrorMeters { get; set; }
    [Export] public float MiddleErrorMeters { get; set; }

    internal void Validate(string coastId, string farScene)
    {
        ValidateScene(coastId, farScene);
        ValidateScene(coastId, MiddleScene);
        if (farScene == MiddleScene)
            throw new InvalidDataException($"Island {coastId} needs distinct middle and far scenes.");
        if (!VisualBounds.Position.IsFinite() || !VisualBounds.Size.IsFinite() ||
            VisualBounds.Size.X <= 0 || VisualBounds.Size.Y <= 0 || VisualBounds.Size.Z <= 0)
            throw new InvalidDataException($"Island {coastId} needs a finite, nonempty visual bounding box.");
        if (!float.IsFinite(FarErrorMeters) || !float.IsFinite(MiddleErrorMeters) ||
            FarErrorMeters <= 0f || MiddleErrorMeters < 0f || MiddleErrorMeters > FarErrorMeters)
            throw new InvalidDataException($"Island {coastId} needs ordered, finite proxy errors in meters.");
    }

    private static void ValidateScene(string coastId, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("res://", System.StringComparison.Ordinal) ||
            Path.GetExtension(path) is not (".scn" or ".tscn"))
            throw new InvalidDataException($"Invalid HLOD scene for island {coastId}: '{path}'.");
    }
}
