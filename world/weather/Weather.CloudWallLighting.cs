using Godot;

public partial class Weather
{
    // These are the optical shelf height and transmission used by cloud_wall_lighting.gdshaderinc.
    private const float WallShelfHeightMeters = 180f;
    private const float WallGrazingSlope = 0.06f;
    private const float WallDiffuseTransmission = 0.004f;
    private const float WallDirectionalCarrierFloor = 1f / 1024f;
    private const float NearFogDistanceMeters = 1800f;
    private const float FarFogDistanceMeters = 12000f;
    private bool _hadWallLighting;

    private void ApplyCloudWallLighting(Vector3 sun, Vector3 moon)
    {
        if (!CloudWallActive && !_hadWallLighting) return;
        _hadWallLighting = CloudWallActive;
        var eye = RainObserverPosition;
        float cover = CloudWallActive ? CloudWallCoverAt(eye) : 0f;
        float skylight = Mathf.Lerp(1f, WallDiffuseTransmission, cover);
        var carriers = CloudWallActive ? new Vector3(WallBeamAt(eye, sun, cover), WallBeamAt(eye, moon, cover), skylight)
            : Vector3.One;
        if (sun.Y > 0f) carriers.X = Mathf.Max(carriers.X, WallDirectionalCarrierFloor / _cloudShadows.SolarCarrierGain);
        var environment = _air.Environment;
        var openFill = environment.AmbientLightColor.SrgbToLinear() * environment.AmbientLightEnergy;
        carriers = _cloudShadows.SetWallLighting(carriers, moon, openFill);
        float nearby = CloudWallActive ? 1f - Mathf.SmoothStep(NearFogDistanceMeters, FarFogDistanceMeters, CloudWallDistanceAt(eye)) : 0f;
        _air.ApplyWallCarriers(carriers, nearby);
    }

    private float WallBeamAt(Vector3 eye, Vector3 direction, float overhead)
    {
        float path = Mathf.Max(0f, WallShelfHeightMeters - eye.Y) / Mathf.Max(WallGrazingSlope, direction.Y);
        float cover = Mathf.Max(overhead, CloudWallCoverAt(eye + direction * path));
        // Standard materials use the observer's light. Registered sea/land materials divide by this carrier.
        return Mathf.Max(WallDirectionalCarrierFloor, 1f - cover);
    }
}
