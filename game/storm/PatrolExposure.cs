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
    private const float WindCoverTransitionSeconds = 0.18f;
    private readonly WatchStation _station;
    private readonly PatrolPlayer _player;
    private readonly ExposureField _field;
    private readonly Godot.Collections.Array<Rid> _exclude;
    private float _probeIn;
    private float _windAccess, _measuredWindAccess, _rainAccess;
    private bool _coverMeasured;

    internal PatrolExposureProbe(WatchStation station, PatrolPlayer player)
    {
        _station = station;
        _player = player;
        _field = station.Exposure ?? throw new System.InvalidOperationException("Station exposure must be bound before patrol starts.");
        _exclude = new() { player.GetRid() };
    }

    internal void Reset()
    {
        _probeIn = 0f;
        _windAccess = _measuredWindAccess = _rainAccess = 0f;
        _coverMeasured = false;
    }

    internal (PatrolExposure Exposure, float MeasuredWindSpeed, float MeasuredGale) Sample(float delta)
    {
        var eye = _player.EyePosition();
        var weather = _station.Ocean;
        var air = weather.SampleAt(eye);
        float gale = Mathf.SmoothStep(7, HorizontalWind.GaleSpeed, air.WindSpeed);
        float cold = Mathf.Max(gale, Mathf.SmoothStep(0, 40, air.RainRate));
        var cover = _field.Sample(eye);
        UpdateCover(eye, air, cover.Sheltered, cold > 0f, delta);
        _windAccess = Mathf.MoveToward(_windAccess, _measuredWindAccess, delta / WindCoverTransitionSeconds);
        var heading = air.Heading;
        var downwind = new Vector3(heading.X, 0, heading.Y);
        float gust = _windAccess > 0f ? weather.GustAt(eye) : 0f;
        var exposure = new PatrolExposure(downwind, air.WindSpeed * _windAccess, gale * _windAccess,
            gust, air.RainRate / 100f * _rainAccess, cold * cover.ColdBreathFactor);
        return (exposure, air.WindSpeed * _measuredWindAccess, gale * _measuredWindAccess);
    }

    private void UpdateCover(Vector3 eye, AirConditions air, bool sheltered, bool exposedToWeather, float delta)
    {
        if (sheltered)
        {
            _probeIn = 0f;
            RecordWindAccess(0f);
            _rainAccess = 0f;
            return;
        }
        _probeIn -= delta;
        if (_probeIn > 0f || !exposedToWeather) return;
        var heading = air.Heading;
        RecordWindAccess(Clearance(eye, new Vector3(-heading.X, 0, -heading.Y)));
        var velocity = air.Velocity;
        var rainfall = new Vector3(velocity.X, -Weather.RainFallSpeed, velocity.Y);
        _rainAccess = Clearance(eye, -rainfall.Normalized());
        _probeIn = CoverProbeSeconds;
    }

    private void RecordWindAccess(float access)
    {
        _measuredWindAccess = access;
        if (_coverMeasured) return;
        _windAccess = access;
        _coverMeasured = true;
    }

    private float Clearance(Vector3 eye, Vector3 towardSource)
    {
        using var query = PhysicsRayQueryParameters3D.Create(eye, eye + towardSource * WindShadowMeters,
            _player.CollisionMask, _exclude);
        var hit = _player.GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.Count == 0 ? 1f : Mathf.SmoothStep(0.4f, WindShadowMeters, eye.DistanceTo(hit["position"].AsVector3()));
    }
}
