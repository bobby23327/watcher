using Godot;
using System;

public partial class ResidentLighthouseBeacon : Node3D
{
    private const float LanternFrameRadius = 3.447f;
    private WatchStation _station;
    private Transform3D _projector;
    internal LighthouseSignal Signal { get; } = new();

    internal void Bind(WatchStation station, WindowStationIsland island)
    {
        _station = station ?? throw new ArgumentNullException(nameof(station));
        var projector = GetNode<SpotLight3D>("Projector");
        projector.Hide();
        _projector = projector.Transform;
        GlobalTransform = island.GlobalTransform * island.TowerPose * Transform;
    }

    internal OffshoreBeam CaptureOffshore(float seaLevel)
    {
        var rotor = GlobalTransform;
        rotor.Basis = rotor.Basis.Rotated(Vector3.Up, Phase);
        float daylight = LighthouseSignal.ExteriorDaylight(_station.Clock.Daylight.SunDirection.Y,
            _station.BeaconSkyTransmission(rotor.Origin));
        float weather = _station.Ocean.CurrentWeather.AtmosphereBlend().X;
        return Signal.Capture(rotor * _projector, rotor.Origin, LanternFrameRadius, seaLevel, daylight, weather, 1f)
            with { HasLanternGeometry = false };
    }

    internal void AttachOptics(LighthouseBeacon beacon) => beacon.AttachSignal(Signal, Phase, _station.Ocean.CurrentWeather);

    private float Phase => Signal.RotationAt(_station.Clock.PlaybackSeconds);
}
