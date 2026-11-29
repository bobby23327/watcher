using Godot;
using System;

internal sealed partial class VoyageRuntime
{
    private const float SearchlightDuskElevation = -0.045f;
    private const float SearchlightDawnElevation = -0.025f;
    private const float BoatLampDistanceMeters = 95f;
    private const string DeckShaderPath = "res://game/voyage/boat/boat_deck_wet.gdshader";
    private static readonly StringName DeckDownhillParameter = "launch_deck_downhill";

    private Node3D _nightLights;
    private BoatHullWetness _hullWetness;
    private BoatWake _wake;
    private BoatDeckFlood _deckFlood;
    private RenderedWaterDepthSampler _sampleFloodEntries;
    private ShaderMaterial _deckMaterial;
    private Vector2 _deckDownhill;
    private BoatBreakingSpray _bowSpray;
    private Surf _coastalSpray;
    private bool _boatVisuals;
    private uint _visualPlacement;

    private void PrepareBoatEffects()
    {
        _boatVisuals = DisplayServer.GetName() != "headless";
        _nightLights = _boat.GetNode<Node3D>("Deck/NightLights");
        _boat.Panel.Command += OperatePanel;
        _hullWetness = new BoatHullWetness(_boat.GetNode<MeshInstance3D>(BoatHullWetness.PlatingPath),
            Sea.SampleRenderedHeight, _station.Ocean.SampleAt);
        _wake = new BoatWake(Sea);
        _bowSpray = _boat.GetNode<BoatBreakingSpray>("BreakingSpray");
        _coastalSpray = Sea.GetNode<Surf>("Surf");
        _boat.BowSlam += OnBowSlam;
        _boat.WheelKicked += _player.FeelHelmKick;
        _deckFlood = new(_boat.DeckProfile);
        _sampleFloodEntries = Sea.SampleRenderedDepths;
        Sea.BindLaunchDeckFlood(_deckFlood);
        if (_boatVisuals) BindDeckFinish();
        PrepareBoatSystems();
        _bowSpray.SprayRising += OnRisingSpray;
    }

    private void PresentBoatEffects(float seconds)
    {
        var pose = _boat.GetGlobalTransformInterpolated();
        float distanceSquared = pose.Origin.DistanceSquaredTo(_player.GlobalPosition);
        if (_visualPlacement != _boat.PlacementSerial) ResetBoatHistory();
        bool nearby = distanceSquared <= NearBoatMeters * NearBoatMeters;
        bool advancing = _station.Clock.RateMultiplier > 0;
        _deckFlood.Advance(advancing ? seconds : 0f, pose, nearby, _sampleFloodEntries);
        if (!_boatVisuals) return;
        if (nearby && _boat.IsVisibleInTree()) _station.Ocean.Rain.SetLaunchCover(pose);
        else _station.Ocean.Rain.ClearLaunchCover();
        PresentBoatLighting(distanceSquared);
        if (!advancing) return;
        _hullWetness.Advance(seconds, nearby, pose);
        var input = _boat.WakeInput;
        _wake.Advance(seconds, pose, input.PropellerPosition, _frame.Origin, input.Wind,
            input.Throttle, input.PropellerGrip, input.WaterRelativeVelocity, nearby);
    }

    private void BindDeckFinish()
    {
        var mesh = _boat.GetNode<MeshInstance3D>(BoatHullWetness.PlatingPath);
        for (int i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
        {
            if (mesh.GetActiveMaterial(i) is not ShaderMaterial original || original.Shader.ResourcePath != DeckShaderPath) continue;
            _deckMaterial ??= (ShaderMaterial)original.Duplicate();
            // Flood drainage and the visit's cloud shadows both update this per-launch material.
            _deckMaterial.ResourceLocalToScene = true;
            mesh.SetSurfaceOverrideMaterial(i, _deckMaterial);
        }
        if (_deckMaterial == null) throw new InvalidOperationException("The launch must have a wet timber deck material.");
        _deckMaterial.SetShaderParameter("launch_deck_flood", _deckFlood.Texture);
        _deckMaterial.SetShaderParameter("launch_deck_domain", _deckFlood.Domain);
    }

    private void PresentBoatLighting(float distanceSquared)
    {
        _bowSpray.Resolution = _coastalSpray.Resolution == Surf.SprayResolution.Half
            ? BoatBreakingSpray.SheetResolution.Half : BoatBreakingSpray.SheetResolution.Full;
        PresentNightLights(distanceSquared);
        if (_deckDownhill.IsEqualApprox(_deckFlood.Downhill)) return;
        _deckDownhill = _deckFlood.Downhill;
        _deckMaterial.SetShaderParameter(DeckDownhillParameter, _deckDownhill);
    }

    private void ResetBoatHistory()
    {
        _visualPlacement = _boat.PlacementSerial;
        _deckFlood.Reset();
        _wake.Reset();
        _hullWetness.Reset();
        ResetBoatSystemsHistory();
    }

    private void OnBowSlam(BoatSlam impact)
    {
        const float StemReach = 0.52f;
        var leading = new Vector3(impact.Forward.X, 0f, impact.Forward.Y) * StemReach;
        _bowSpray.EmitBowImpact(impact.Position + leading, impact.Strength);
        _hullWetness.WashBow(impact.Strength);
        var aft = -leading.Normalized();
        var sprayVelocity = _boat.LinearVelocity + aft * (5.0f + 2.0f * impact.Strength)
            + Vector3.Up * (4f + 3f * impact.Strength);
        _windscreen.Splash(impact.Position + leading, sprayVelocity, impact.Strength);
        if (_playerActive) _player.FeelBowImpact(impact.Strength);
    }

    private void OnRisingSpray(Vector3 origin, Vector3 velocity, float strength) => _windscreen.Splash(origin, velocity, strength);

    private void ReleaseBoatEffects()
    {
        if (IsInstanceValid(_boat))
        {
            _boat.BowSlam -= OnBowSlam;
            _boat.WheelKicked -= _player.FeelHelmKick;
            _boat.Panel.Command -= OperatePanel;
            _bowSpray.SprayRising -= OnRisingSpray;
            ReleaseBoatSystems();
            if (_boatVisuals && IsInstanceValid(_station)) _station.Ocean.Rain.ClearLaunchCover();
        }
        _wake?.Dispose();
        _deckFlood?.Dispose();
    }

    private void PresentNightLights(float distanceSquared)
    {
        float elevation = _station.Clock.Daylight.SunDirection.Y;
        float cutoff = _nightLights.Visible ? SearchlightDawnElevation : SearchlightDuskElevation;
        bool lit = distanceSquared <= BoatLampDistanceMeters * BoatLampDistanceMeters && elevation < cutoff;
        if (_nightLights.Visible != lit) _nightLights.Visible = lit;
    }
}
