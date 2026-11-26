using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal static class CoastalSprayDrawCells
{
    private enum Sheet { Column, PileRing, Mist, FirstDrop, SecondDrop, ThirdDrop, SurgeLeft, SurgeRight, SurgeApron }
    internal const int MaximumSheetsPerCell = (int)Sheet.SurgeApron - (int)Sheet.Mist + 2;
    private const int VectorsPerInstance = 4;

    internal static MultiMesh Build(CoastalImpactCell[] cells, Mesh cutout, Aabb bounds)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var data = new List<Vector4>();
        foreach (var cell in cells)
        {
            if (cell.Kind == CoastalImpactKind.Beach) continue;
            if (cell.Kind == CoastalImpactKind.Pile) Append(data, cell, Sheet.PileRing);
            else
            {
                Append(data, cell, Sheet.Column);
                for (var sheet = Sheet.Mist; sheet <= Sheet.SurgeApron; sheet++) Append(data, cell, sheet);
            }
        }
        var mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true, Mesh = cutout, CustomAabb = bounds, InstanceCount = data.Count / VectorsPerInstance };
        if (data.Count > 0) mesh.Buffer = MemoryMarshal.Cast<Vector4, float>(CollectionsMarshal.AsSpan(data)).ToArray();
        return mesh;
    }

    private static void Append(List<Vector4> data, CoastalImpactCell cell, Sheet sheet)
    {
        var (p, n) = (cell.Position, cell.Outward);
        float seed = Mathf.PosMod(Mathf.Sin(p.Dot(new Vector2(12.9898f, 78.233f))) * 43758.5453f, 1f);
        data.Add(new Vector4(n.Y, 0, n.X, p.X));
        data.Add(new Vector4(0, 1, 0, 0));
        data.Add(new Vector4(-n.X, 0, n.Y, p.Y));
        data.Add(new Vector4(p.X, p.Y, (int)sheet, seed));
    }
}
