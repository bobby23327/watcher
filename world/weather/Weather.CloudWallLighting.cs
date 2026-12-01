using Godot;

public partial class Weather
{
    // Match the local receivers in cloud_wall_lighting.gdshaderinc.
    private const float WallOpaqueCoreTopMeters = 5000f;
    private const float WallCurtainReachMeters = 26000f;
    private const float WallDiffuseTransmission = 0.20f;
    private const float WallDiffuseFadeMeters = 500f;
    private const float WallDirectionalCarrierFloor = 1f / 1024f;
    private const float NearFogDistanceMeters = 1800f;
    private const float FarFogDistanceMeters = 12000f;
    private bool _hadWallLighting;

    private void ApplyCloudWallLighting(Vector3 sun, Vector3 moon)
    {
        float strength = CloudWallStrength;
        bool visible = strength > 0f;
        if (!visible && !_hadWallLighting) return;
        _hadWallLighting = visible;
        var eye = RainObserverPosition;
        float distance = visible ? CloudWallDistanceAt(eye) : FarFogDistanceMeters;
        float shade = strength * Mathf.SmoothStep(0f, WallDiffuseFadeMeters, -distance);
        float skylight = Mathf.Lerp(1f, WallDiffuseTransmission, shade);
        float cover = strength * Watcher.Domain.Weather.SquallFront.Cover(-distance);
        var carriers = visible ? new Vector3(WallBeamAt(eye, sun, cover), WallBeamAt(eye, moon, cover), skylight)
            : Vector3.One;
        if (sun.Y > 0f) carriers.X = Mathf.Max(carriers.X, WallDirectionalCarrierFloor / _cloudShadows.SolarCarrierGain);
        carriers = _cloudShadows.SetWallCarriers(carriers, moon);
        float nearby = strength * (1f - Mathf.SmoothStep(NearFogDistanceMeters, FarFogDistanceMeters, distance));
        _air.SetWallLight(visible, carriers, nearby);
    }

    private float WallBeamAt(Vector3 eye, Vector3 direction, float overhead)
    {
        if (direction.Y <= 0f) return 1f;
        if (overhead >= 1f) return WallDirectionalCarrierFloor;
        float climb = Mathf.Max(0f, WallOpaqueCoreTopMeters - eye.Y);
        float path = direction.Y * WallCurtainReachMeters > climb ? climb / direction.Y : WallCurtainReachMeters;
        float cover = Mathf.Max(overhead, CloudWallCoverAt(eye + direction * path));
        // Standard materials use the observer's light. Registered sea/land materials divide by this carrier.
        return Mathf.Max(WallDirectionalCarrierFloor, 1f - cover);
    }
}
