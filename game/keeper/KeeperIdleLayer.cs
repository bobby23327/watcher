using Godot;
using System;
using Move = PatrolPlayer.Movement;

internal enum KeeperIdleFidget { None, ShoulderSettle, LookAround, GlanceDown }

internal readonly record struct KeeperIdlePose(Vector3 PelvisOffset, Vector3 PelvisAngles, Vector3 ChestAngles,
    Vector3 HeadAngles)
{
    public static KeeperIdlePose operator +(KeeperIdlePose a, KeeperIdlePose b) => new(
        a.PelvisOffset + b.PelvisOffset, a.PelvisAngles + b.PelvisAngles,
        a.ChestAngles + b.ChestAngles, a.HeadAngles + b.HeadAngles);

    public static KeeperIdlePose operator *(KeeperIdlePose pose, float weight) => new(
        pose.PelvisOffset * weight, pose.PelvisAngles * weight, pose.ChestAngles * weight, pose.HeadAngles * weight);
}

// Breath, slow weight shifts and seeded fidgets while the keeper stands still. Amplitudes stay below what
// reads through the first-person carry, and the layer gets out of the way within a quarter second of moving.
internal sealed class KeeperIdleLayer : IKeeperBodyLayer
{
    private const float FadeInSeconds = 1.1f, FadeOutSeconds = .22f;
    private const float StillGait = .05f, StillCrouch = .05f;
    private static readonly float HeadYawCeiling = Mathf.DegToRad(3f), HeadPitchCeiling = Mathf.DegToRad(2f);
    private readonly Breath _breath = new();
    private readonly WeightShift _shift = new();
    private readonly Fidgets _fidgets = new();
    private float _presence;

    public KeeperMotionFrame Apply(KeeperMotionFrame frame, in KeeperLayerContext context)
    {
        float dt = context.Dt;
        if (!float.IsFinite(dt) || dt < 0)
            throw new ArgumentOutOfRangeException(nameof(context), dt, "The idle layer needs a finite, non-negative frame time.");
        if (context.Reset) Reset();
        bool settled = Settled(context);
        _presence = Mathf.MoveToward(_presence, settled ? 1 : 0, dt / (settled ? FadeInSeconds : FadeOutSeconds));
        var pose = _breath.Advance(context.Motion.Effort, dt) + _shift.Advance(dt) + _fidgets.Advance(dt, _presence >= 1);
        if (_presence <= 0) return frame;
        return Add(frame, Steady(pose) * Mathf.SmoothStep(0, 1, _presence));
    }

    private void Reset()
    {
        _presence = 0;
        _breath.Reset();
        _shift.Reset();
        _fidgets.Reset();
    }

    private static bool Settled(in KeeperLayerContext context)
    {
        var player = context.Player;
        var locomotion = context.Locomotion;
        return player.CurrentMovement == Move.Standing && locomotion.Mode == KeeperBaseMotion.Ground &&
            !player.Piloting && !player.InspectingHooks && !player.PresentingBoatTransfer &&
            locomotion.Gait < StillGait && locomotion.Crouch < StillCrouch;
    }

    // Breath steadying and a fidget can coincide; the neck never adds more than the ceiling on top of the clip.
    private static KeeperIdlePose Steady(KeeperIdlePose pose) => pose with
    {
        HeadAngles = new(Mathf.Clamp(pose.HeadAngles.X, -HeadPitchCeiling, HeadPitchCeiling),
            Mathf.Clamp(pose.HeadAngles.Y, -HeadYawCeiling, HeadYawCeiling), pose.HeadAngles.Z),
    };

    private static KeeperMotionFrame Add(KeeperMotionFrame frame, KeeperIdlePose pose) => frame with
    {
        PelvisOffset = frame.PelvisOffset + pose.PelvisOffset,
        PelvisAngles = frame.PelvisAngles + pose.PelvisAngles,
        ChestAngles = frame.ChestAngles + pose.ChestAngles,
        HeadAngles = frame.HeadAngles + pose.HeadAngles,
    };

    private static float Ease(float t)
    {
        t = Mathf.Clamp(t, 0, 1);
        return t * t * t * (t * (6 * t - 15) + 10);
    }

    private static float Range(Random random, float min, float max) => min + (max - min) * random.NextSingle();

    private static float Side(Random random) => random.Next(2) == 0 ? -1 : 1;

    private sealed class Breath
    {
        private const int Seed = 0x1D1E;
        // Breaths per second at rest and straight after a sprint or climb.
        private const float RestedRate = .24f, ExertedRate = .52f;
        private const float ExertedDepthGain = 1.6f, DepthJitter = .15f, InhaleShare = .4f;
        private const float ChestLift = .010f, PelvisRise = .0008f, HeadSteadying = .6f;
        private Random _random = new(Seed);
        private float _cycle, _depth = 1;

        internal void Reset()
        {
            _random = new(Seed);
            _cycle = 0;
            _depth = 1;
        }

        internal KeeperIdlePose Advance(float effort, float dt)
        {
            _cycle += dt * Mathf.Lerp(RestedRate, ExertedRate, effort);
            if (_cycle >= 1)
            {
                _cycle %= 1;
                _depth = 1 + DepthJitter * (2 * _random.NextSingle() - 1);
            }
            float breath = _depth * (1 + ExertedDepthGain * effort) * Shape(_cycle);
            float chest = ChestLift * breath;
            return new(Vector3.Up * (PelvisRise * breath), default, Vector3.Right * chest,
                Vector3.Right * (-HeadSteadying * chest));
        }

        // Every cycle starts and ends empty, so a new depth never steps the pose; the short inhale reads as breathing in.
        private static float Shape(float cycle) => cycle < InhaleShare
            ? Ease(cycle / InhaleShare) : 1 - Ease((cycle - InhaleShare) / (1 - InhaleShare));
    }

    private sealed class WeightShift
    {
        private const int Seed = 0x5EA7;
        private const float HoldMin = 2.6f, HoldMax = 6.2f, TransitMin = 1.4f, TransitMax = 2.4f;
        private const float CentreChance = .25f, CentreSpread = .15f, SideMin = .45f;
        private const float PelvisSway = .0075f, PelvisDrop = .0018f;
        private static readonly float PelvisRoll = Mathf.DegToRad(1.5f), PelvisYaw = Mathf.DegToRad(.7f);
        private Random _random;
        private float _from, _to, _elapsed, _transit, _hold;

        internal WeightShift() => Reset();

        internal void Reset()
        {
            _random = new(Seed);
            _from = _to = _elapsed = 0;
            _transit = 1;
            _hold = Range(_random, HoldMin, HoldMax);
        }

        internal KeeperIdlePose Advance(float dt)
        {
            _elapsed += dt;
            if (_elapsed >= _transit + _hold) Plan();
            return Pose(Mathf.Lerp(_from, _to, Ease(_elapsed / _transit)));
        }

        private void Plan()
        {
            _from = _to;
            _to = NextStance();
            _elapsed = 0;
            _transit = Range(_random, TransitMin, TransitMax);
            _hold = Range(_random, HoldMin, HoldMax);
        }

        private float NextStance()
        {
            if (Mathf.Abs(_from) >= SideMin && _random.NextSingle() < CentreChance)
                return Range(_random, -CentreSpread, CentreSpread);
            float side = _from > 0 ? -1 : _from < 0 ? 1 : Side(_random);
            return side * Range(_random, SideMin, 1);
        }

        // The unloaded hip drops, which leans the lumbar spine back over the sway by about the sway itself.
        // Counter-rotating the chest by the same angle then leaves the head level and nearly where it was.
        private static KeeperIdlePose Pose(float load)
        {
            var pelvis = new Vector3(0, PelvisYaw * load, PelvisRoll * load);
            return new(new(PelvisSway * load, -PelvisDrop * load * load, 0), pelvis, -pelvis, default);
        }
    }

    private sealed class Fidgets
    {
        private const int Seed = 0x0F1D;
        private const float GapMin = 3.2f, GapMax = 8.5f, ScaleMin = .7f, Rise = .3f, Fall = .4f;
        private const float SettleDip = .0025f, HeadLevelling = .8f, LookFirstReach = .75f, LookLinger = .35f;
        private static readonly float ShoulderRoll = Mathf.DegToRad(.8f), ShoulderYaw = Mathf.DegToRad(.45f);
        private static readonly float LookChestYaw = Mathf.DegToRad(.6f), LookHeadYaw = Mathf.DegToRad(2.1f);
        private static readonly float LookLift = Mathf.DegToRad(.35f);
        private static readonly float GlancePitch = Mathf.DegToRad(1.6f), GlanceYaw = Mathf.DegToRad(.6f);
        private static readonly (float Min, float Max) SettleSpan = (1.4f, 1.9f), LookSpan = (3.2f, 4.5f),
            GlanceSpan = (1.8f, 2.6f);
        private static readonly KeeperIdleFidget[] Repertoire =
            [KeeperIdleFidget.ShoulderSettle, KeeperIdleFidget.LookAround, KeeperIdleFidget.GlanceDown];
        private Random _random;
        private KeeperIdleFidget _kind, _last;
        private float _elapsed, _duration, _gap, _side, _scale;

        internal Fidgets() => Reset();

        internal void Reset()
        {
            _random = new(Seed);
            _kind = _last = KeeperIdleFidget.None;
            _gap = Range(_random, GapMin, GapMax);
        }

        internal KeeperIdlePose Advance(float dt, bool settled)
        {
            if (_kind == KeeperIdleFidget.None) return Wait(dt, settled);
            _elapsed += dt;
            if (_elapsed < _duration) return Pose(_elapsed / _duration) * _scale;
            _last = _kind;
            _kind = KeeperIdleFidget.None;
            _gap = Range(_random, GapMin, GapMax);
            return default;
        }

        // The countdown only runs while fully settled, so a fidget never starts during a fade.
        private KeeperIdlePose Wait(float dt, bool settled)
        {
            if (settled) _gap -= dt;
            if (_gap <= 0) Begin();
            return default;
        }

        private void Begin()
        {
            var choices = Array.FindAll(Repertoire, kind => kind != _last);
            _kind = choices[_random.Next(choices.Length)];
            var span = _kind switch
            {
                KeeperIdleFidget.ShoulderSettle => SettleSpan,
                KeeperIdleFidget.LookAround => LookSpan,
                KeeperIdleFidget.GlanceDown => GlanceSpan,
                _ => throw new InvalidOperationException($"Unscheduled idle fidget {_kind}."),
            };
            _duration = Range(_random, span.Min, span.Max);
            _side = Side(_random);
            _scale = Range(_random, ScaleMin, 1);
            _elapsed = 0;
        }

        private KeeperIdlePose Pose(float t) => _kind switch
        {
            KeeperIdleFidget.ShoulderSettle => ShoulderSettle(Envelope(t)),
            KeeperIdleFidget.LookAround => LookAround(t),
            KeeperIdleFidget.GlanceDown => new(default, default, default,
                new(-GlancePitch * Envelope(t), _side * GlanceYaw * Envelope(t), 0)),
            _ => throw new InvalidOperationException($"Idle fidget {_kind} has no pose."),
        };

        private KeeperIdlePose ShoulderSettle(float weight)
        {
            var chest = new Vector3(0, _side * ShoulderYaw, _side * ShoulderRoll) * weight;
            var head = new Vector3(0, -chest.Y, -HeadLevelling * chest.Z);
            return new(Vector3.Down * (SettleDip * weight), default, chest, head);
        }

        // The gaze drifts out, lingers, then eases a little further before returning, so no two scans read alike.
        private KeeperIdlePose LookAround(float t)
        {
            float weight = Envelope(t) * (LookFirstReach + (1 - LookFirstReach) * Ease((t - LookLinger) / LookLinger));
            var chest = new Vector3(0, _side * LookChestYaw * weight, 0);
            return new(default, default, chest, new(LookLift * weight, _side * LookHeadYaw * weight, 0));
        }

        private static float Envelope(float t) => Ease(t / Rise) * (1 - Ease((t - (1 - Fall)) / Fall));
    }
}
