using Godot;

internal sealed partial class VoyageRuntime
{
    private const float SearchlightDuskElevation = -0.045f;
    private const float SearchlightDawnElevation = -0.025f;
    private const float BoatLampDistanceMeters = 95f;

    private Node3D _nightLights;
    private SpotLight3D _searchlight;
    private BoatHullWetness _hullWetness;
    private BoatWake _wake;
    private BoatBreakingSpray _bowSpray;
    private Surf _coastalSpray;
    private bool _boatVisuals;
    private uint _visualPlacement;

    private void PrepareBoatEffects()
    {
        _boatVisuals = DisplayServer.GetName() != "headless";
        _nightLights = _boat.GetNode<Node3D>("Deck/NightLights");
        _searchlight = _nightLights.GetNode<SpotLight3D>("Searchlight");
        _hullWetness = new BoatHullWetness(_boat.GetNode<MeshInstance3D>(BoatHullWetness.PlatingPath),
            Sea.SampleRenderedHeight, _station.Ocean.SampleAt);
        _wake = new BoatWake(Sea);
        _bowSpray = _boat.GetNode<BoatBreakingSpray>("BreakingSpray");
        _coastalSpray = Sea.GetNode<Surf>("Surf");
        _boat.BowSlam += OnBowSlam;
    }

    private void PresentBoatEffects(float seconds)
    {
        if (!_boatVisuals) return;
        _bowSpray.Resolution = _coastalSpray.Resolution == Surf.SprayResolution.Half
            ? BoatBreakingSpray.SheetResolution.Half : BoatBreakingSpray.SheetResolution.Full;
        var pose = _boat.GetGlobalTransformInterpolated();
        float distanceSquared = pose.Origin.DistanceSquaredTo(_player.GlobalPosition);
        PresentNightLights(distanceSquared);
        if (_visualPlacement != _boat.PlacementSerial) ResetBoatHistory();
        if (_station.Clock.RateMultiplier == 0) return;
        bool nearby = distanceSquared <= NearBoatMeters * NearBoatMeters;
        _hullWetness.Advance(seconds, nearby, pose);
        var input = _boat.WakeInput;
        _wake.Advance(seconds, pose, input.PropellerPosition, _frame.Origin, input.Wind,
            input.Throttle, input.PropellerGrip, input.WaterRelativeVelocity, nearby);
    }

    private void ResetBoatHistory()
    {
        _visualPlacement = _boat.PlacementSerial;
        _wake.Reset();
        _hullWetness.Reset();
    }

    private void OnBowSlam(BoatSlam impact)
    {
        const float StemReach = 0.52f;
        var leading = new Vector3(impact.Forward.X, 0f, impact.Forward.Y) * StemReach;
        _bowSpray.EmitBowImpact(impact.Position + leading, impact.Strength);
        _hullWetness.WashBow(impact.Strength);
        if (_playerActive) _player.FeelBowImpact(impact.Strength);
    }

    private void ReleaseBoatEffects()
    {
        if (IsInstanceValid(_boat)) _boat.BowSlam -= OnBowSlam;
        _wake?.Dispose();
    }

    private void PresentNightLights(float distanceSquared)
    {
        float elevation = _station.Clock.Daylight.SunDirection.Y;
        float cutoff = _nightLights.Visible ? SearchlightDawnElevation : SearchlightDuskElevation;
        bool lit = distanceSquared <= BoatLampDistanceMeters * BoatLampDistanceMeters && elevation < cutoff;
        if (_nightLights.Visible != lit) _nightLights.Visible = lit;
        bool search = lit && _playerActive && _player.Piloting;
        if (_searchlight.Visible != search) _searchlight.Visible = search;
    }
}
