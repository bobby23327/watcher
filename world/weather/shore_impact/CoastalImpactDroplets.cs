using Godot;
using System;

internal sealed class CoastalImpactDroplets : IDisposable
{
    private const int DropsPerCrest = 36;
    private const string AssetRoot = "res://world/weather/shore_impact/";
    private readonly ShaderMaterial _motion;
    private readonly GpuParticles3D _drops;

    internal CoastalImpactDroplets(Surf owner, Texture2D history, Texture2D selection)
    {
        _motion = Material("impact_droplets_process");
        _motion.SetShaderParameter("coastal_spray_history", history);
        _motion.SetShaderParameter("crest_selection", selection);
        _motion.SetShaderParameter("drops_per_crest", DropsPerCrest);
        var beads = Material("impact_droplets");
        beads.RenderPriority = 3;
        _drops = new GpuParticles3D { Name = "ImpactDroplets", Amount = CoastalCrestSelection.Capacity * DropsPerCrest,
            ProcessMaterial = _motion, DrawPass1 = new QuadMesh { Material = beads }, LocalCoords = true,
            FixedFps = 0, Interpolate = false, Explosiveness = 1, Emitting = false, Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityAabb = owner.CustomAabb };
        owner.AddChild(_drops);
    }

    private static ShaderMaterial Material(string shaderName) => new() { Shader = GD.Load<Shader>(AssetRoot + shaderName + ".gdshader")
        ?? throw new InvalidOperationException($"Missing coastal droplet shader {shaderName}.") };

    internal void SetWindField(Texture2D wind)
    {
        _motion.SetShaderParameter("coastal_wind_field", wind);
        _motion.SetShaderParameter("has_local_wind", true);
    }

    internal void Advance(float clock, Vector2 wind, float tide)
    {
        _motion.SetShaderParameter("impact_clock", clock);
        _motion.SetShaderParameter("regional_wind", wind);
        _motion.SetShaderParameter("tide_m", tide);
    }

    internal void PrepareView(Vector3 eye, float activity, uint layers)
    {
        bool visible = activity > 0;
        if (_drops.Emitting != visible) _drops.Emitting = visible;
        if (_drops.Visible != visible) _drops.Visible = visible;
        if (_drops.Layers != layers) _drops.Layers = layers;
        if (!visible) return;
        _motion.SetShaderParameter("coastal_eye", eye);
        _motion.SetShaderParameter("spray_activity", activity);
    }

    public void Dispose() => _drops.QueueFree();
}
