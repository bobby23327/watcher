using Godot;
using System;
using System.Collections.Generic;

internal sealed class RainReceivers
{
    private const string Include = "rain_surface.gdshaderinc";
    private static readonly StringName Ground = "rain_ground";
    private static readonly StringName Walls = "rain_walls";
    private readonly Dictionary<Shader, bool> _shaders = new();
    private readonly Dictionary<StandardMaterial3D, ShaderMaterial> _harbourFinishes = new();
    private readonly HashSet<GeometryInstance3D> _receivers = new();
    private readonly Shader _harbourShader = GD.Load<Shader>("res://world/weather/rain_surfaces/harbour_finish.gdshader");

    internal void Register(GeometryInstance3D geometry, bool harbour)
    {
        if (geometry.MaterialOverride != null)
        {
            if (AcceptsRain(geometry.MaterialOverride)) _receivers.Add(geometry);
            return;
        }
        if (geometry is not MeshInstance3D { Mesh: not null } mesh) return;
        for (int i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
        {
            var material = mesh.GetActiveMaterial(i);
            if (harbour && material is StandardMaterial3D standard && Absorbency(standard.ResourceName) is float absorption)
            {
                material = HarbourFinish(standard, absorption);
                mesh.SetSurfaceOverrideMaterial(i, material);
            }
            if (AcceptsRain(material)) _receivers.Add(mesh);
        }
    }

    private bool AcceptsRain(Material material)
    {
        if (material is not ShaderMaterial { Shader: { } shader }) return false;
        if (!_shaders.TryGetValue(shader, out bool supported))
            _shaders.Add(shader, supported = shader.Code.Contains(Include, StringComparison.Ordinal));
        return supported;
    }

    private static float? Absorbency(string surface) => surface switch
    {
        "roof" or "teal" or "hardware" or "red" or "ivory" or "ochre" or "beam" or "brass" or "oxide" => 0.13f,
        "masonry" or "coal" => 0.40f,
        "timber" or "pile" or "crate" or "rope" => 0.51f,
        "canvas" => 0.34f,
        "tire" or "raincoat" => 0.20f,
        _ => null
    };

    private ShaderMaterial HarbourFinish(StandardMaterial3D source, float absorption)
    {
        if (_harbourFinishes.TryGetValue(source, out var finish)) return finish;
        finish = new ShaderMaterial { Shader = _harbourShader, ResourceName = source.ResourceName };
        finish.SetShaderParameter("base_map", source.AlbedoTexture ??
            throw new InvalidOperationException($"Missing harbour pigment on {source.ResourceName}."));
        finish.SetShaderParameter("tint", source.AlbedoColor);
        finish.SetShaderParameter("dry_roughness", source.Roughness);
        finish.SetShaderParameter("metallic", source.Metallic);
        finish.SetShaderParameter("absorbency", absorption);
        _harbourFinishes.Add(source, finish);
        return finish;
    }

    internal void Remove(GeometryInstance3D geometry) => _receivers.Remove(geometry);

    internal void Present(RainWater water)
    {
        var ground = new Vector2(water.Ground, water.Pool);
        foreach (var receiver in _receivers)
        {
            receiver.SetInstanceShaderParameter(Ground, ground);
            receiver.SetInstanceShaderParameter(Walls, water.Walls);
        }
    }
}
