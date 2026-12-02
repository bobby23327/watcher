using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class WindowRockSections : Node3D
{
    private const string SectionName = "RenderSections";
    private static readonly NodePath SectionRoot = SectionName;
    internal MeshInstance3D[] Meshes { get; private set; }

    internal static void Attach(MeshInstance3D source, Node3D baked)
    {
        if (source.IsInsideTree())
            throw new InvalidOperationException("Set rock render layers before registering geometry with lights.");
        if (source.Mesh == null || source.MaterialOverride == null || baked.GetChildCount() == 0)
            throw new InvalidOperationException($"Missing rock geometry or material for {source.Name}.");
        var group = new WindowRockSections { Name = SectionName, Meshes = baked.GetChildren().Cast<MeshInstance3D>().ToArray() };
        foreach (var section in group.Meshes)
        {
            section.Layers = source.Layers;
            section.GIMode = source.GIMode;
            section.LodBias = source.LodBias;
            section.MaterialOverride = source.MaterialOverride;
            section.Owner = null;
            baked.RemoveChild(section);
            group.AddChild(section);
        }
        // The surveyed mesh stays visible to world queries and owns the collision and wet surface binding.
        source.Layers = 0;
        source.GIMode = GeometryInstance3D.GIModeEnum.Disabled;
        source.AddChild(group);
    }

    internal void BindSkylight(MeshInstance3D source)
    {
        var chart = source.GetInstanceShaderParameter(TerrainSkylight.ChartParameter);
        foreach (var section in Meshes)
            section.SetInstanceShaderParameter(TerrainSkylight.ChartParameter, chart);
    }

    internal static bool IsRenderSection(MeshInstance3D instance) => instance.GetParent() is WindowRockSections;

    internal static WindowRockSections For(MeshInstance3D source) => source.GetNodeOrNull<WindowRockSections>(SectionRoot);

    internal static IEnumerable<MeshInstance3D> RenderMeshes(MeshInstance3D source)
    {
        if (For(source) is not { } sections)
        {
            yield return source;
            yield break;
        }
        foreach (var section in sections.Meshes) yield return section;
    }
}
