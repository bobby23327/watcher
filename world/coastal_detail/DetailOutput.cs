using Godot;
using System;
using System.Collections.Generic;

internal enum DetailLayer { Skirt, Damp, Puddle, Hardware }
internal sealed class CoastPalette
{
    public readonly ArrayMesh[] Models = new ArrayMesh[Enum.GetValues<Sculpture>().Length];
    public readonly ShaderMaterial Sculpted = Material("sculpture");
    public readonly ShaderMaterial Sediment = Material("contact"), Damp = Material("contact"), Water = Material("contact");

    public CoastPalette()
    {
        foreach (var kind in Enum.GetValues<Sculpture>()) Models[(int)kind] = CoastSculptures.Make(kind);
        Damp.SetShaderParameter("capillary", true);
        Water.SetShaderParameter("pool", true);
        Damp.RenderPriority = 1;
        Water.RenderPriority = 2;
    }

    private static ShaderMaterial Material(string name)
    {
        var path = $"res://world/coastal_detail/{name}.gdshader";
        var shader = GD.Load<Shader>(path) ?? throw new InvalidOperationException($"Missing shader {path}.");
        return new() { Shader = shader };
    }

    public void Weather(WatchStation.SeaState state)
    {
        float wet = state == WatchStation.SeaState.Squall ? 1 : 0;
        foreach (var material in new[] { Sculpted, Sediment, Damp, Water }) material.SetShaderParameter("rain", wet);
        Sculpted.SetShaderParameter("current", state switch
        {
            WatchStation.SeaState.Squall => 1f,
            WatchStation.SeaState.DeadCalm => 0f,
            _ => 0.28f
        });
    }

    public ShaderMaterial For(DetailLayer layer) => layer switch
    {
        DetailLayer.Damp => Damp,
        DetailLayer.Puddle => Water,
        DetailLayer.Hardware => Sculpted,
        _ => Sediment
    };
}

internal sealed class DetailOutput
{
    private const float TileWidth = 12f, NearRange = 27f, ContactRange = 48f;
    private readonly Dictionary<(Vector2I, Sculpture), List<Transform3D>> _instances = new();
    private readonly Dictionary<(Vector2I, DetailLayer), DetailSurface> _surfaces = new();
    private static Vector2I Cell(Vector3 p) => new(Mathf.FloorToInt(p.X / TileWidth), Mathf.FloorToInt(p.Z / TileWidth));

    public DetailSurface Surface(DetailLayer layer, Vector3 p)
    {
        var key = (Cell(p), layer);
        if (!_surfaces.TryGetValue(key, out var result)) _surfaces[key] = result = new();
        return result;
    }

    public void Place(Sculpture kind, Vector3 p, Vector3 normal, Vector3 scale, float twist = 0)
    {
        var reference = Mathf.Abs(normal.Y) < 0.9f ? Vector3.Down : Vector3.Back;
        var x = normal.Cross(reference).Normalized().Rotated(normal, twist);
        var basis = new Basis(x * scale.X, normal * scale.Y, x.Cross(normal) * scale.Z);
        var key = (Cell(p), kind);
        if (!_instances.TryGetValue(key, out var list)) _instances[key] = list = new();
        list.Add(new(basis, p));
    }

    public void Wire(Vector3 a, Vector3 b, float radius, Color color)
    {
        const int wireFacets = 6;
        var axis = (b - a).Normalized();
        if (axis.IsZeroApprox()) return;
        var u = axis.Cross(Mathf.Abs(axis.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized() * radius;
        var v = axis.Cross(u);
        Vector3 Rim(int i) => u * Mathf.Cos(i * Mathf.Tau / wireFacets) + v * Mathf.Sin(i * Mathf.Tau / wireFacets);
        var mesh = Surface(DetailLayer.Hardware, a);
        for (int i = 0; i < wireFacets; i++)
        {
            var r = Rim(i); var s = Rim(i + 1);
            mesh.Quad(a + r, a + s, b + s, b + r, color, color, color, color, r + s);
        }
    }

    public Node3D Build(CoastPalette palette)
    {
        var output = new Node3D();
        foreach (var ((cell, layer), surface) in _surfaces)
        {
            if (surface.Empty) continue;
            var node = new MeshInstance3D
            {
                Name = $"{layer}_{cell.X}_{cell.Y}",
                Mesh = surface.Build(),
                MaterialOverride = palette.For(layer),
                VisibilityRangeEnd = ContactRange
            };
            if (layer != DetailLayer.Hardware) node.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            SetRangeMargin(node);
            output.AddChild(node);
        }
        foreach (var ((cell, kind), placements) in _instances)
            AddBatch(output, palette, cell, kind, placements);
        return output;
    }

    private static void SetRangeMargin(GeometryInstance3D node)
    {
        node.VisibilityRangeEndMargin = 4;
        node.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled;
    }

    private static void AddBatch(Node3D root, CoastPalette palette, Vector2I cell, Sculpture kind, List<Transform3D> placements)
    {
        var multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = palette.Models[(int)kind],
            InstanceCount = placements.Count
        };
        for (int i = 0; i < placements.Count; i++) multi.SetInstanceTransform(i, placements[i]);
        var node = new MultiMeshInstance3D
        {
            Name = $"{kind}_{cell.X}_{cell.Y}",
            Multimesh = multi,
            MaterialOverride = palette.Sculpted,
            VisibilityRangeEnd = NearRange
        };
        node.SetInstanceShaderParameter("kelp", kind == Sculpture.Kelp);
        node.SetInstanceShaderParameter("rough_finish", kind switch
        {
            Sculpture.Kelp => 0.27f,
            Sculpture.Rivet => 0.42f,
            Sculpture.Moss => 0.9f,
            _ => 0.66f
        });
        node.SetInstanceShaderParameter("metal_finish", kind == Sculpture.Rivet ? 0.66f : 0f);
        SetRangeMargin(node);
        root.AddChild(node);
    }
}
