using Godot;
using System;
using Watcher.Domain.Weather;

public partial class Weather
{
    public const float DefaultCloudWallDistanceMeters = 8000f;
    public const float DefaultCloudWallSpeedMetersPerSecond = 8f;
    private const float LightningDepthMeters = 1800f;
    private static readonly StringName WallFrontUniform = "cloud_wall_front";
    private static readonly StringName WallMotionUniform = "cloud_wall_motion";
    private SquallFront _wall;
    internal event Action CloudWallChanged;
    public bool CloudWallActive => _wall != null;
    public float CloudWallStrength => _wall?.Strength ?? 0f;
    public float CloudWallFromDegrees => _wall?.FromDegrees ?? throw new InvalidOperationException("This station has no cloud wall.");

    /// <summary>A positive distance grows the shelf as it approaches. Zero or negative distance starts with a mature front.</summary>
    public void StartCloudWall(float distanceMeters = DefaultCloudWallDistanceMeters,
        float speedMetersPerSecond = DefaultCloudWallSpeedMetersPerSecond, int? seed = null)
    {
        if (_wall != null) throw new InvalidOperationException("A cloud wall is already advancing across this station.");
        StartCloudWallFrom(RegionalAir.WindFromDegrees, distanceMeters, speedMetersPerSecond, seed: seed);
    }

    /// <summary>Starts a front from the specified bearing and takes over the station's cloud-wall slot.</summary>
    public void StartCloudWallFrom(float fromDegrees, float distanceMeters, float speedMetersPerSecond,
        bool mature = false, int? seed = null)
    {
        var (east, south) = CloudWallAnchor();
        InstallCloudWall(SquallFront.Approaching(east, south, fromDegrees, distanceMeters, speedMetersPerSecond,
            seed ?? WeatherSeed, mature));
    }

    public void AdjustCloudWallApproach(float maxRemainingDistanceMeters, float speedMetersPerSecond)
    {
        var wall = _wall ?? throw new InvalidOperationException("This station has no cloud wall.");
        var (east, south) = CloudWallAnchor();
        var adjusted = wall.WithAdjustedApproach(east, south, maxRemainingDistanceMeters, speedMetersPerSecond);
        if (adjusted == wall) return;
        // Preserve the existing discharge schedule when only the approach changes.
        if (ReferenceEquals(_lightningWall, wall)) _lightningWall = adjusted;
        InstallCloudWall(adjusted);
    }

    private (double East, double South) CloudWallAnchor()
    {
        if (_skyReflection == null) throw new InvalidOperationException("Cloud-wall playback requires an initialized weather station.");
        var position = GlobalPosition;
        return ((double)position.X + _voyageOrigin.X, (double)position.Z + _voyageOrigin.Y);
    }

    public void ClearCloudWall()
    {
        if (_wall != null) InstallCloudWall(null);
    }

    private void InstallCloudWall(SquallFront wall)
    {
        if (_skyReflection == null) throw new InvalidOperationException("Cloud-wall playback requires an initialized weather station.");
        bool visibleChange = CloudWallStrength > 0f || wall is { Strength: > 0f };
        _wall = wall;
        PublishCloudWallParameters();
        if (visibleChange)
        {
            InvalidateCloudMaps();
            _directionalSky?.Invalidate();
        }
        RefreshAir();
    }

    private void AdvanceCloudWall(double seconds)
    {
        if (_wall == null || seconds == 0) return;
        _wall.Advance(seconds);
        PublishCloudWallParameters();
    }

    private void PublishCloudWallOrigin()
    {
        if (_wall != null) PublishCloudWallParameters();
    }

    private void PublishCloudWallParameters()
    {
        Vector4 front = default, motion = default;
        if (_wall != null)
        {
            double plane = _wall.PlaneMetres - _wall.East * (double)_voyageOrigin.X - _wall.South * (double)_voyageOrigin.Y;
            front = new(_wall.East, _wall.South, (float)Math.Clamp(plane * 0.001d, -float.MaxValue, float.MaxValue), _wall.Strength);
            motion = new(_voyageOrigin.X * WeatherKilometresPerMetre, _voyageOrigin.Y * WeatherKilometresPerMetre,
                _wall.AnimationSeconds, _wall.Phase);
        }
        _air.Clouds.SetShaderParameter(WallFrontUniform, front);
        _air.Clouds.SetShaderParameter(WallMotionUniform, motion);
        _cloudShadows.SetCloudWall(front, motion);
        SetCloudWallMistField(front, motion);
        CloudWallChanged?.Invoke();
    }

    private double WallDepthMeters(Vector3 position) =>
        _wall.DepthMetres((double)position.X + _voyageOrigin.X, (double)position.Z + _voyageOrigin.Y);

    public float CloudWallDistanceAt(Vector3 worldPosition)
    {
        if (_wall == null) throw new InvalidOperationException("This station has no cloud wall.");
        return (float)Math.Clamp(-WallDepthMeters(worldPosition), -float.MaxValue, float.MaxValue);
    }

    internal float CloudWallCoverAt(Vector3 worldPosition) => _wall != null
        ? _wall.CoverAt((double)worldPosition.X + _voyageOrigin.X, (double)worldPosition.Z + _voyageOrigin.Y) : 0f;

    internal Vector2 CloudWallLightningCenterKm(Vector3 observer)
    {
        float inset = Math.Min(0f, -CloudWallDistanceAt(observer) - LightningDepthMeters);
        return (new Vector2(observer.X, observer.Z) + new Vector2(_wall.East, _wall.South) * inset) * WeatherKilometresPerMetre;
    }

    private AirConditions ApplyCloudWallAir(AirConditions air, Vector3 worldPosition)
    {
        if (_wall == null) return air;
        var reading = _wall.SampleAir(air.Reading, (double)worldPosition.X + _voyageOrigin.X,
            (double)worldPosition.Z + _voyageOrigin.Y);
        return new(_atmosphere.WithOverrides(reading));
    }

    internal VoyageCloudWallState CaptureCloudWall() => _wall == null ? null :
        new(_wall.FromDegrees, _wall.InitialPlaneMetres, _wall.SpeedMetresPerSecond, _wall.Seed, _wall.AgeSeconds, _wall.FormationSeconds);

    internal void RestoreCloudWall(VoyageCloudWallState saved)
    {
        if (saved == null) ClearCloudWall();
        else InstallCloudWall(new(saved.FromDegrees, saved.InitialPlaneMeters, saved.SpeedMetersPerSecond, saved.Seed,
            saved.AgeSeconds, saved.FormationSeconds));
    }
}
