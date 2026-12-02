#if TOOLS
using Godot;
using System;
using System.Linq;
using System.Runtime.InteropServices;

internal sealed class IslandHlodReflection
{
    private const int MetersPerBlock = 2;
    private const float EmptyElevation = -65504f;
    private readonly SeaReflectionRaster _raster = new();

    internal void Add(ArrayMesh mesh) => _raster.Add(mesh.GetFaces(), Transform3D.Identity);

    internal ArrayMesh CreateMesh()
    {
        using var mesh = new MeshBuilder();
        foreach (var region in _raster.PrepareRegions().OrderBy(region => region.Origin.X).ThenBy(region => region.Origin.Y))
            AddRegion(mesh, region);
        return mesh.Commit();
    }

    private static void AddRegion(MeshBuilder mesh, SeaReflectionRaster.Region region)
    {
        // The reflection atlas only needs the highest occupied surface in each patch.
        var elevations = MemoryMarshal.Cast<byte, float>(region.Surface.AsSpan());
        int side = Mathf.RoundToInt(Mathf.Sqrt(elevations.Length));
        if (side * side != elevations.Length || side % MetersPerBlock != 0)
            throw new InvalidOperationException("Reflection source must have divisible square metre cells.");
        for (int z = 0; z < side; z += MetersPerBlock)
        for (int x = 0; x < side; x += MetersPerBlock)
        {
            float y = BlockPeak(elevations, side, x, z);
            if (y > EmptyElevation) AddBlock(mesh, new Vector3(region.Origin.X + x, y, region.Origin.Y + z));
        }
    }

    private static float BlockPeak(Span<float> heights, int side, int x, int z)
    {
        float highest = EmptyElevation;
        for (int row = z; row < z + MetersPerBlock; row++)
        for (int column = x; column < x + MetersPerBlock; column++)
            highest = Math.Max(highest, heights[row * side + column]);
        return highest;
    }

    private static void AddBlock(MeshBuilder mesh, Vector3 origin)
    {
        var east = Vector3.Right * MetersPerBlock;
        var south = Vector3.Back * MetersPerBlock;
        mesh.Quad(origin, origin + south, origin + south + east, origin + east, Colors.White);
    }
}
#endif
