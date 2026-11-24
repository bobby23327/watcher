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
    private sealed class Receiver(GeometryInstance3D mesh)
    {
        public readonly Vector3 LocalCenter = mesh.GetAabb().GetCenter();
        private RainWater _local;
        private Vector2? _presentedGround;
        private Vector4 _presentedWalls;

        public RainWater WaterAt(AirConditions air, AirConditions station, float seconds,
            RainWater previous, RainWater current)
        {
            if (_local == null)
            {
                if (air == station) return current;
                _local = new();
                _local.CopyFrom(previous);
            }
            _local.Advance(air, seconds);
            if (!_local.Matches(current)) return _local;
            _local = null;
            return current;
        }

        public void Present(RainWater water)
        {
            var ground = new Vector2(water.Ground, water.Pool);
            if (_presentedGround == ground && _presentedWalls == water.Walls) return;
            mesh.SetInstanceShaderParameter(Ground, ground);
            mesh.SetInstanceShaderParameter(Walls, water.Walls);
            _presentedGround = ground;
            _presentedWalls = water.Walls;
        }
    }

    private readonly Dictionary<GeometryInstance3D, Receiver> _receivers = new();
    private readonly Shader _harbourShader = GD.Load<Shader>("res://world/weather/rain_surfaces/harbour_finish.gdshader");

    internal void Register(GeometryInstance3D geometry, bool harbour)
    {
        if (geometry.MaterialOverride != null)
        {
            if (AcceptsRain(geometry.MaterialOverride)) RegisterSurface(geometry);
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
            if (AcceptsRain(material)) RegisterSurface(mesh);
        }
    }

    private void RegisterSurface(GeometryInstance3D geometry)
    {
        if (!_receivers.ContainsKey(geometry)) _receivers.Add(geometry, new(geometry));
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

    internal void Advance(AirConditions station, float seconds, RainWater previous, RainWater current,
        Func<Vector3, AirConditions> sampleAt)
    {
        foreach (var (mesh, receiver) in _receivers)
        {
            var air = sampleAt?.Invoke(mesh.ToGlobal(receiver.LocalCenter)) ?? station;
            receiver.Present(receiver.WaterAt(air, station, seconds, previous, current));
        }
    }
}
