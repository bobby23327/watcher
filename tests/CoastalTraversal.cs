using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class CoastalTraversal : AsyncSceneTest
{
    public const float ArrivalRadius = 0.24f;
    public const float PhysicsStep = 1.0f / 60.0f;
    public const int MaxTravelTicks = 1000;
    public static IReadOnlyList<Vector2> BeachRoute { get; } =
    [
        new Vector2(0.03f, 22.5f),
        new Vector2(-3, 25),
        new Vector2(-8, 30),
        new Vector2(-12, 35),
        new Vector2(-12, 44)
    ];
    private static readonly TimeSpan AudioMixerDrain = TimeSpan.FromMilliseconds(200);
    private int _failures;
    private StationCameraFixture _visit;
    private WatchStation _station;
    private SurveyWalker _body;

    protected override async Task RunTest()
    {
        _visit = FormerWatchStation.BridgeVisit();
        Root.AddChild(_visit);
        _station = _visit.Station;
        _body = _visit.AddWalker();
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        _body.PlaceEye(_visit.Camera.GlobalPosition);
        _visit.Camera.Fov = 74f;
        await WalkTrail(CoastalLayout.MainApproach, Vector3.Zero, true);
        await WalkTrail(CoastalLayout.MainApproach, Vector3.Zero, false);
        await CrossBridge();
        await EnterFromBeach();
        await DiveAndSurface();
        await ReturnToBeach();
        await ReleaseVisit();
        GD.Print(string.Format("Coastal traversal finished with {0} failure(s).", _failures));
        Quit(_failures > 0 ? 1 : 0);
    }

    private async Task ReleaseVisit()
    {
        StopAudioPlayers(_visit);
        var left = ToSignal(_visit, Node.SignalName.TreeExited);
        _visit.QueueFree();
        await left;
        // Godot retires Ogg playback on the audio thread rather than on the fixed physics clock.
        await Task.Delay(AudioMixerDrain);
        // Release scene-owned native wrappers before the engine unloads its bindings.
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private static void StopAudioPlayers(Node node)
    {
        if (node is AudioStreamPlayer3D spatial) spatial.Stop();
        else if (node is AudioStreamPlayer ambient) ambient.Stop();
        for (int index = 0; index < node.GetChildCount(); index++)
            StopAudioPlayers(node.GetChild(index));
    }

    private async Task CrossBridge()
    {
        var bridge = (CoastalRopeBridge)_station.RequireFixture("coastal_rope_bridge");
        _station.SetWeather(WatchStation.SeaState.Squall);
        Vector3 start = bridge.SampleDeckPosition(0.0f);
        Vector3 end = bridge.SampleDeckPosition(1.0f);
        foreach (Vector3 goal in new[] { end, start })
        {
            for (int tick = 0; tick < MaxTravelTicks; tick++)
            {
                var direction = new Vector2(goal.X, goal.Z) - FeetXz();
                if (direction.Length() < ArrivalRadius)
                    break;
                if (_body.GlobalPosition.Y < Mathf.Min(start.Y, end.Y) - 5.0f)
                {
                    Check(false, string.Format("Walker fell through the swaying deck at {0}.", _body.GlobalPosition));
                    return;
                }
                await Step(direction);
            }
            Check(FeetXz().DistanceTo(new Vector2(goal.X, goal.Z)) < ArrivalRadius, "Bridge landing unreachable.");
            if (goal == end)
            {
                await WalkTrail(CoastalLayout.SatelliteClimb, CoastalLayout.SatelliteOrigin, false);
                await WalkTrail(CoastalLayout.SatelliteClimb, CoastalLayout.SatelliteOrigin, true);
            }
        }
    }

    private async Task WalkTrail(Vector3[] points, Vector3 origin, bool reverse)
    {
        if (reverse)
        {
            points = points.ToArray();
            Array.Reverse(points);
        }
        foreach (var localPoint in points)
        {
            var point = localPoint + origin;
            await Travel(new Vector2(point.X, point.Z));
            Check(Mathf.Abs(_body.GlobalPosition.Y - point.Y) < 0.65f, string.Format("Trail grade mismatch near {0}.", point));
        }
    }

    private async Task EnterFromBeach()
    {
        _station.SetWeather(WatchStation.SeaState.DeadCalm);
        for (int tick = 0; tick < 360; tick++)
        {
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        }
        _body.PlaceEye(new Vector3(1.5f, 3.65f, 21.5f));
        foreach (Vector2 target in BeachRoute)
        {
            await Travel(target);
        }
        Check(_body.CurrentMedium == SurveyWalker.Medium.Surface, "Walker never began swimming from the shore.");
        Check(Mathf.Abs(EyeAboveWater()) < 1.0f, "Swimmer's eye should be near the local calm surface.");
    }

    private async Task DiveAndSurface()
    {
        var original = _visit.Camera.Environment;
        Input.ActionPress("survey_descend");
        for (int tick = 0; tick < 180; tick++)
        {
            await Step(Vector2.Zero);
        }
        Input.ActionRelease("survey_descend");
        Check(EyeAboveWater() < -1.0f, "Dive input did not take the observer below water.");
        var waterView = _station.GetNode<WaterlineView>("Submersion/WaterlineView");
        var wetEnvironment = waterView.GetNode<Camera3D>("FullCapture/Camera").Environment;
        Check(waterView.RendersFullResolution && waterView.Visible && _visit.Camera.Environment == original
            && wetEnvironment != null && wetEnvironment != original && wetEnvironment.FogEnabled != waterView.UsesSpectralFog,
            "The submerged view must render through its water environment.");
        var audio = _station.GetNode<ImmersionAudio>("Soundscape/Immersion");
        var filter = (AudioEffectLowPassFilter)AudioServer.GetBusEffect(AudioServer.GetBusIndex(audio.ExteriorBus), 0);
        Check(audio.WaterMix > 0.65f && filter.CutoffHz < 1500, "Diving did not filter the exterior soundscape.");
        var waterBed = audio.GetNode<AudioStreamPlayer>("WaterBed");
        Check(waterBed.VolumeLinear > 0.12f && ((AudioStreamWav)waterBed.Stream).LoopMode == AudioStreamWav.LoopModeEnum.Forward,
            "The underwater bed must be audible and loop continuously.");
        Input.ActionPress("survey_rise");
        for (int tick = 0; tick < 260; tick++)
        {
            await Step(Vector2.Zero);
        }
        Input.ActionRelease("survey_rise");
        Check(_body.CurrentMedium == SurveyWalker.Medium.Surface, "Swimmer could not resurface.");
        Check(_visit.Camera.Environment == original, "Camera optics did not recover above the waves.");
        Check(_station.GetNode<WetLens>("Submersion/WetLens").Visible, "The surfaced lens lost its residual water.");
    }

    private async Task ReturnToBeach()
    {
        foreach (Vector2 target in BeachRoute.Reverse())
        {
            await Travel(target);
        }
        Check(_body.CurrentMedium == SurveyWalker.Medium.Land && _body.IsOnFloor(), "Swimmer could not walk ashore.");
        var audio = _station.GetNode<ImmersionAudio>("Soundscape/Immersion");
        Check(audio.WaterMix == 0 && AudioServer.IsBusBypassingEffects(AudioServer.GetBusIndex(audio.ExteriorBus)), "Exterior mix did not recover.");
        Check(!_station.GetNode<WetLens>("Submersion/WetLens").Visible, "Lens film must dry completely.");
    }

    private async Task Travel(Vector2 target)
    {
        for (int tick = 0; tick < MaxTravelTicks; tick++)
        {
            var direction = target - FeetXz();
            if (direction.Length() < ArrivalRadius)
                return;
            await Step(direction);
        }
        Check(false, string.Format("Could not reach {0} from {1}.", target, _body.GlobalPosition));
    }

    private async Task Step(Vector2 direction)
    {
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        _body.AdvanceMotion(new Vector3(direction.X, 0, direction.Y).Normalized(), false, false,
            Input.GetAxis("survey_descend", "survey_rise"), PhysicsStep);
        _visit.Camera.GlobalPosition = _body.EyePosition();
    }

    private Vector2 FeetXz()
    {
        return new Vector2(_body.GlobalPosition.X, _body.GlobalPosition.Z);
    }

    private float EyeAboveWater()
    {
        var eye = _visit.Camera.GlobalPosition;
        return eye.Y - _station.SeaHeightAt(new Vector2(eye.X, eye.Z));
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            _failures += 1;
            GD.PushError(message);
        }
    }
}
