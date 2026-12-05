using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

[GlobalClass]
public partial class TerrainSkylight : Node
{
    internal static readonly StringName ChartParameter = "terrain_skylight_chart";
    private static readonly StringName AtlasParameter = "terrain_skylight_atlas";
    private const string Include = "terrain_skylight.gdshaderinc";

    [Export] public TerrainSkylightData Data { get; set; }
    [Export] public NodePath[] ReceiverRoots { get; set; } = [];
    [Export] public NodePath[] OccluderRoots { get; set; } = [];
    [Export(PropertyHint.Range, "0.1,4,0.05,suffix:m")] public float TexelMeters { get; set; } = 0.5f;
    internal bool Baking { get; set; }
    internal Node3D Terrain => GetParent<Node3D>();

    public override void _Ready()
    {
        if (Baking) return;
        var data = Data ?? throw new InvalidOperationException($"Bake and assign the terrain skylight for {Terrain.SceneFilePath}.");
        ArgumentNullException.ThrowIfNull(data.VisibilityAtlas);
        var receivers = Resolve(ReceiverRoots);
        if (receivers.Length != data.Charts.Count)
            throw new InvalidOperationException($"Skylight receivers have changed for {Terrain.SceneFilePath}. Rebuild {data.ResourcePath}.");
        var materials = new Dictionary<ShaderMaterial, ShaderMaterial>();
        foreach (var receiver in receivers) BindReceiver(receiver, data, materials);
    }

    internal MeshInstance3D[] Resolve(NodePath[] roots)
    {
        var meshes = new HashSet<MeshInstance3D>();
        if (roots.Length == 0) throw new InvalidOperationException($"{GetPath()} requires terrain mesh roots.");
        foreach (var path in roots)
        {
            var branch = Terrain.GetNodeOrNull<Node3D>(path);
            if (branch == null || (branch != Terrain && !Terrain.IsAncestorOf(branch)))
                throw new InvalidOperationException($"Unknown terrain branch {path} in {Terrain.SceneFilePath}.");
            var children = branch.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
                .Where(mesh => !WindowRockSections.IsRenderSection(mesh)).ToArray();
            if (branch is MeshInstance3D mesh) meshes.Add(mesh);
            else if (children.Length == 0) throw new InvalidOperationException($"No meshes under terrain branch {path}.");
            foreach (var child in children) meshes.Add(child);
        }
        return meshes.OrderBy(mesh => Terrain.GetPathTo(mesh).ToString(), StringComparer.Ordinal).ToArray();
    }

    private void BindReceiver(MeshInstance3D receiver, TerrainSkylightData data, Dictionary<ShaderMaterial, ShaderMaterial> materials)
    {
        var path = Terrain.GetPathTo(receiver);
        if (!data.Charts.TryGetValue(path, out var chart) || !chart.HasArea())
            throw new InvalidOperationException($"Missing skylight chart for {path} in {data.ResourcePath}.");
        var mesh = receiver.Mesh ?? throw new InvalidOperationException($"Skylight receiver {path} has no mesh.");
        var finishes = Enumerable.Range(0, mesh.GetSurfaceCount()).Select(receiver.GetActiveMaterial).ToArray();
        if (data.UnwrappedMeshes.TryGetValue(path, out var unwrapped))
        {
            if (unwrapped.GetSurfaceCount() != finishes.Length || !mesh.GetAabb().IsEqualApprox(unwrapped.GetAabb()))
                throw new InvalidOperationException($"Geometry changed for {path}. Rebuild {data.ResourcePath}.");
            receiver.Mesh = unwrapped;
        }
        receiver.SetInstanceShaderParameter(ChartParameter, new Vector4(chart.Position.X, chart.Position.Y, chart.Size.X, chart.Size.Y));
        bool replaced = false;
        if (receiver.MaterialOverride is { } finish)
        {
            var bound = BindMaterial(finish, data.VisibilityAtlas, materials, path);
            receiver.MaterialOverride = bound;
            replaced = !ReferenceEquals(bound, finish);
        }
        else
        {
            for (int i = 0; i < finishes.Length; i++)
            {
                var bound = BindMaterial(finishes[i], data.VisibilityAtlas, materials, path);
                receiver.SetSurfaceOverrideMaterial(i, bound);
                replaced |= !ReferenceEquals(bound, finishes[i]);
            }
        }
        if (replaced) SeaCloudShadows.RefreshActiveReceivers(receiver);
    }

    private static ShaderMaterial BindMaterial(Material finish, Texture2D atlas,
        Dictionary<ShaderMaterial, ShaderMaterial> materials, NodePath path)
    {
        if (finish is not ShaderMaterial { Shader: { } shader } source || !shader.Code.Contains(Include, StringComparison.Ordinal))
            throw new InvalidOperationException($"{path} needs a material that reads {Include}.");
        if (materials.TryGetValue(source, out var bound)) return bound;
        if (source.ResourceLocalToScene)
        {
            bound = source;
        }
        else
        {
            bound = (ShaderMaterial)source.Duplicate();
            // Mark the per-island skylight duplicate scene-local so SeaCloudShadows binds it in place.
            bound.ResourceLocalToScene = true;
        }
        bound.SetShaderParameter(AtlasParameter, atlas);
        materials.Add(source, bound);
        return bound;
    }
}
