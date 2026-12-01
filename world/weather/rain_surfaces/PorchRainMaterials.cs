using Godot;
using System;

internal sealed class PorchRainMaterials(WindowTowerSite site, MeshInstance3D paving,
    Action<MeshInstance3D, int?, Material> replaceFinish)
{
    private const string PavingShader = "res://world/weather/rain_surfaces/porch_paving.gdshader";
    private static readonly StringName Map = "porch_wetness_map";
    private static readonly StringName FromModel = "porch_from_model";
    private static readonly StringName Mapping = "porch_wetness_mapping";
    private Replacement? _pavingReplacement;
    private Replacement? _thresholdReplacement;
    private Node3D _thresholdModel;
    private ShaderMaterial _thresholdFinish;

    private readonly record struct Replacement(MeshInstance3D Mesh, int? Slot, Material Previous, ShaderMaterial Installed)
    {
        internal bool IsInstalled() => GodotObject.IsInstanceValid(Mesh) &&
            (Slot is int slot ? Mesh.GetSurfaceOverrideMaterial(slot) : Mesh.MaterialOverride) == Installed;
    }

    internal void Refresh(ImageTexture texture, Transform3D patchFromWorld, Vector2 mapping)
    {
        if (_pavingReplacement == null) InstallPaving(texture, patchFromWorld, mapping);
        RefreshThreshold(texture, patchFromWorld, mapping);
    }

    private void InstallPaving(ImageTexture texture, Transform3D patchFromWorld, Vector2 mapping)
    {
        if (paving.GetActiveMaterial(0) is not StandardMaterial3D { VertexColorUseAsAlbedo: true, VertexColorIsSrgb: true } source)
            throw new InvalidOperationException("WATCH porch paving requires its authored sRGB vertex colors.");
        var shader = GD.Load<Shader>(PavingShader)
            ?? throw new InvalidOperationException("WATCH porch paving requires its local wet finish shader.");
        var pavingFinish = new ShaderMaterial { Shader = shader, ResourceLocalToScene = true };
        pavingFinish.SetShaderParameter("base_pigment", source.AlbedoColor);
        pavingFinish.SetShaderParameter("base_roughness", source.Roughness);
        pavingFinish.SetShaderParameter("base_specular", source.MetallicSpecular);
        Bind(pavingFinish, patchFromWorld * paving.GlobalTransform, mapping, texture);
        _pavingReplacement = new(paving, null, paving.MaterialOverride, pavingFinish);
        replaceFinish(paving, null, pavingFinish);
    }

    private void RefreshThreshold(ImageTexture texture, Transform3D patchFromWorld, Vector2 mapping)
    {
        var model = site.PorchDetail.GetNodeOrNull<Node3D>(StationDetailModel.ModelName);
        if (_thresholdModel == model) return;
        DisconnectThreshold();
        if (model == null) return;
        var threshold = RequireOnlyMesh(model);
        _thresholdFinish = ResolveThresholdFinish(threshold, ThresholdSlot(threshold));
        Bind(_thresholdFinish, patchFromWorld * threshold.GlobalTransform, mapping, texture);
        _thresholdModel = model;
    }

    private ShaderMaterial ResolveThresholdFinish(MeshInstance3D mesh, int slot)
    {
        var material = mesh.GetActiveMaterial(slot);
        if (material is ShaderMaterial { ResourceLocalToScene: true } local) return local;
        // The first editor import can precede the build that makes the patina post-importer available.
        if (material is not StandardMaterial3D source || !LighthousePatina.TryCreate(source, out var patina))
            throw new InvalidOperationException("WATCH porch threshold requires a localized granite finish.");
        patina.ResourceLocalToScene = true;
        _thresholdReplacement = new(mesh, slot, mesh.GetSurfaceOverrideMaterial(slot), patina);
        replaceFinish(mesh, slot, patina);
        return patina;
    }

    internal void Disconnect()
    {
        DisconnectThreshold();
        if (_pavingReplacement is { } replacement)
        {
            Clear(replacement.Installed);
            if (replacement.IsInstalled())
                replaceFinish(replacement.Mesh, replacement.Slot, replacement.Previous);
        }
        _pavingReplacement = null;
    }

    private void DisconnectThreshold()
    {
        Clear(_thresholdFinish);
        if (_thresholdReplacement is { } threshold && threshold.IsInstalled())
            replaceFinish(threshold.Mesh, threshold.Slot, threshold.Previous);
        _thresholdReplacement = null;
        _thresholdFinish = null;
        _thresholdModel = null;
    }

    private static void Bind(ShaderMaterial material, Transform3D patchFromModel, Vector2 mapping, ImageTexture texture)
    {
        material.SetShaderParameter(FromModel, patchFromModel);
        material.SetShaderParameter(Map, texture);
        material.SetShaderParameter(Mapping, mapping);
    }

    private static void Clear(ShaderMaterial material)
    {
        if (material == null) return;
        material.SetShaderParameter(Mapping, Vector2.Zero);
        material.SetShaderParameter(Map, default(Variant));
    }

    internal static void LocalizeThreshold(Node model)
    {
        var threshold = RequireOnlyMesh(model);
        int slot = ThresholdSlot(threshold);
        if (threshold.GetActiveMaterial(slot) is not ShaderMaterial { ResourceLocalToScene: false } finish) return;
        threshold.SetSurfaceOverrideMaterial(slot, SceneFinish(finish));
    }

    private static ShaderMaterial SceneFinish(ShaderMaterial template)
    {
        var finish = (ShaderMaterial)template.Duplicate();
        finish.ResourceLocalToScene = true;
        return finish;
    }

    internal static MeshInstance3D RequireOnlyMesh(Node model)
    {
        if (model is MeshInstance3D { Mesh: not null } mesh) return mesh;
        var meshes = model.FindChildren("*", nameof(MeshInstance3D), true, false);
        using var storage = (Godot.Collections.Array)meshes;
        return meshes.Count == 1 && meshes[0] is MeshInstance3D { Mesh: not null } child
            ? child : throw new InvalidOperationException($"{model.Name} needs one porch mesh.");
    }

    internal static int ThresholdSlot(MeshInstance3D threshold)
    {
        for (int slot = 0; slot < threshold.Mesh.GetSurfaceCount(); slot++)
            if (threshold.GetActiveMaterial(slot)?.ResourceName == LighthousePatina.DressedGranite) return slot;
        throw new InvalidOperationException("WATCH porch detail is missing its dressed granite threshold.");
    }
}
