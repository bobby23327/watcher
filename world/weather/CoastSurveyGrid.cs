using Godot;
using System;

[Tool, GlobalClass]
public partial class CoastSurveyGrid : Resource
{
    [Export] public Vector2I Size { get; set; }
    [Export] public Vector2 CenterMeters { get; set; }
    [Export] public float CellMeters { get; set; }
    internal Rect2 Bounds
    {
        get
        {
            var span = (Vector2)Size * CellMeters;
            return new(CenterMeters - span / 2, span);
        }
    }

    internal void Validate()
    {
        if (Size.X < 2 || Size.Y < 2 || !CenterMeters.IsFinite() || !float.IsFinite(CellMeters) || CellMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(Size), "A survey requires a finite two-dimensional grid and positive spacing.");
    }
}
