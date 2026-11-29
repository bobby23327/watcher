using Godot;

internal struct CabinChart
{
    private const float FullLoadMetersPerSecond = 12f;
    private const float SideEntry = 0.84f;
    private const float MaxCurlMeters = 0.012f;
    private const float FlutterFraction = 0.26f;
    private const float CurlResponse = 9f;
    private float _loading;
    private float _phase;

    internal Vector2 Follow(Vector3 airVelocity, float delta)
    {
        // The front glass intercepts axial headwind. The aft opening and sides feed the page's loose edge.
        float speed = Mathf.Min(FullLoadMetersPerSecond,
            Mathf.Abs(airVelocity.X) * SideEntry + Mathf.Max(-airVelocity.Z, 0f));
        float pressure = Mathf.Pow(speed / FullLoadMetersPerSecond, 2f);
        if (delta == 0f)
        {
            _loading = pressure;
            _phase = 0f;
        }
        else
        {
            _loading = Mathf.Lerp(_loading, pressure, 1f - Mathf.Exp(-CurlResponse * delta));
            _phase = Mathf.PosMod(_phase + (3f + speed * 0.37f) * Mathf.Tau * Mathf.Min(delta, 1f), Mathf.Tau);
        }

        float curl = MaxCurlMeters * _loading;
        return new(curl, curl * FlutterFraction * Mathf.Sin(_phase));
    }
}
