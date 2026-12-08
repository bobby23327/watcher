using Godot;
using System;

public partial class WindowShelf : MeshInstance3D
{
    private const string SectionsName = "SedimentSections";
    [Export] public ArrayMesh SurveyMesh { get; set; }
    [Export] public ConcavePolygonShape3D SurveyCollision { get; set; }

    internal static bool IsRenderSection(MeshInstance3D instance) =>
        instance.GetParent() is Node3D parent && parent.Name == SectionsName && parent.GetParent() is WindowShelf;

    internal static Mesh SurveyGeometry(MeshInstance3D instance) =>
        (instance is WindowShelf shelf ? shelf.SurveyMesh : instance.Mesh)
        ?? throw new InvalidOperationException($"Missing survey mesh on {instance.Name}.");

    public override void _EnterTree()
    {
        if (SurveyMesh == null) throw new InvalidOperationException("The walkable shelf requires the station's surveyed sediment mesh.");
        var sections = GetNode<Node3D>(SectionsName);
        foreach (MeshInstance3D section in sections.GetChildren())
        {
            // Keep the sediment receivers on the material bound by the station and updated by the sea.
            section.MaterialOverride = MaterialOverride;
            section.Layers = Layers;
        }
        GetNode<CollisionShape3D>("WalkableBed/Bathymetry").Shape ??= SurveyCollision ?? SurveyMesh.CreateTrimeshShape();
    }
}
