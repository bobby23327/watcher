using Godot;
using System;
using System.Collections.Generic;

public partial class StationIsland : Node3D
{
    private readonly HashSet<ShaderMaterial> _reflectiveStone = new();

    internal void BindStoneReflections(CoastalBathymetry survey)
    {
        ArgumentNullException.ThrowIfNull(survey);
        _reflectiveStone.Clear();
        foreach (MeshInstance3D mesh in FindChildren("*", "MeshInstance3D", true, false))
        {
            if (!mesh.IsInGroup("detail_basalt") && !mesh.IsInGroup("detail_steps") && !mesh.IsInGroup("detail_apron")) continue;
            var material = mesh.MaterialOverride as ShaderMaterial
                ?? throw new InvalidOperationException($"{mesh.GetPath()} requires a reflective stone shader.");
            if (!_reflectiveStone.Add(material)) continue;
            material.SetShaderParameter("stone_terrain", survey.Texture);
            material.SetShaderParameter("coastal_grid", survey.GridMapping);
            material.SetShaderParameter("stone_cell_m", survey.CellMeters);
        }
        SetNotifyTransform(_reflectiveStone.Count > 0);
        if (_reflectiveStone.Count > 0) UpdateStoneFrame();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged && IsInsideTree() && _reflectiveStone.Count > 0)
            UpdateStoneFrame();
    }

    private void UpdateStoneFrame()
    {
        var coastFromWorld = GlobalTransform.AffineInverse();
        foreach (var material in _reflectiveStone)
            material.SetShaderParameter("stone_coast_from_world", coastFromWorld);
    }
}
