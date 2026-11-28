using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal static class CoastalSprayDrawCells
{
    private enum Sheet { Column, PileRing, Mist, FirstDrop, SecondDrop, ThirdDrop, SurgeLead, SurgeFlank, SurfaceReturn, SurgeVeil }
    internal const int SheetCount = (int)Sheet.SurgeVeil + 1;
    private const int CliffSpumePanel = 5;
    internal const int MaximumSheetsPerCell = (SheetCount - 2 + CliffSpumePanel) * CoastalImpactGpu.SpraySlots;
    private const int VectorsPerInstance = 4;

    internal static MultiMesh Build(CoastalImpactCell[] cells, Mesh cutout, Aabb bounds, bool includeMist = true)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var data = new List<Vector4>();
        foreach (var cell in cells)
        {
            if (cell.Kind == CoastalImpactKind.Beach) continue;
            for (int slot = 0; slot < CoastalImpactGpu.SpraySlots; slot++) AppendStrike(data, cell, slot, includeMist);
        }
        var mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true, Mesh = cutout, CustomAabb = bounds, InstanceCount = data.Count / VectorsPerInstance };
        if (data.Count > 0) mesh.Buffer = MemoryMarshal.Cast<Vector4, float>(CollectionsMarshal.AsSpan(data)).ToArray();
        return mesh;
    }

    private static void AppendStrike(List<Vector4> data, CoastalImpactCell cell, int slot, bool includeMist)
    {
        if (cell.Kind == CoastalImpactKind.Pile)
        {
            Append(data, cell, Sheet.PileRing, slot);
            return;
        }
        // The denser core draws behind the fine sheets from the same rock and birth.
        Append(data, cell, Sheet.Column, slot, CliffSpumePanel);
        for (int panel = 0; panel < CliffSpumePanel; panel++) Append(data, cell, Sheet.Column, slot, panel);
        for (var sheet = Sheet.Mist; sheet <= Sheet.SurgeVeil; sheet++)
        {
            if (sheet == Sheet.SurfaceReturn) continue;
            if (!includeMist && sheet is Sheet.Mist or Sheet.SurgeVeil) continue;
            Append(data, cell, sheet, slot);
        }
    }

    private static void Append(List<Vector4> data, CoastalImpactCell cell, Sheet sheet, int slot, int panel = 0)
    {
        var (p, n) = (cell.Position, cell.Outward);
        data.Add(new Vector4(n.Y, 0, n.X, p.X));
        data.Add(new Vector4(0, 1, 0, 0));
        data.Add(new Vector4(-n.X, 0, n.Y, p.Y));
        data.Add(new Vector4(p.X, p.Y, slot * SheetCount + (int)sheet, panel));
    }
}
