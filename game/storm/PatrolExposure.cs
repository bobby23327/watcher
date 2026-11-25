using Godot;

internal readonly record struct PatrolExposure(Vector3 Downwind, float WindSpeed, float Gale, float Gust, float Rain, float Breath)
{
    internal float Load => Gale * Mathf.Lerp(0.38f, 1f, Gust);
    internal float GustLoad => Gale * Gust;

    internal Vector3 WalkVelocity(Vector3 intended, float headwindLoss, float driftSpeed, float standingDrift)
    {
        if (Load == 0) return intended;
        float opposition = Mathf.Max(0, -intended.Normalized().Dot(Downwind));
        float idle = standingDrift * Mathf.SmoothStep(0.42f, 0.82f, Gust);
        float drift = Mathf.Lerp(idle, driftSpeed, Mathf.SmoothStep(0, 0.7f, intended.Length()));
        return intended * (1f - headwindLoss * opposition * Load) + Downwind * (drift * GustLoad);
    }
}

internal sealed class PatrolExposureProbe
{
    private const float WindShadowMeters = 8f;
    private const float CoverProbeSeconds = 0.12f;
    private readonly WatchStation _station;
    private readonly PatrolPlayer _player;
    private readonly ExposureField _field;
    private readonly Godot.Collections.Array<Rid> _exclude;
    private float _probeIn;
    private float _windAccess, _rainAccess;

    internal PatrolExposureProbe(WatchStation station, PatrolPlayer player)
    {
        _station = station;
        _player = player;
        _field = station.Exposure ?? throw new System.InvalidOperationException("Station exposure must be bound before patrol starts.");
        _exclude = new() { player.GetRid() };
    }

    internal void Reset() => _probeIn = 0;

    internal PatrolExposure Sample(float delta)
    {
        var eye = _player.EyePosition();
        var weather = _station.Ocean;
        var air = weather.SampleAt(eye);
        float gale = Mathf.SmoothStep(7, HorizontalWind.GaleSpeed, air.WindSpeed);
        float rain = air.RainRate / 100f;
        float cold = Mathf.Max(gale, Mathf.SmoothStep(0, 40, air.RainRate));
        var exposure = _field.Sample(eye);
        if (exposure.Sheltered)
        {
            Reset();
            return new(Vector3.Zero, 0, 0, 0, 0, cold * exposure.ColdBreathFactor);
        }
        var downwind = new Vector3(air.Heading.X, 0, air.Heading.Y);
        _probeIn -= delta;
        if (_probeIn <= 0 && cold > 0)
        {
            _windAccess = Clearance(eye, -downwind);
            var rainfall = new Vector3(air.Velocity.X, -Weather.RainFallSpeed, air.Velocity.Y);
            _rainAccess = Clearance(eye, -rainfall.Normalized());
            _probeIn = CoverProbeSeconds;
        }
        return new(downwind, air.WindSpeed * _windAccess, gale * _windAccess,
            weather.GustAt(eye), rain * _rainAccess, cold);
    }

    private float Clearance(Vector3 eye, Vector3 towardSource)
    {
        using var query = PhysicsRayQueryParameters3D.Create(eye, eye + towardSource * WindShadowMeters,
            _player.CollisionMask, _exclude);
        var hit = _player.GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.Count == 0 ? 1f : Mathf.SmoothStep(0.4f, WindShadowMeters, eye.DistanceTo(hit["position"].AsVector3()));
    }
}
