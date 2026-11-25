using Godot;
using System;

[GlobalClass]
public partial class WindSurveyDefinition : Resource
{
    [Export(PropertyHint.File, "*.res")] public string HeightsPath { get; set; }
    [Export] public int GridSide { get; set; }

    internal Image Heights
    {
        get
        {
            var image = GD.Load<Image>(HeightsPath);
            if (image == null || image.GetFormat() != Image.Format.Rh ||
                image.GetWidth() != GridSide || image.GetHeight() != GridSide)
                throw new InvalidOperationException($"{HeightsPath} must contain a {GridSide} by {GridSide} Rh wind survey.");
            return image;
        }
    }

    [Export] public float CellMeters { get; set; }
    [Export] public float SweepRadius { get; set; }
    [Export] public Vector2 ElevationRange { get; set; }
    [Export] public float WakeRadius { get; set; }
    [Export] public float WakeHeight { get; set; }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(HeightsPath) || !HeightsPath.StartsWith("res://", StringComparison.Ordinal) ||
            !HeightsPath.EndsWith(".res", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"{ResourcePath}.HeightsPath requires a Godot image resource path.");
        if (GridSide < 2) throw new ArgumentOutOfRangeException(nameof(GridSide));
        foreach (var value in new[] { CellMeters, SweepRadius, WakeRadius, WakeHeight })
            if (!float.IsFinite(value) || value <= 0)
                throw new InvalidOperationException($"{ResourcePath} requires positive finite cell, sweep and wake dimensions.");
        if (!ElevationRange.IsFinite() || ElevationRange.X >= ElevationRange.Y)
            throw new InvalidOperationException($"{ResourcePath}.ElevationRange requires increasing survey elevations.");
    }
}
