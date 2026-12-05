using Godot;
using System;
using System.Collections.Generic;

internal enum StructureBuild
{
    Near,
    Proxy,
    Collision,
}

internal readonly record struct StructureCollisionPiece(Shape3D Shape, Transform3D Transform);

internal sealed class StructureAssembly(StructureBuild build)
{
    private readonly Dictionary<string, StructureMesh> _sectors = [];
    private readonly List<StructureCollisionPiece> _collision = build == StructureBuild.Collision ? [] : null;

    internal bool Detailed => build == StructureBuild.Near;
    internal bool Proxy => build == StructureBuild.Proxy;
    internal int TriangleCount
    {
        get
        {
            int count = 0;
            foreach (StructureMesh sector in _sectors.Values) count += sector.TriangleCount;
            return count;
        }
    }

    internal StructurePart Part(string name, Vector3 origin = default, Basis? basis = null)
    {
        if (_collision != null) return new StructurePart(null, _collision, new(basis ?? Basis.Identity, origin));
        string sector = Proxy ? "Silhouette" : name;
        if (!_sectors.TryGetValue(sector, out StructureMesh mesh))
            _sectors.Add(sector, mesh = new StructureMesh());
        return new StructurePart(mesh, null, new(basis ?? Basis.Identity, origin));
    }

    internal Node3D Visual(Material material)
    {
        var root = new Node3D { Name = Proxy ? "Proxy" : "Near" };
        foreach (var (name, mesh) in _sectors)
        {
            if (mesh.TriangleCount == 0) continue;
            var instance = new MeshInstance3D { Name = name, Mesh = mesh.Commit(material) };
            if (Proxy) instance.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            root.AddChild(instance);
            instance.Owner = root;
        }
        return root;
    }

    internal StructureCollisionPiece[] CollisionPieces() => _collision?.ToArray() ??
        throw new InvalidOperationException("Collision was not built for this structure.");
}
