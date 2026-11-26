using Godot;
using System;
using System.Collections.Generic;

internal sealed class HabitatBatches
{
    private const float TileMeters = 24;
    private readonly Dictionary<(HabitatSpecies Species, Vector2I Tile), List<(Transform3D Pose, Color Data)>> _tiles = [];
    private readonly Dictionary<HabitatSpecies, ArrayMesh> _models = [];
    public void Place(HabitatSpecies species, Transform3D pose, Color data)
    {
        var cell = (Vector2I)(SiteLayout.Horizontal(pose.Origin) / TileMeters).Floor();
        if (!_tiles.TryGetValue((species, cell), out var items)) _tiles.Add((species, cell), items = []);
        items.Add((pose, data));
    }

    public HabitatMotion Build()
    {
        var shader = GD.Load<Shader>("res://world/ecology/specimens.gdshader") ??
            throw new InvalidOperationException("Missing habitat specimen shader.");
        var material = new ShaderMaterial { Shader = shader, ResourceLocalToScene = true };
        var root = new HabitatMotion { Name = "CoastalHabitat", LivingMaterial = material };
        foreach (var ((species, tile), entries) in _tiles)
        {
            var batch = Batch(species, tile, entries);
            batch.MaterialOverride = material;
            root.AddChild(batch);
            batch.Owner = root;
        }
        return root;
    }

    private MultiMeshInstance3D Batch(HabitatSpecies kind, Vector2I tile, List<(Transform3D Pose, Color Data)> entries)
    {
        if (!_models.TryGetValue(kind, out var mesh)) _models.Add(kind, mesh = HabitatSpeciesMesh.Make(kind));
        var multi = new MultiMesh { Mesh = mesh, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true, InstanceCount = entries.Count };
        for (int i = 0; i < entries.Count; i++)
        {
            multi.SetInstanceTransform(i, entries[i].Pose);
            multi.SetInstanceCustomData(i, entries[i].Data);
        }
        var node = new MultiMeshInstance3D { Name = $"{kind}_{tile.X}_{tile.Y}", Multimesh = multi,
            VisibilityRangeEnd = kind == HabitatSpecies.Boulder ? 60 : 32, VisibilityRangeEndMargin = 4,
            ExtraCullMargin = 0.8f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        int motion = kind == HabitatSpecies.Kelp ? 1 : kind is HabitatSpecies.Grass or HabitatSpecies.Heather or HabitatSpecies.Shrub ? 2 : 0;
        node.SetInstanceShaderParameter("motion_kind", motion);
        if (kind == HabitatSpecies.Barnacle) node.SetInstanceShaderParameter("worn_shell", true);
        node.SetInstanceShaderParameter("dry_finish", kind switch { HabitatSpecies.Kelp => 0.14f,
            HabitatSpecies.Mussel or HabitatSpecies.Urchin => 0.33f, _ => 0.82f });
        return node;
    }
}
