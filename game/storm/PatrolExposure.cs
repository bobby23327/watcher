using Godot;

internal readonly record struct PatrolExposure(Vector3 Downwind, float WindSpeed, float Gale, float Gust, float Rain,
    float Breath, bool Sheltered)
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
    private const float CoverProbeSeconds = 0.12f;
    private const float WindCoverTransitionSeconds = 0.18f;
    private readonly WatchStation _station;
    private readonly PatrolPlayer _player;
    private readonly ExposureField _field;
    private readonly Godot.Collections.Array<Rid> _exclude;
    private float _probeIn;
    private float _windAccess, _measuredWindAccess, _rainAccess;
    private bool _coverMeasured;
    internal SurveyBoat Launch { get; set; }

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
        var eye = _player.Piloting ? _player.Lens.GlobalPosition : _player.EyePosition();
        var weather = _station.Ocean;
        var air = weather.SampleAt(eye);
        float gale = Mathf.SmoothStep(7, HorizontalWind.GaleSpeed, air.WindSpeed);
        float cold = Mathf.Max(gale, Mathf.SmoothStep(0, 40, air.RainRate));
        var cover = _field.Sample(eye);
        bool sheltered = cover.Sheltered || UnderLaunchRoof(eye);
        UpdateCover(eye, air, sheltered, cold > 0f, delta);
        _windAccess = Mathf.MoveToward(_windAccess, _measuredWindAccess, delta / WindCoverTransitionSeconds);
        var heading = air.Heading;
        var downwind = new Vector3(heading.X, 0, heading.Y);
        float gust = _windAccess > 0f ? weather.GustAt(eye, air.Wind) : 0f;
        var exposure = new PatrolExposure(downwind, air.WindSpeed * _windAccess, gale * _windAccess,
            gust, air.RainRate / 100f * _rainAccess, cold * cover.ColdBreathFactor, sheltered);
        return (exposure, air.WindSpeed * _measuredWindAccess, gale * _measuredWindAccess);
    }

    internal bool IsSheltered(Vector3 eye) => _field.Sample(eye).Sheltered || UnderLaunchRoof(eye);

    private bool UnderLaunchRoof(Vector3 eye) => GodotObject.IsInstanceValid(Launch)
        && LaunchRainCover.Encloses(Launch.GlobalTransform, eye);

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
        var (wind, rain) = ExposureField.SampleTerrainAccess(_player.GetWorld3D().DirectSpaceState, eye,
            air, _player.CollisionMask, _exclude);
        RecordWindAccess(wind);
        _rainAccess = Mathf.Min(rain, _field.OffshoreRainAccess(eye, air));
        _probeIn = CoverProbeSeconds;
    }

    private void RecordWindAccess(float access)
    {
        _measuredWindAccess = access;
        if (_coverMeasured) return;
        _windAccess = access;
        _coverMeasured = true;
    }
}
