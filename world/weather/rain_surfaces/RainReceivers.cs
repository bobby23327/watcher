using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

internal sealed class RainReceivers
{
    private static readonly StringName AbsorbencyUniform = "absorbency";
    private static readonly StringName BaseMapUniform = "base_map";
    private static readonly StringName DryRoughnessUniform = "dry_roughness";
    private static readonly StringName MetallicUniform = "metallic";
    private static readonly StringName SaltSubstrateUniform = "salt_substrate";
    private static readonly StringName TintUniform = "tint";

    private readonly record struct Replacement(int Slot, Material Previous, ShaderMaterial Installed);
    private static readonly StringName Ground = "rain_ground";
    private static readonly StringName Walls = "rain_walls";
    private readonly HashSet<Shader> _wetShaders;
    private readonly Dictionary<Texture2D, float> _pigments;
    private readonly Dictionary<MeshInstance3D, List<Replacement>> _replacements = new();
    private readonly Dictionary<GeometryInstance3D, (Material Original, ShaderMaterial Installed)> _overrides = new();
    private readonly ConditionalWeakTable<StandardMaterial3D, ShaderMaterial> _finishes = new();
    private sealed class Receiver(GeometryInstance3D mesh)
    {
        private readonly Variant _originalGround = mesh.GetInstanceShaderParameter(Ground);
        private readonly Variant _originalWalls = mesh.GetInstanceShaderParameter(Walls);
        private readonly WindowRockSections _sections = mesh is MeshInstance3D source ? WindowRockSections.For(source) : null;

        public void Restore()
        {
            if (!_presentedGround.HasValue) return;
            RestoreTarget(mesh);
            if (_sections != null)
                foreach (var target in _sections.Meshes) RestoreTarget(target);
        }

        private void RestoreTarget(GeometryInstance3D target)
        {
            using var ground = target.GetInstanceShaderParameter(Ground);
            using var walls = target.GetInstanceShaderParameter(Walls);
            if (ground.AsVector2() == _presentedGround)
                target.SetInstanceShaderParameter(Ground, _originalGround);
            if (walls.AsVector4() == _presentedWalls)
                target.SetInstanceShaderParameter(Walls, _originalWalls);
        }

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
            PresentTarget(mesh, ground, water.Walls);
            if (_sections != null)
                foreach (var target in _sections.Meshes) PresentTarget(target, ground, water.Walls);
            _presentedGround = ground;
            _presentedWalls = water.Walls;
        }

        private void PresentTarget(GeometryInstance3D target, Vector2 ground, Vector4 walls)
        {
            if (_presentedGround != ground) target.SetInstanceShaderParameter(Ground, ground);
            if (!_presentedGround.HasValue || _presentedWalls != walls) target.SetInstanceShaderParameter(Walls, walls);
        }
    }

    private readonly Dictionary<GeometryInstance3D, Receiver> _receivers = new();
    private readonly Shader _conversionShader;

    internal RainReceivers(RainSurfaceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _pigments = profile.IndexPigments();
        _wetShaders = new(profile.WetShaders) { profile.ConvertedFinish };
        if (_wetShaders.Contains(null)) throw new InvalidOperationException("A wet shader reference is missing.");
        _conversionShader = profile.ConvertedFinish;
    }

    internal void Register(GeometryInstance3D geometry)
    {
        HarbourPatina.BindHost(geometry);
        if (geometry.MaterialOverride != null)
        {
            var original = geometry.MaterialOverride;
            if (TryConvert(original, out var wet))
            {
                _overrides.Add(geometry, (original, wet));
                geometry.MaterialOverride = wet;
            }
            if (AcceptsRain(geometry.MaterialOverride)) RegisterSurface(geometry);
            return;
        }
        if (geometry is not MeshInstance3D { Mesh: not null } mesh) return;
        for (int i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
        {
            var material = mesh.GetActiveMaterial(i);
            if (TryConvert(material, out var wet))
            {
                if (!_replacements.TryGetValue(mesh, out var slots)) _replacements.Add(mesh, slots = new());
                slots.Add(new(i, mesh.GetSurfaceOverrideMaterial(i), wet));
                mesh.SetSurfaceOverrideMaterial(i, wet);
                material = wet;
            }
            if (AcceptsRain(material)) RegisterSurface(mesh);
        }
    }

    private void RegisterSurface(GeometryInstance3D geometry)
    {
        if (!_receivers.ContainsKey(geometry)) _receivers.Add(geometry, new(geometry));
    }

    private bool AcceptsRain(Material material) =>
        material is ShaderMaterial shader && _wetShaders.Contains(shader.Shader);

    private bool TryConvert(Material material, out ShaderMaterial wet)
    {
        if (material is StandardMaterial3D { AlbedoTexture: { } texture } standard && _pigments.TryGetValue(texture, out var absorption))
        {
            wet = ConvertFinish(standard, absorption);
            return true;
        }
        wet = default;
        return false;
    }

    private ShaderMaterial ConvertFinish(StandardMaterial3D source, float absorption)
    {
        if (_finishes.TryGetValue(source, out var finish)) return finish;
        finish = new ShaderMaterial { Shader = _conversionShader, ResourceName = source.ResourceName };
        finish.SetShaderParameter(BaseMapUniform, source.AlbedoTexture ??
            throw new InvalidOperationException($"Missing rain finish pigment on {source.ResourceName}."));
        finish.SetShaderParameter(SaltSubstrateUniform, (int)HarbourPatina.Finish(source.AlbedoTexture));
        finish.SetShaderParameter(TintUniform, source.AlbedoColor);
        finish.SetShaderParameter(DryRoughnessUniform, source.Roughness);
        finish.SetShaderParameter(MetallicUniform, source.Metallic);
        finish.SetShaderParameter(AbsorbencyUniform, absorption);
        _finishes.Add(source, finish);
        return finish;
    }

    internal void Remove(GeometryInstance3D geometry)
    {
        if (_receivers.Remove(geometry, out var receiver)) receiver.Restore();
        if (_overrides.Remove(geometry, out var original) && geometry.MaterialOverride == original.Installed)
            geometry.MaterialOverride = original.Original;
        if (geometry is not MeshInstance3D mesh || !_replacements.Remove(mesh, out var slots)) return;
        foreach (var entry in slots)
            if (entry.Slot < mesh.GetSurfaceOverrideMaterialCount() && mesh.GetSurfaceOverrideMaterial(entry.Slot) == entry.Installed)
                mesh.SetSurfaceOverrideMaterial(entry.Slot, entry.Previous);
    }

    internal void Clear()
    {
        foreach (var mesh in new List<GeometryInstance3D>(_receivers.Keys)) Remove(mesh);
        _finishes.Clear();
    }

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
