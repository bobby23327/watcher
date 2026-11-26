using Godot;
using System;

[Tool]
public partial class Spindrift : GpuParticles3D, IEnvironmentPlayback
{
    public const float MaxHeightM = 62.0f;
    public const float MinHeightM = -4.0f;
    public const float MaxSurveyRadiusM = 320.0f;
    private float _environmentRate = 1;
    private GpuParticles3D _spume;
    private uint? _dropletLayers;
    private MeshInstance3D _glazing;
    private Transform3D? _glassPose;
    internal ShaderMaterial SpumeMaterial => (ShaderMaterial)_spume.ProcessMaterial;

    public override void _Ready()
    {
        _spume = GetNode<GpuParticles3D>("Spume");
        var face = (ShaderMaterial)((PrimitiveMesh)_spume.DrawPass1).Material;
        face.SetShaderParameter("particle_lifetime_s", _spume.Lifetime);
    }

    internal void BindGlass(MeshInstance3D glazing)
    {
        if (glazing?.Mesh is not Mesh panes)
            throw new ArgumentException("Spume requires the lantern's surveyed glazing faces.", nameof(glazing));
        SpumePanes.Bind(SpumeMaterial, panes.GetFaces());
        _glazing = glazing;
        _glassPose = null;
    }

    public float EnvironmentRate
    {
        set
        {
            _environmentRate = value;
            if (Visible) SpeedScale = value;
            if (_spume?.Visible == true) _spume.SpeedScale = value;
        }
    }
    public static readonly Godot.Collections.Array<string> SurfaceInputs =
    [
        "wave_clock", "coastal_grid", "coast_from_world", "u_CoastBounds", "u_TideLevel", "u_WaveEnvelope",
        "squall",
        "wave_scale",
        "orbital_steepness",
        "shoreline_extent",
        "offshore_rise_m",
        "crest_front_domain",
        "ocean_wind",
        ..CrossSea.ShaderInputs, ..SpecialSea.ShaderInputs,
        "fft_sea_times",
        "fft_swell_peak_m",
        "swell_shelter_domain",
        "swell_shelter_blend",
        "fft_sea_gains",
        "particle_wave_times",
        "particle_wave_gain"
    ];
    public static readonly Godot.Collections.Array<string> SurfaceTextures = new()
        { "fft_sea_field", "particle_wave_field", "coastal_bed", "shore_distance", "crest_front_field", "swell_shelter_field", "u_BarrierMap", "u_PitWaveSupport", "u_PoolStateMap" };

    public void UpdateFrom(Camera3D observer, ShaderMaterial water, bool sheltered, float meanHeight = 0)
    {
        if (!(water != null && water.Shader != null))
            throw new InvalidOperationException("Breaking spray requires a water shader material.");
        var calm = (float)water.GetShaderParameter("anomaly");
        bool coastalView = calm < 0.99f && CanSeeSea(observer, meanHeight);
        bool gale = coastalView && water.GetShaderParameter("squall").AsSingle() > 0.30f && CanStripFoam();
        bool spray = coastalView && !sheltered;
        Visible = spray || gale;
        UpdateSpume(water, gale);
        if (Visible) FollowObserver(observer);
        if (spray)
        {
            SyncSurface(water, (ShaderMaterial)ProcessMaterial);
            ((ShaderMaterial)ProcessMaterial).SetShaderParameter("sea_activity", 1.0f - calm);
        }
        ShowDroplets(spray, gale);
    }

    private bool CanStripFoam() =>
        SpumeMaterial.GetShaderParameter("ribbon_wind_cell").AsSingle() > 0 ||
        SpumeMaterial.GetShaderParameter("air_velocity").AsVector2().LengthSquared() > 13 * 13;

    private void ShowDroplets(bool spray, bool gale)
    {
        if (!spray && gale)
        {
            _dropletLayers ??= Layers;
            Layers = 0;
        }
        else if (_dropletLayers is uint layers)
        {
            Layers = layers;
            _dropletLayers = null;
        }
        if (spray == Emitting) return;
        SpeedScale = spray ? _environmentRate : 0;
        if (spray) Restart();
        Emitting = spray;
    }

    private void UpdateSpume(ShaderMaterial water, bool active)
    {
        if (active)
        {
            SyncSurface(water, SpumeMaterial);
            if (IsInstanceValid(_glazing) && _glassPose != _glazing.GlobalTransform)
            {
                _glassPose = _glazing.GlobalTransform;
                SpumeMaterial.SetShaderParameter("world_to_glass", _glassPose.Value.AffineInverse());
            }
        }
        if (_spume.Visible == active) return;
        _spume.Visible = _spume.Emitting = active;
        _spume.SpeedScale = active ? _environmentRate : 0;
        if (active) _spume.Restart();
    }

    private void FollowObserver(Camera3D observer)
    {
        var eye = observer.GlobalPosition;
        var forward = -observer.GlobalBasis.Z;
        GlobalPosition = new Vector3(eye.X, GetParentNode3D().GlobalPosition.Y, eye.Z);
        forward = GetParentNode3D().GlobalBasis.Inverse() * forward;
        var heading = new Vector2(forward.X, forward.Z);
        if (heading.LengthSquared() < 0.0001f)
        {
            var right = GetParentNode3D().GlobalBasis.Inverse() * observer.GlobalBasis.X;
            heading = new Vector2(right.X, right.Z).Orthogonal();
        }
        heading = heading.Normalized();
        ((ShaderMaterial)ProcessMaterial).SetShaderParameter("observer_heading", heading);
        if (_spume.Visible) SpumeMaterial.SetShaderParameter("observer_heading", heading);
    }

    private bool CanSeeSea(Camera3D observer, float meanHeight)
    {
        if (!GodotObject.IsInstanceValid(observer))
            return false;
        var eye = observer.GlobalPosition;
        var local = GetParentNode3D().ToLocal(eye);
        float localRadius = Mathf.Max(Mathf.Abs(local.X), Mathf.Abs(local.Z));
        float height = eye.Y - meanHeight;
        return height >= MinHeightM && height < MaxHeightM && localRadius < MaxSurveyRadiusM;
    }

    private static void SyncSurface(ShaderMaterial water, ShaderMaterial receiver)
    {
        foreach (StringName parameter in SurfaceInputs)
        {
            receiver.SetShaderParameter(parameter, water.GetShaderParameter(parameter));
        }
        foreach (StringName parameter in SurfaceTextures)
        {
            Texture2D field = (Texture2D)water.GetShaderParameter(parameter);
            if (receiver.GetShaderParameter(parameter).AsGodotObject() != field)
            {
                receiver.SetShaderParameter(parameter, field);
            }
        }
    }
}
