using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Move = PatrolPlayer.Movement;

// Bounds the idle layer on a bare floor: alive but restrained at rest, deeper breaths after a sprint, silent on the move.
public partial class KeeperIdleLayerTest : WatchStartupTest
{
    private const string Forward = "survey_forward", Sprint = "survey_fast";
    private const float SettleSeconds = 1.6f, RestSeconds = 9f, ExertedSeconds = 3f;
    private const float WalkSeconds = 1.1f, WalkFadeSeconds = .35f, SprintSeconds = 5.5f;
    private const float PelvisOffsetCeiling = .012f, SilentDelta = 1e-4f;
    private const float MinimumBreath = .003f, MinimumSway = .002f, MinimumEffort = .35f, BreathGain = 1.2f;
    private static readonly float BodyAngleCeiling = Mathf.DegToRad(2.5f);
    private static readonly Vector3 HeadCeiling = new(Mathf.DegToRad(2f), Mathf.DegToRad(3f), Mathf.DegToRad(2f));
    private static readonly Vector3 SprintStart = new(0, .035f, 26);
    private PatrolPlayer _player;
    private KeeperBody _body;

    protected override async Task RunTest()
    {
        var arena = BuildArena();
        Root.AddChild(arena);
        try
        {
            _player.SetControlled(true);
            _body = _player.GetNode<KeeperBody>("Keeper");
            float rested = await CheckRest();
            await CheckWalkingSilence();
            await CheckExertedBreath(rested);
        }
        finally
        {
            Input.ActionRelease(Forward);
            Input.ActionRelease(Sprint);
            arena.QueueFree();
            await ToSignal(arena, Node.SignalName.TreeExited);
        }
        GD.Print("Keeper idle layer passed: bounded rest, deeper breaths after exertion, silent while walking.");
        Quit();
    }

    private Node3D BuildArena()
    {
        var floor = new StaticBody3D { Position = Vector3.Down * .5f };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(24, 1, 64) } });
        var arena = new Node3D();
        _player = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        _player.Position = Vector3.Up * .035f;
        arena.AddChild(floor);
        arena.AddChild(_player);
        return arena;
    }

    private async Task<float> CheckRest()
    {
        await Sample(SettleSeconds);
        var rest = await Sample(RestSeconds);
        Require(_player.CurrentMovement == Move.Standing, $"The keeper did not stand still ({_player.CurrentMovement}).");
        CheckBounded(rest, "rest");
        float breath = BreathRange(rest);
        float sway = rest.Max(delta => Mathf.Abs(delta.PelvisOffset.X));
        GD.Print($"Rested idle: breath range {Mathf.RadToDeg(breath):F2}°, peak sway {sway * 1000:F1} mm, " +
            $"peak head yaw {Mathf.RadToDeg(rest.Max(delta => Mathf.Abs(delta.HeadAngles.Y))):F2}°.");
        Require(breath > MinimumBreath && sway > MinimumSway, "Standing still produced no idle motion.");
        return breath;
    }

    private async Task CheckWalkingSilence()
    {
        Input.ActionPress(Forward);
        try
        {
            await Sample(WalkFadeSeconds);
            var walking = await Sample(WalkSeconds - WalkFadeSeconds);
            Require(_player.CurrentMovement == Move.Walking, $"The keeper did not walk ({_player.CurrentMovement}).");
            CheckFinite(walking, "walk");
            float peak = walking.Max(Magnitude);
            GD.Print($"Walking idle residue {peak:E2}.");
            Require(peak < SilentDelta, $"The idle layer kept moving the body while walking ({peak:E2}).");
        }
        finally { Input.ActionRelease(Forward); }
    }

    private async Task CheckExertedBreath(float rested)
    {
        _player.PlaceVoyager(SprintStart, 0, 0, Vector3.Zero);
        await Sample(SettleSeconds);
        Input.ActionPress(Forward);
        Input.ActionPress(Sprint);
        try { await Sample(SprintSeconds); }
        finally
        {
            Input.ActionRelease(Sprint);
            Input.ActionRelease(Forward);
        }
        await Sample(SettleSeconds);
        float effort = _body.Signals.Effort;
        var exerted = await Sample(ExertedSeconds);
        CheckBounded(exerted, "post-sprint rest");
        float breath = BreathRange(exerted);
        GD.Print($"Post-sprint idle: effort {effort:F2}, breath range {Mathf.RadToDeg(breath):F2}° " +
            $"against rested {Mathf.RadToDeg(rested):F2}°.");
        Require(effort > MinimumEffort, $"The sprint left too little exertion to test ({effort:F2}).");
        Require(breath > rested * BreathGain, "Breathing did not deepen after the sprint.");
    }

    private async Task<KeeperLayerDelta[]> Sample(float seconds)
    {
        int frames = Mathf.CeilToInt(seconds * Engine.PhysicsTicksPerSecond);
        var deltas = new List<KeeperLayerDelta>(frames);
        for (int frame = 0; frame < frames; frame++)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            deltas.Add(_body.LayerDelta(KeeperBodyLayerSlot.Idle));
        }
        return deltas.ToArray();
    }

    // Only breath lifts the chest about its pitch axis, so its range isolates breathing from shifts and fidgets.
    private static float BreathRange(KeeperLayerDelta[] deltas) =>
        deltas.Max(delta => delta.ChestAngles.X) - deltas.Min(delta => delta.ChestAngles.X);

    private static void CheckBounded(KeeperLayerDelta[] deltas, string phase)
    {
        CheckFinite(deltas, phase);
        for (int i = 0; i < deltas.Length; i++)
        {
            var delta = deltas[i];
            Require(delta.PelvisOffset.Length() <= PelvisOffsetCeiling,
                $"Idle pelvis offset {delta.PelvisOffset} exceeded its ceiling during {phase} at frame {i}.");
            Require(Within(delta.PelvisAngles, Vector3.One * BodyAngleCeiling) &&
                Within(delta.ChestAngles, Vector3.One * BodyAngleCeiling),
                $"Idle trunk angles {delta.PelvisAngles} / {delta.ChestAngles} exceeded their ceiling during {phase} at frame {i}.");
            Require(Within(delta.HeadAngles, HeadCeiling),
                $"Idle head angles {delta.HeadAngles} exceeded their ceiling during {phase} at frame {i}.");
        }
    }

    private static void CheckFinite(KeeperLayerDelta[] deltas, string phase) =>
        Require(deltas.All(delta => float.IsFinite(Magnitude(delta))), $"The idle layer produced a non-finite delta during {phase}.");

    private static bool Within(Vector3 value, Vector3 ceiling) =>
        Mathf.Abs(value.X) <= ceiling.X && Mathf.Abs(value.Y) <= ceiling.Y && Mathf.Abs(value.Z) <= ceiling.Z;

    private static float Magnitude(KeeperLayerDelta delta) => delta.PelvisOffset.Length() + delta.PelvisAngles.Length() +
        delta.ChestAngles.Length() + delta.HeadAngles.Length();
}
