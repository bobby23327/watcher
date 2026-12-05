using Godot;
using System;

internal sealed partial class VoyageRuntime
{
    private const float NightLightsDuskElevation = -0.045f;
    private const float NightLightsDawnElevation = -0.025f;
    private const float BoatLampDistanceMeters = 95f;
    private const float SearchlightActiveDistanceMeters = 150f;
    private const float SearchlightWarmupSeconds = 0.085f;
    private const float SearchlightVoltageCoupling = 0.45f;
    private const float SearchlightDaylightScatterFloor = 0.06f;
    private const float SearchlightDenseMistFogScale = 0.58f;
    private const float SearchlightRainReferenceRate = 28f;
    private const double SearchlightDriftWrapSeconds = 1200d;
    private const float SearchlightEnergyEpsilon = 0.002f;
    private const string DeckShaderPath = "res://game/voyage/boat/boat_deck_wet.gdshader";
    private static readonly StringName DeckDownhillParameter = "launch_deck_downhill";
    private static readonly StringName SearchlightWaterParameter = "launch_searchlight_origin_range";
    private static readonly StringName BowFillWaterParameter = "launch_bow_fill_origin_range";

    private Node3D _nightLights;
    private SearchlightFog _searchlightFog;
    private float _searchlightBaseEnergy;
    private float _searchlightBaseFogEnergy;
    private float _bowFillBaseEnergy;
    private float _searchlightWarmth;
    private float _publishedSearchlightEnergy = -1f;
    private float _publishedSearchlightFogEnergy = -1f;
    private float _publishedBowFillEnergy = -1f;
    private BoatHullWetness _hullWetness;
    private BoatWake _wake;
    private BoatDeckFlood _deckFlood;
    private RenderedWaterDepthSampler _sampleFloodEntries;
    private ShaderMaterial _deckMaterial;
    private Vector2 _deckDownhill;
    private Vector4 _searchlightWaterPose;
    private Vector4 _bowFillWaterPose;
    private BoatBreakingSpray _bowSpray;
    private Surf _coastalSpray;
    private bool _boatVisuals;
    private uint _visualPlacement;

    private void PrepareBoatEffects()
    {
        _boatVisuals = DisplayServer.GetName() != "headless";
        _nightLights = _boat.GetNode<Node3D>("Deck/NightLights");
        var searchlight = _boat.Panel.Searchlight;
        _searchlightFog = searchlight.GetNode<SearchlightFog>("Scatter");
        _searchlightBaseEnergy = searchlight.LightEnergy;
        _searchlightBaseFogEnergy = searchlight.LightVolumetricFogEnergy;
        _bowFillBaseEnergy = _boat.DeckDevices.BowFill.LightEnergy;
        _searchlightWarmth = searchlight.Visible ? 1f : 0f;
        _boat.Panel.Command += OperatePanel;
        _sampleFloodEntries = Sea.SampleRenderedDepths;
        _hullWetness = new BoatHullWetness(_boat.GetNode<MeshInstance3D>(BoatHullWetness.PlatingPath),
            _sampleFloodEntries, _station.Ocean.SampleAt);
        _wake = new BoatWake(Sea);
        _bowSpray = _boat.GetNode<BoatBreakingSpray>("BreakingSpray");
        _coastalSpray = Sea.GetNode<Surf>("Surf");
        _boat.BowSlam += OnBowSlam;
        _boat.WheelKicked += _player.FeelHelmKick;
        _deckFlood = new(_boat.DeckProfile);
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
        PresentBoatLighting(seconds, pose.Origin, distanceSquared, advancing);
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

    private void PresentBoatLighting(float seconds, Vector3 boatPosition, float playerDistanceSquared, bool advancing)
    {
        _bowSpray.Resolution = _coastalSpray.Resolution == Surf.SprayResolution.Half
            ? BoatBreakingSpray.SheetResolution.Half : BoatBreakingSpray.SheetResolution.Full;
        PresentNightLights(playerDistanceSquared);
        float cameraDistanceSquared = GetViewport()?.GetCamera3D() is { } eye
            ? boatPosition.DistanceSquaredTo(eye.GlobalPosition) : playerDistanceSquared;
        bool searchlightWithinRange = cameraDistanceSquared <= SearchlightActiveDistanceMeters * SearchlightActiveDistanceMeters;
        PresentSearchlightOptics(seconds, searchlightWithinRange, advancing);
        if (_boat.Panel.Searchlight.IsVisibleInTree())
            _searchlightFog.PresentVisibility(GetViewport().GetCamera3D());
        PresentSearchlightWater(searchlightWithinRange);
        if (_deckDownhill.IsEqualApprox(_deckFlood.Downhill)) return;
        _deckDownhill = _deckFlood.Downhill;
        _deckMaterial.SetShaderParameter(DeckDownhillParameter, _deckDownhill);
    }

    private void PresentSearchlightOptics(float seconds, bool withinRange, bool advancing)
    {
        var searchlight = _boat.Panel.Searchlight;
        if (!searchlight.IsVisibleInTree())
        {
            _searchlightWarmth = 0f;
            return;
        }
        if (!withinRange) return;

        bool warmStep = advancing && seconds > 0f;
        _searchlightWarmth = warmStep
            ? MathF.Min(1f, _searchlightWarmth + seconds / SearchlightWarmupSeconds)
            : 1f;
        float filament = _searchlightWarmth * _searchlightWarmth * (3f - 2f * _searchlightWarmth);
        float voltage = warmStep ? Mathf.Lerp(1f, _electrical.VoltageScale, SearchlightVoltageCoupling) : 1f;
        float power = filament * voltage;

        var origin = searchlight.GetGlobalTransformInterpolated().Origin;
        var atmosphere = _station.Ocean.SampleNavigationLightAtmosphere(origin, out float rainRate);
        float wallCover = _station.Ocean.CloudWallCoverAt(origin);
        float rainFactor = Mathf.Clamp(rainRate / SearchlightRainReferenceRate, 0f, 1f);
        UpdateSearchlightScatter(atmosphere.Daylight, wallCover, rainFactor, filament);

        float denseMist = Mathf.Clamp(wallCover * 0.85f + rainFactor * 0.45f, 0f, 1f);
        float fogEnergyScale = Mathf.Lerp(1f, SearchlightDenseMistFogScale, denseMist);
        ApplySearchlightEnergies(searchlight, _boat.DeckDevices.BowFill, power, fogEnergyScale);
        _boat.DeckDevices.SetLensWarmth(power);
    }

    private void UpdateSearchlightScatter(float daylight, float wallCover, float rainFactor, float filament)
    {
        // Suppress artificial scatter in daylight and yield to real cloud-wall mist or heavy rain to prevent whiteout.
        float daylightKeep = Mathf.Lerp(1f, SearchlightDaylightScatterFloor,
            Mathf.SmoothStep(0.08f, 0.65f, daylight));
        float realMistYield = 1f - Mathf.Clamp(wallCover * 0.72f + rainFactor * 0.32f, 0f, 0.76f);
        float warmShift = Mathf.Clamp(wallCover * 0.65f + rainFactor * 0.35f, 0f, 1f);
        float driftPhase = (float)(_station.Clock.PlaybackSeconds % SearchlightDriftWrapSeconds);
        _searchlightFog.ApplyEnvironment(daylightKeep * realMistYield * filament, warmShift, driftPhase);
    }

    private void ApplySearchlightEnergies(SpotLight3D searchlight, OmniLight3D bowFill, float power, float fogEnergyScale)
    {
        float targetEnergy = _searchlightBaseEnergy * power;
        if (Mathf.Abs(targetEnergy - _publishedSearchlightEnergy) > SearchlightEnergyEpsilon)
        {
            _publishedSearchlightEnergy = targetEnergy;
            searchlight.LightEnergy = targetEnergy;
        }
        float targetFogEnergy = _searchlightBaseFogEnergy * fogEnergyScale;
        if (Mathf.Abs(targetFogEnergy - _publishedSearchlightFogEnergy) > SearchlightEnergyEpsilon)
        {
            _publishedSearchlightFogEnergy = targetFogEnergy;
            searchlight.LightVolumetricFogEnergy = targetFogEnergy;
        }
        float targetBowEnergy = _bowFillBaseEnergy * power;
        if (Mathf.Abs(targetBowEnergy - _publishedBowFillEnergy) > SearchlightEnergyEpsilon)
        {
            _publishedBowFillEnergy = targetBowEnergy;
            bowFill.LightEnergy = targetBowEnergy;
        }
    }

    private void PresentSearchlightWater(bool withinRange)
    {
        var searchlight = _boat.Panel.Searchlight;
        var bowFill = _boat.DeckDevices.BowFill;
        PresentLampWaterPose(searchlight, withinRange ? searchlight.SpotRange : 0f, SearchlightWaterParameter, ref _searchlightWaterPose);
        PresentLampWaterPose(bowFill, withinRange ? bowFill.OmniRange : 0f, BowFillWaterParameter, ref _bowFillWaterPose);
    }

    private void PresentLampWaterPose(Light3D light, float range, StringName parameter, ref Vector4 displayed)
    {
        var pose = Vector4.Zero;
        if (range > 0f && light.IsVisibleInTree())
        {
            var origin = light.GetGlobalTransformInterpolated().Origin;
            pose = new(origin.X, origin.Y, origin.Z, range);
        }
        if (displayed == pose) return;
        Sea.SetInstanceShaderParameter(parameter, pose);
        displayed = pose;
    }

    private void ResetBoatHistory()
    {
        _visualPlacement = _boat.PlacementSerial;
        _searchlightWarmth = _boat.Panel.Searchlight.Visible ? 1f : 0f;
        _deckFlood.Reset();
        _wake.Reset();
        _hullWetness.Reset();
        ResetBoatSystemsHistory();
    }

    private void OnBowSlam(BoatSlam impact)
    {
        if (_boat.UsesSpeedModifier(BoatSpeedModifiers.HullDamage) && impact.Strength > SurveyBoat.WaveDamageThreshold)
            _boat.ApplyWaveSlamWear(impact.Strength, SoundBoatDepth(Xz(impact.Position)));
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
        }
        if (_boatVisuals && IsInstanceValid(_station))
        {
            _station.Ocean.Rain.ClearLaunchCover();
            ClearSearchlightWater();
        }
        _wake?.Dispose();
        _deckFlood?.Dispose();
    }

    private void ClearSearchlightWater()
    {
        var sea = Sea;
        if (!IsInstanceValid(sea)) return;
        sea.SetInstanceShaderParameter(SearchlightWaterParameter, Vector4.Zero);
        sea.SetInstanceShaderParameter(BowFillWaterParameter, Vector4.Zero);
    }

    private void PresentNightLights(float distanceSquared)
    {
        float elevation = _station.Clock.Daylight.SunDirection.Y;
        float cutoff = _nightLights.Visible ? NightLightsDawnElevation : NightLightsDuskElevation;
        bool lit = distanceSquared <= BoatLampDistanceMeters * BoatLampDistanceMeters && elevation < cutoff;
        if (_nightLights.Visible != lit) _nightLights.Visible = lit;
    }
}
