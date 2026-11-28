using Godot;

public partial class Weather
{
    // These are the optical shelf height and transmission used by cloud_wall_lighting.gdshaderinc.
    private const float WallShelfHeightMeters = 180f;
    private const float WallGrazingSlope = 0.06f;
    private const float WallDiffuseTransmission = 0.004f;
    private const float WallDirectionalCarrierFloor = 1f / 1024f;
    private const float WallSkyFaceOcclusion = 0.32f;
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
        float footprint = Watcher.Domain.Weather.SquallFront.Cover(-distance);
        float face = WallSkyFaceOcclusion * Mathf.SmoothStep(-5200f, -180f, -distance);
        float skylight = Mathf.Lerp(1f, WallDiffuseTransmission, strength * (footprint + (1f - footprint) * face));
        float cover = strength * footprint;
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
        float path = Mathf.Max(0f, WallShelfHeightMeters - eye.Y) / Mathf.Max(WallGrazingSlope, direction.Y);
        float cover = Mathf.Max(overhead, CloudWallCoverAt(eye + direction * path));
        // Standard materials use the observer's light. Registered sea/land materials divide by this carrier.
        return Mathf.Max(WallDirectionalCarrierFloor, 1f - cover);
    }
}
