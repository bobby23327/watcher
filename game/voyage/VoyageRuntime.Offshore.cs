using Godot;
using System;

internal sealed partial class VoyageRuntime
{
    private const string WithoutOffshore = "without-offshore-encounters";
    private const bool OffshoreProductionEnabled = false;
    private const float MinimumUnderWaySpeed = 0.8f;
    private const float KelpWaveDamping = 0.63f;
    private const float MovingPatchGridPerMeter = 8f;
    private const double SquallLookaheadSeconds = 60d;
    private const double MaximumContinuousEnvironmentStep = 60d;
    private readonly record struct RankedPatch(SeaSurfacePatch Description, float Distance);
    private StormFlotsamManager _flotsam;
    private SeaPhenomenonDirector _phenomena;
    private OffshorePlacement _offshorePlacement;
    private OffshoreVoyageState _storedOffshore;
    private OffshoreCanisterProgress _canisterProgress;
    private int _repairParts;
    private ulong _worldSeed;
    private double _lastOffshoreEnvironmentSeconds;
    private SeaPhenomenonFrame _offshoreFrame;
    private bool _hydrophoneDeployed;
    private bool _offshoreReplayActive = true;

    internal int OffshoreStormCycle => _flotsam?.StormCycle ?? 0;
    internal bool OffshoreEncountersEnabled => _flotsam != null;

    private void PrepareOffshore(VoyageLoadResult saved)
    {
        if (OffshoreDisabled())
        {
            _boat.Panel.SetOffshoreInstrumentsVisible(false);
            return;
        }
        _offshorePlacement = new(_chart);
        var state = saved.HasSnapshot ? saved.Snapshot.Offshore : null;
        _worldSeed = state?.WorldSeed ?? ChooseOffshoreSeed(saved);
        _flotsam = new(this, Sea, _offshorePlacement);
        _phenomena = new(this, Sea, OffshoreSuitability, SealHeight, _worldSeed, _offshorePlacement.SealSites);
        _flotsam.Reset(_worldSeed, state);
        _lastOffshoreEnvironmentSeconds = _station.Clock.PlaybackSeconds;
        PrepareOffshorePresentation();
    }

    private static bool OffshoreDisabled()
    {
        string[] args = OS.GetCmdlineUserArgs();
        if (Array.IndexOf(args, WithoutOffshore) >= 0) return true;
        return !OffshoreProductionEnabled && Array.IndexOf(args, "offshore-encounters") < 0 &&
            Array.IndexOf(args, "offshore-fixture") < 0 && Array.IndexOf(args, "offshore-probe") < 0;
    }

    private ulong ChooseOffshoreSeed(VoyageLoadResult saved) =>
        saved.HasSnapshot || Array.IndexOf(OS.GetCmdlineUserArgs(), "offshore-fixture") >= 0
            ? OffshoreSeed.FromLayout(_chart.BuoyLayout.Revision) : (ulong)Random.Shared.NextInt64(1, long.MaxValue);

    private float? SealHeight(Vector2 at)
    {
        float height = _offshorePlacement.SealHeightAt(at);
        return float.IsFinite(height) ? height : null;
    }

    private float OffshoreSuitability(SeaPhenomenonKind kind, Vector2 at)
    {
        var (habitat, clearance) = kind switch
        {
            SeaPhenomenonKind.Fog => (SeaHabitat.Fog, FogBank.ClearanceMeters),
            SeaPhenomenonKind.Ice => (SeaHabitat.Ice, IceEncounter.ClearanceMeters),
            SeaPhenomenonKind.Whale => (SeaHabitat.Whale, 45f),
            SeaPhenomenonKind.Seal => (SeaHabitat.Seal, 0f),
            SeaPhenomenonKind.Bioluminescence => (SeaHabitat.Bioluminescence, 0f),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        return _offshorePlacement.PhenomenonSuitability(habitat, at, clearance);
    }

    private void StepOffshore(float delta)
    {
        if (_flotsam == null || !_offshoreReplayActive) return;
        Vector3 boat = _boat.GlobalPosition;
        bool near = _playerActive && boat.DistanceSquaredTo(_player.GlobalPosition) <= NearBoatMeters * NearBoatMeters;
        float throttle = _player.Piloting && AllowsHandInput ? _boat.Telemetry.Throttle : 0f;
        _offshoreFrame = CapturePhenomenonFrame(boat, near, throttle, delta);
        ObserveOffshoreStorm(_offshoreFrame.EnvironmentSeconds);
        _flotsam.Step(boat, _frame.Origin, _offshoreFrame.EnvironmentSeconds, delta, near, ProtectedOffshoreObject(), _pendingCanister);
        StepStrandedFlotsam(_offshoreFrame.EnvironmentSeconds);
        _phenomena.Step(in _offshoreFrame);
        if (_boat.UsesSpeedModifier(BoatSpeedModifiers.PropellerFouling))
            _boat.SetOffshoreKelpDensity(_flotsam.KelpDensity(ToChart(_boat.OffshorePropellerPosition)));
        PublishOffshoreWater(ToChart(boat));
        StepHydrophone(_boat.LeverPosition);
        StepOffshorePresentation(near);
    }

    private SeaPhenomenonFrame CapturePhenomenonFrame(Vector3 boat, bool near, float throttle, float delta)
    {
        Vector2 velocity = _boat.VelocityXZ;
        bool underway = near && _player.Piloting && _boat.Mooring == BoatMooring.Free &&
            velocity.LengthSquared() > MinimumUnderWaySpeed * MinimumUnderWaySpeed;
        float night = Mathf.SmoothStep(0.025f, 0.22f, -_station.Clock.Daylight.SunDirection.Y);
        var weather = _station.Ocean;
        var air = weather.SampleAt(boat);
        _boatWind = air.Velocity;
        _sampledBoatWind = true;
        return new(_station.Clock.PlaybackSeconds, delta, boat, _frame.Origin, BoatDrive.Forward(_boat.GlobalRotation.Y),
            velocity, air, Sea.MeanVoyageSurfaceLevelAt(Xz(boat)), Sea.WaveRmsMeters, night,
            weather.IsFormalSquallApproaching(SquallLookaheadSeconds), underway, throttle);
    }

    private void ObserveOffshoreStorm(double now)
    {
        double elapsed = now - _lastOffshoreEnvironmentSeconds;
        _lastOffshoreEnvironmentSeconds = now;
        if (elapsed <= 0d || elapsed > MaximumContinuousEnvironmentStep) return;
        var weather = _station.Ocean;
        bool formal = weather.ControlMode != WeatherControlMode.PresetPreview;
        bool squall = weather.CurrentStage?.Sea == WatchStation.SeaState.Squall;
        _flotsam.Drift.ObserveStorm(formal, squall, _boatWind, now, _station.Clock.Hour, _worldSeed,
            ToChart(_player.GlobalPosition), ToChart(_boat.GlobalPosition));
        _flotsam.ObserveStorm(formal, squall, Sea.WaveRmsMeters, elapsed, now, ProtectedOffshoreObject());
    }

    private void PublishOffshoreWater(Vector2 boat)
    {
        RankedPatch first = new(default, float.PositiveInfinity), second = first;
        foreach (var item in _flotsam.Items)
        {
            if (item.Kind != FlotsamKind.Kelp) continue;
            var patch = new SeaSurfacePatch(SeaSurfaceKind.ShortWaveDamp, SnapDampingCenter(item.ChartXZ), item.Radius,
                KelpWaveDamping * item.Fade);
            RankOffshorePatch(patch, boat, ref first, ref second);
        }
        if (_phenomena.IceDamping is { } ice)
            RankOffshorePatch(ToWaterPatch(SeaSurfaceKind.ShortWaveDamp, ice), boat, ref first, ref second);
        var frame = new SeaSurfaceFrame(first.Description, second.Description,
            ToWaterPatch(SeaSurfaceKind.WhaleFootprint, _phenomena.WhaleFootprint),
            ToWaterPatch(SeaSurfaceKind.Bioluminescence, _phenomena.Bioluminescence));
        Sea.SetSeaSurfaceModulation(in frame, _offshoreFrame.NightFactor);
    }

    private static void RankOffshorePatch(SeaSurfacePatch patch, Vector2 boat, ref RankedPatch first, ref RankedPatch second)
    {
        float distance = Mathf.Max(0f, patch.ChartXZ.DistanceTo(boat) - patch.Radius);
        if (distance < first.Distance)
        {
            second = first;
            first = new(patch, distance);
        }
        else if (distance < second.Distance) second = new(patch, distance);
    }

    private SeaSurfacePatch ToWaterPatch(SeaSurfaceKind kind, SeaPhenomenonPatch? value)
    {
        if (value is not { } patch) return default;
        Vector2 center = patch.Center + _frame.Origin;
        float strength = patch.Strength;
        return kind switch
        {
            SeaSurfaceKind.ShortWaveDamp => new(kind, SnapDampingCenter(center), patch.Width * 0.5f, strength),
            SeaSurfaceKind.WhaleFootprint => new(kind, center, patch.Width * 0.5f, strength, patch.Age),
            SeaSurfaceKind.Bioluminescence => new(kind, center, patch.Length * 0.5f, strength, patch.Width * 0.5f, 0f, -patch.Yaw),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    // Damping edges span meters. Sub-decimeter drift needlessly invalidates the CPU waterline cache.
    private static Vector2 SnapDampingCenter(Vector2 chart) => (chart * MovingPatchGridPerMeter).Round() / MovingPatchGridPerMeter;

    private Vector2 ToChart(Vector3 local) => _frame.ChartPoint(Xz(local));

    private void RebaseOffshore(Vector3 shift)
    {
        _flotsam?.Rebase(shift);
        _strandedFlotsam?.Rebase(shift);
        RebaseOffshoreSound(shift);
    }

    private OffshoreVoyageState CaptureOffshore()
    {
        if (_flotsam == null && _storedOffshore == null) return null;
        var weather = _station.Ocean.CaptureFormalResume();
        return _flotsam == null ? _storedOffshore with { WeatherResume = weather } :
            _flotsam.Capture(_boat.HullCondition, _repairParts, _boat.PropellerFouling, _canisterProgress, weather) with
            { PendingCanisterId = _pendingCanister == 0 ? null : _pendingCanister };
    }

    private void RestoreOffshore(OffshoreVoyageState state)
    {
        _storedOffshore = state;
        if (_flotsam == null) return;
        _repairParts = state?.RepairParts ?? 0;
        _canisterProgress = state?.CanisterProgress ?? OffshoreCanisterProgress.Unfound;
        _flotsam.Reset(_worldSeed, state);
        _strandedFlotsam?.Clear();
        _phenomena.Reset();
        Sea.SetSeaSurfaceModulation(default, 0f);
        _lastOffshoreEnvironmentSeconds = _station.Clock.PlaybackSeconds;
        ResetOffshorePresentation();
        if (state?.PendingCanisterId is { } id) RestoreHoistedCanister(id);
    }

    internal void ForceOffshoreEncounter(SeaPhenomenonKind kind, Vector2 at, float night = 0f)
    {
        if (_phenomena == null) throw new InvalidOperationException("Offshore encounters must be enabled for the replay.");
        _offshoreFrame = CapturePhenomenonFrame(_boat.GlobalPosition, near: true, throttle: 0f, delta: 0f) with { NightFactor = night };
        _phenomena.ForceEncounter(kind, at, in _offshoreFrame);
    }

    internal void SetOffshoreForReplay(bool active)
    {
        if (_flotsam == null) return;
        _offshoreReplayActive = active;
        _boat.Panel.SetOffshoreInstrumentsVisible(active);
        _phenomena.Reset();
        if (active) return;
        _boat.SetOffshoreKelpDensity(0f);
        _flotsam.Step(_boat.GlobalPosition, _frame.Origin, _station.Clock.PlaybackSeconds, 0f, false, 0, 0);
        _strandedFlotsam?.Clear();
        Sea.SetSeaSurfaceModulation(default, 0f);
        ResetOffshorePresentation();
        _station.Audio.SetOffshoreFog(0f);
    }

    internal void SetOffshoreReplayItems(FlotsamVisualItem[] items) => _flotsam?.SetReplayItems(items);
    internal void SetStormDriftReplay(OffshoreDriftState state) => _flotsam.Drift.Restore(state);
    internal bool StormDriftReplayReady => !_flotsam.Drift.HasPendingTracks;
    internal bool TryOffshoreReplayHook(ulong id, out Vector3 at)
    {
        at = default;
        if (_flotsam == null || !ResolveOffshoreHook(id, out var target)) return false;
        at = target.Position;
        return true;
    }
}
