using Godot;
using System;
using System.Linq;

internal sealed class VoyageBuoy
{
    private const float CollisionEnterMeters = 65f;
    private const float CollisionLeaveMeters = 80f;
    private const float MinimumFullMotionMeters = 200f;
    private const float MotionFadeMeters = 160f;
    private const float DistantSampleSeconds = 1f / FftSea.SnapshotHz;
    private const float CurrentDrag = 1.15f;
    private const float WindDrag = 0.017f;
    private static readonly Vector3 ModelScale = Vector3.One * VoyageBuoyPlacement.ModelScale;
    private readonly VoyageBuoyPlacement _placement;
    private readonly Ocean _sea;
    private readonly CollisionShape3D[] _shapes;
    private readonly VoyageBuoyVisuals _visuals;
    private readonly VoyageBuoySound _sound;
    private readonly Vector3 _reverseHeading;
    private readonly Func<Vector2, float> _surface;
    private float _sampleSeconds = DistantSampleSeconds;
    private float _lastWaveSeconds = -1f;

    internal VoyageBuoy(VoyageBuoyPlacement placement, VoyageBuoyAssets assets, VoyageBuoySamples samples, Ocean sea,
        ImmersionAudio audio, VoyageBuoyLightSystem lights)
    {
        _placement = placement;
        _sea = sea;
        _surface = sea.SampleVoyageHeight;
        _reverseHeading = new Basis(Vector3.Up, placement.Heading).Z;
        Body = assets.ModelFor(placement.Kind).Instantiate<AnimatableBody3D>();
        Body.Name = "Buoy_" + placement.Label;
        SetFarPose();
        _visuals = new VoyageBuoyVisuals(Body, placement, assets, lights);
        _shapes = Body.GetChildren().OfType<CollisionShape3D>().ToArray();
        foreach (var shape in _shapes) shape.Disabled = true;
        var displacement = Body.GetNode<CollisionShape3D>("DisplacementHull");
        Body.AddChild(new WaterContactVolume { Name = "WaterContact", Geometry = displacement });
        _sound = new VoyageBuoySound(Body, placement.Kind, samples, _visuals, audio);
    }

    internal AnimatableBody3D Body { get; }
    internal bool HasCollision { get; private set; }
    internal string Label => _placement.Label;
    internal VoyageBuoyLight Light => _visuals.Light;

    internal void SetEnabled(bool enabled)
    {
        Body.Visible = enabled;
        if (enabled) return;
        SetCollision(false);
        _sound.Stop();
    }

    internal void Step(float delta, Vector2 origin, Vector3 view, SurveyBoat boat, Vector2 boatPoint, Weather weather)
    {
        var buoyPoint = Horizontal(Body.GlobalPosition);
        float viewDistance = Horizontal(view).DistanceTo(buoyPoint);
        float boatDistance = boatPoint.DistanceTo(buoyPoint);
        SetCollision(Mathf.Min(viewDistance, boatDistance) < (HasCollision ? CollisionLeaveMeters : CollisionEnterMeters));
        bool close = HasCollision || viewDistance <= VoyageBuoyVisuals.DetailFadeEnd;
        _sampleSeconds += delta;
        if (!close && _sampleSeconds < DistantSampleSeconds) return;
        float elapsed = _sampleSeconds;
        _sampleSeconds = 0f;
        float fullMotion = Mathf.Max(MinimumFullMotionMeters, _sound.RangeMeters);
        float motion = HasCollision ? 1f : 1f - Mathf.SmoothStep(fullMotion, fullMotion + MotionFadeMeters, viewDistance);
        bool audible = viewDistance <= _sound.RangeMeters;
        if (!audible)
        {
            _sound.Stop();
            _lastWaveSeconds = -1f;
        }
        if (motion == 0f)
        {
            SetFarPose();
            return;
        }
        Vector2 wind = SamplePose(origin, weather, elapsed, motion, close);
        if (audible) AdvanceSound(elapsed, weather, wind, view, boat);
    }

    private void AdvanceSound(float elapsed, Weather weather, Vector2 wind, Vector3 view, SurveyBoat boat)
    {
        float waveTime = _sea.VoyageWaveSeconds;
        if (_lastWaveSeconds >= 0f && waveTime > _lastWaveSeconds)
            _sound.Advance(elapsed, weather.Preset == WeatherPreset.DeadCalm, wind, view, boat, waveTime);
        else if (waveTime < _lastWaveSeconds) _sound.Stop();
        _lastWaveSeconds = waveTime;
    }

    private Vector2 SamplePose(Vector2 origin, Weather weather, float elapsed, float motion, bool showChain)
    {
        Vector2 local = _placement.Anchor - origin;
        float meanLevel = _sea.MeanVoyageSurfaceLevelAtChart(_placement.Anchor);
        var wind = weather.SampleAt(new Vector3(local.X, meanLevel, local.Y)).Velocity;
        var flow = _sea.SampleVoyageWakeCurrent(local);
        var drift = (flow * CurrentDrag + wind * WindDrag).LimitLength(1f) * _placement.DriftRadius;
        float waterplaneRadius = HullRadius(_placement.Kind) * VoyageBuoyPlacement.ModelScale;
        var pose = _visuals.Trim(Buoy.WaterplanePose(local + drift, waterplaneRadius, _reverseHeading, _surface));
        if (motion < 1f) pose = RestPose(local).InterpolateWith(pose, motion);
        Body.GlobalTransform = Scaled(pose);
        if (HasCollision) Body.ForceUpdateTransform();
        _visuals.PresentWater(flow, elapsed);
        _visuals.PresentChain(new Vector3(local.X, -_placement.Depth, local.Y), showChain, snap: elapsed == 0f);
        return wind;
    }

    private void SetFarPose()
    {
        var pose = Scaled(RestPose(_placement.Anchor));
        if (Body.Transform != pose) Body.Transform = pose;
    }

    private Transform3D RestPose(Vector2 anchor) => new(new Basis(Vector3.Up, _placement.Heading),
        new Vector3(anchor.X, _sea.MeanVoyageSurfaceLevelAtChart(_placement.Anchor), anchor.Y));

    private static Transform3D Scaled(Transform3D pose) => new(pose.Basis.Scaled(ModelScale), pose.Origin);

    private void SetCollision(bool enabled)
    {
        if (HasCollision == enabled) return;
        HasCollision = enabled;
        foreach (var shape in _shapes) shape.Disabled = !enabled;
    }

    private static float HullRadius(VoyageBuoyKind kind) => kind switch
    {
        VoyageBuoyKind.BellLight => 1.0f,
        VoyageBuoyKind.WhistleSpar => 0.36f,
        VoyageBuoyKind.MooringDrum => 1.45f,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static Vector2 Horizontal(Vector3 p) => new(p.X, p.Z);
}
