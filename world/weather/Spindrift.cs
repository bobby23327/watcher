using Godot;
using System;

[Tool]
public partial class Spindrift : GpuParticles3D, IEnvironmentPlayback
{
    public const float MaxHeightM = 62.0f;
    public const float MinHeightM = -4.0f;
    public const float MaxSurveyRadiusM = 320.0f;
    private static readonly Vector2 VoyageSprayRatio = new(0.18f, 0.85f);
    private const float WindForcingStartMps = 10f;
    private const float WindForcingFullMps = 24f;
    private const float SprayHorizontalHalfExtentM = 176f;
    private const float CalmSprayCutoff = 0.99f;
    private const float SpumeSquallThreshold = 0.30f;
    private const float FoamStrippingOnsetMps = 13f, FullFoamStrippingMps = 26f;
    private const float SprayStrengthLevels = 255f;
    private static readonly StringName Calm = "anomaly";
    private static readonly StringName Storm = "squall";
    private static readonly StringName WallSpray = "wall_spray";
    private static readonly StringName SeaActivity = "sea_activity";
    private static readonly StringName WindCell = "ribbon_wind_cell";
    private static readonly StringName AirVelocity = "air_velocity";
    private static readonly StringName ObserverHeading = "observer_heading";
    private static readonly StringName VoyageShelf = "voyage_shelf";
    private static readonly StringName PaneCount = "pane_count";
    private static readonly StringName WorldToGlass = "world_to_glass";
    public enum Observation { CoastalSurvey, Voyage }
    private float _environmentRate = 1;
    private float _coastAmountRatio;
    private float _wallSpray;
    private GpuParticles3D _spume;
    private Aabb _sprayBounds, _spumeBounds;
    private uint? _dropletLayers;
    private MeshInstance3D _glazing;
    private Transform3D? _glassPose;
    private Ocean _sea;
    private ulong _dropletWaveRevision, _spumeWaveRevision;
    internal ShaderMaterial SpumeMaterial => (ShaderMaterial)_spume.ProcessMaterial;

    public override void _Ready()
    {
        _spume = GetNode<GpuParticles3D>("Spume");
        // Cover wind-extended spray reach (up to 128 m forward plus lateral spread and drift) before hill expansion.
        _sprayBounds = EnsureHorizontalReach(VisibilityAabb, SprayHorizontalHalfExtentM);
        VisibilityAabb = _sprayBounds;
        _spumeBounds = EnsureHorizontalReach(_spume.VisibilityAabb, SprayHorizontalHalfExtentM);
        _spume.VisibilityAabb = _spumeBounds;
        _sea = GetParent() as Ocean;
        _sea?.BindHillMaterial((ShaderMaterial)ProcessMaterial);
        _sea?.BindHillMaterial(SpumeMaterial);
        _coastAmountRatio = AmountRatio;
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
    private static readonly StringName[] SurfaceInputs =
    [
        "wave_clock", "coastal_grid", "coast_from_world", "u_CoastBounds", "u_TideLevel", "u_WaveEnvelope",
        "squall", "shore_backwash_grid", "shore_backwash_blend",
        "voyage_grid_center", "swell_grid_half_intervals", "swell_grid_removed_intervals", "swell_grid_cell_m", "swell_grid_hill_rings",
        "wave_scale",
        "orbital_steepness",
        "shoreline_extent",
        "offshore_rise_m",
        "crest_front_domain",
        "ocean_wind",
        ..CrossSea.ShaderInputs,
        "fft_snapshot_timing",
        "fft_domain_m",
        "fft_detail_scale_m", "fft_detail_rms_m",
        "fft_swell_peak_m",
        "swell_shelter_domain",
        "swell_shelter_blend",
        "fft_sea_gains",
        "particle_wave_times",
        "particle_wave_gain"
    ];
    private static readonly StringName[] VoyageInputs =
        { "voyage_open_water", "voyage_shelf_domain", "voyage_shelf_axes" };
    private static readonly StringName[] SurfaceTextures =
        { "fft_sea_field", "particle_wave_field", "coastal_bed", "shore_distance", "crest_front_field", "swell_shelter_field", "u_BarrierMap", "u_PitWaveSupport", "u_PoolStateMap", "shore_backwash" };

    internal void SetWallWind(float cover, float speed)
    {
        if (!float.IsFinite(cover) || cover is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(cover));
        float forcing = cover * Mathf.SmoothStep(FoamStrippingOnsetMps, FullFoamStrippingMps, speed);
        float strength = Mathf.Round(forcing * SprayStrengthLevels) / SprayStrengthLevels;
        if (_wallSpray == strength) return;
        _wallSpray = strength;
        ((ShaderMaterial)ProcessMaterial).SetShaderParameter(WallSpray, strength);
    }

    public void UpdateFrom(Camera3D observer, ShaderMaterial water, bool sheltered, float meanHeight = 0,
        Observation observation = Observation.CoastalSurvey)
    {
        if (!(water != null && water.Shader != null))
            throw new InvalidOperationException("Breaking spray requires a water shader material.");
        var sprayMaterial = (ShaderMaterial)ProcessMaterial;
        float calm = water.GetShaderParameter(Calm).AsSingle();
        float forcing = SprayForcing(water, sprayMaterial);
        bool seaView = calm < CalmSprayCutoff && _sea?.HillMacroOnly != true && CanSeeSea(observer, meanHeight);
        bool coastalView = seaView && WithinCoastalSurvey(observer);
        bool voyage = observation == Observation.Voyage;
        // Coastal spume stays active when sheltered so gale flecks still strike the lantern glazing.
        bool gale = (coastalView || (voyage && seaView && !sheltered)) && forcing > SpumeSquallThreshold && CanStripFoam();
        bool spray = (coastalView || (voyage && seaView)) && !sheltered;
        float ratio = coastalView || !voyage ? _coastAmountRatio : Mathf.Lerp(VoyageSprayRatio.X, VoyageSprayRatio.Y, forcing);
        if (AmountRatio != ratio) AmountRatio = ratio;
        Visible = spray || gale;
        if (spray || gale) SyncSurface(water, gale ? SpumeMaterial : null, spray ? sprayMaterial : null);
        if (voyage && spray) SyncVoyageSurface(water, sprayMaterial);
        if (voyage && gale) SyncVoyageSurface(water, SpumeMaterial);
        UpdateSpume(gale);
        if (Visible) FollowObserver(observer, voyage ? meanHeight : GetParentNode3D().GlobalPosition.Y);
        if (spray) sprayMaterial.SetShaderParameter(SeaActivity, 1.0f - calm);
        ShowDroplets(spray, gale);
    }

    private float SprayForcing(ShaderMaterial water, ShaderMaterial sprayMaterial)
    {
        float storm = Mathf.Max(water.GetShaderParameter(Storm).AsSingle(), _wallSpray);
        float windSpeed = sprayMaterial.GetShaderParameter(AirVelocity).AsVector2().Length();
        return Mathf.Max(storm, Mathf.SmoothStep(WindForcingStartMps, WindForcingFullMps, windSpeed));
    }

    internal void RestartVoyageSpray()
    {
        if (Emitting) Restart();
        if (_spume.Emitting) _spume.Restart();
    }

    private bool CanStripFoam() =>
        SpumeMaterial.GetShaderParameter(WindCell).AsSingle() > 0 ||
        SpumeMaterial.GetShaderParameter(AirVelocity).AsVector2().LengthSquared() > FoamStrippingOnsetMps * FoamStrippingOnsetMps;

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

    private void UpdateSpume(bool active)
    {
        if (active) SyncGlassPose();
        if (_spume.Visible == active) return;
        _spume.Visible = _spume.Emitting = active;
        _spume.SpeedScale = active ? _environmentRate : 0;
        if (active) _spume.Restart();
    }

    private void SyncGlassPose()
    {
        if (IsInstanceValid(_glazing))
        {
            if (!_glazing.IsInsideTree() || _glassPose == _glazing.GlobalTransform) return;
            _glassPose = _glazing.GlobalTransform;
            SpumeMaterial.SetShaderParameter(WorldToGlass, _glassPose.Value.AffineInverse());
            return;
        }
        if (_glazing == null) return;
        // Clear unloaded summit glazing so voyage origin rebasing cannot place open sea over stale pane coordinates.
        _glazing = null;
        _glassPose = null;
        SpumeMaterial.SetShaderParameter(PaneCount, 0);
    }

    internal void SetHillCullingMargin(float heightBound)
    {
        // Source and observer may lie on opposite sides of the mean water level.
        float relativeHeight = 2f * heightBound;
        VisibilityAabb = ExpandVertically(_sprayBounds, relativeHeight);
        _spume.VisibilityAabb = ExpandVertically(_spumeBounds, relativeHeight);
    }

    private static Aabb EnsureHorizontalReach(Aabb bounds, float halfExtent)
    {
        float minX = Mathf.Min(bounds.Position.X, -halfExtent);
        float minZ = Mathf.Min(bounds.Position.Z, -halfExtent);
        float maxX = Mathf.Max(bounds.End.X, halfExtent);
        float maxZ = Mathf.Max(bounds.End.Z, halfExtent);
        return new(new Vector3(minX, bounds.Position.Y, minZ), new Vector3(maxX - minX, bounds.Size.Y, maxZ - minZ));
    }

    private static Aabb ExpandVertically(Aabb bounds, float margin) =>
        new(bounds.Position + Vector3.Down * margin, bounds.Size + Vector3.Up * (2f * margin));

    private void FollowObserver(Camera3D observer, float surfaceLevel)
    {
        var eye = observer.GlobalPosition;
        var forward = -observer.GlobalBasis.Z;
        GlobalPosition = new Vector3(eye.X, surfaceLevel, eye.Z);
        forward = GetParentNode3D().GlobalBasis.Inverse() * forward;
        var heading = new Vector2(forward.X, forward.Z);
        if (heading.LengthSquared() < 0.0001f)
        {
            var right = GetParentNode3D().GlobalBasis.Inverse() * observer.GlobalBasis.X;
            heading = new Vector2(right.X, right.Z).Orthogonal();
        }
        heading = heading.Normalized();
        ((ShaderMaterial)ProcessMaterial).SetShaderParameter(ObserverHeading, heading);
        if (_spume.Visible) SpumeMaterial.SetShaderParameter(ObserverHeading, heading);
    }

    private bool CanSeeSea(Camera3D observer, float meanHeight)
    {
        if (!GodotObject.IsInstanceValid(observer))
            return false;
        float height = observer.GlobalPosition.Y - meanHeight;
        return height >= MinHeightM && height < MaxHeightM;
    }

    private bool WithinCoastalSurvey(Camera3D observer)
    {
        var local = GetParentNode3D().ToLocal(observer.GlobalPosition);
        return Mathf.Max(Mathf.Abs(local.X), Mathf.Abs(local.Z)) < MaxSurveyRadiusM;
    }

    private static void SyncVoyageSurface(ShaderMaterial water, ShaderMaterial droplets)
    {
        foreach (var parameter in VoyageInputs)
        {
            using var value = water.GetShaderParameter(parameter);
            droplets.SetShaderParameter(parameter, value);
        }
        using var shelf = water.GetShaderParameter(VoyageShelf);
        BindTexture(droplets, VoyageShelf, shelf);
    }

    private void SyncSurface(ShaderMaterial water, ShaderMaterial spume, ShaderMaterial droplets)
    {
        foreach (var parameter in SurfaceInputs)
        {
            using var value = water.GetShaderParameter(parameter);
            spume?.SetShaderParameter(parameter, value);
            droplets?.SetShaderParameter(parameter, value);
        }
        foreach (var parameter in SurfaceTextures)
        {
            using var texture = water.GetShaderParameter(parameter);
            BindTexture(spume, parameter, texture);
            BindTexture(droplets, parameter, texture);
        }
        BindSurfaceWaves(water, spume, ref _spumeWaveRevision);
        BindSurfaceWaves(water, droplets, ref _dropletWaveRevision);
    }

    private void BindSurfaceWaves(ShaderMaterial water, ShaderMaterial receiver, ref ulong revision)
    {
        if (receiver == null) return;
        if (_sea?.WaterParameters.Owns(water) == true)
            _sea.BindSeaSurfaceWaves(OceanShaderParameters.For(receiver), ref revision);
        else
        {
            Ocean.SyncSeaSurfaceWaves(water, receiver);
            revision = 0;
        }
    }

    private static void BindTexture(ShaderMaterial receiver, StringName parameter, Variant texture)
    {
        if (receiver == null) return;
        using var current = receiver.GetShaderParameter(parameter);
        if (current.AsGodotObject() != texture.AsGodotObject())
            receiver.SetShaderParameter(parameter, texture);
    }
}
