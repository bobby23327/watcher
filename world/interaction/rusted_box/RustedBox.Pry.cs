using Godot;
using System;
using Watcher.Domain.Acoustics;

public partial class RustedBox
{
    internal static event Action AnyBoxOpened;
    private const float SeatSeconds = .30f, JerkSeconds = .26f, FollowSeconds = .40f;
    private const int JerkCount = 3;
    private const float PopAt = SeatSeconds + JerkCount * JerkSeconds;
    internal const float PryDuration = PopAt + FollowSeconds;
    private const float InsertAngle = -.62f, SeatAngle = -.75f, JerkAngle = -.95f, PopAngle = -1.05f;
    private const float InsertionTravel = .028f, OffHandSpacing = .085f, TremorAmplitude = .0018f;
    private const float BraceWristTurn = .85f, BraceLeverYaw = .33f, GripReachTolerance = .045f;
    private const float CrackPerJerk = .012f, PopVelocity = 10.8f;
    private const float ReachShare = .6f, LoadPeak = .38f, LoadRelease = .55f, GiveShare = .35f, LoadShare = .55f;
    private const float FollowShare = .35f, SeatPress = .3f, BasePress = .45f, LoadPress = .5f;
    private const float TremorRate = 71f, PryDrift = .15f;
    private const float JerkVolumeDb = -15f, JerkPitch = .78f, JerkPitchStep = .07f;
    private readonly bool[] _owned = new bool[KeeperHands.All.Length];
    private PatrolPlayer _player;
    private MarlinspikeItem _spike;
    private KeeperHand _spikeHand;
    private Transform3D _spikeFrom;
    private Vector3 _pryOrigin;
    private float _elapsed, _press;
    private int _jerksCued;
    private bool _popped;
    private bool _watchingReadout;

    public bool TryGetContact(PatrolPlayer player, KeeperHand hand, out KeeperHandContact contact)
    {
        contact = default;
        if (State != RustedBoxState.Prying || !ReferenceEquals(player, _player)) return false;
        var palm = ShaftGrip(hand, _spike.GetGlobalTransformInterpolated().Orthonormalized());
        float side = hand == KeeperHand.Left ? -1 : 1;
        var tremor = palm.Basis.Z.Normalized() * (TremorAmplitude * _press * Mathf.Sin(_elapsed * TremorRate + side));
        contact = new(palm.Translated(tremor), _spike.Profile.Grip, _spike.Profile.GripRadius, _press);
        return true;
    }

    internal Transform3D ShaftGrip(KeeperHand hand, Transform3D shaft) => ShaftGrip(_spike, _spikeHand, hand, shaft);

    private static Transform3D ShaftGrip(MarlinspikeItem spike, KeeperHand spikeHand, KeeperHand hand, Transform3D shaft)
    {
        if (hand == spikeHand) return shaft * spike.Grip(hand);
        // Turning around the shaft lets the bracing wrist approach from its own shoulder without crowding the lead hand.
        float angle = hand == KeeperHand.Left ? BraceWristTurn : -BraceWristTurn;
        return shaft * new Transform3D(new Basis(Vector3.Up, angle), Vector3.Down * OffHandSpacing) * spike.Grip(hand);
    }

    private static bool CanGripShaft(PatrolPlayer player, MarlinspikeItem spike, KeeperHand spikeHand, Transform3D shaft)
    {
        foreach (var hand in KeeperHands.All)
        {
            var contact = new KeeperHandContact(ShaftGrip(spike, spikeHand, hand, shaft),
                spike.Profile.Grip, spike.Profile.GripRadius, 0);
            if (!player.CanGripContact(hand, contact, GripReachTolerance)) return false;
        }
        return true;
    }

    internal MarlinspikeItem WedgedSpike => _spike;

    public void Released(KeeperHand hand)
    {
        _owned[KeeperHands.Slot(hand)] = false;
        Abort();
    }

    internal bool BeginPry(PatrolPlayer player, KeeperHand hand)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!IsInsideTree() || IsQueuedForDeletion() || !TryPryTool(player, hand, PryAim(player), out var spike)) return false;
        player.Hands.LoanMarlinspike(hand, spike, _wedge);
        (_player, _spike, _spikeHand, _spikeFrom) = (player, spike, hand, spike.Transform);
        (_elapsed, _press, _jerksCued, _popped) = (0, 0, 0, false);
        _pryOrigin = player.GlobalPosition;
        State = RustedBoxState.Prying;
        SetPhysicsProcess(true);
        AcquireHands();
        return true;
    }

    private void AcquireHands()
    {
        foreach (var hand in KeeperHands.All)
        {
            _player.HandActions.Begin(hand, this);
            _owned[KeeperHands.Slot(hand)] = true;
        }
    }

    internal void Abort()
    {
        if (State != RustedBoxState.Prying) return;
        if (!_popped) (_lidVelocity, LidSettled) = (0, LidAngle == 0);
        FinishPry(_popped);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_watchingReadout)
        {
            _readout.VisibilityChanged += WakeForReadout;
            _watchingReadout = true;
        }
        float dt = (float)delta;
        AdvanceHint(dt);
        if (State == RustedBoxState.Prying) AdvancePry(dt);
        if (!LidSettled) SwingLid(dt);
        if (State != RustedBoxState.Prying && LidSettled && _hintTime <= 0f && !_readout.Visible)
            SetPhysicsProcess(false);
    }

    private void WakeForReadout()
    {
        // A refusal can replace a visible salvage label without emitting a new visibility signal.
        if (_readout.Visible) SetPhysicsProcess(true);
    }

    public override void _EnterTree() => SetPhysicsProcess(true);

    public override void _ExitTree()
    {
        Abort();
        if (!_watchingReadout) return;
        _readout.VisibilityChanged -= WakeForReadout;
        _watchingReadout = false;
    }

    private void AdvancePry(float dt)
    {
        if (Interrupted()) { Abort(); return; }
        _elapsed += dt;
        if (_elapsed < SeatSeconds) Seat(_elapsed / SeatSeconds);
        else if (_elapsed < PopAt) Jerk(_elapsed - SeatSeconds);
        else FollowThrough((_elapsed - PopAt) / FollowSeconds);
        if (!_popped && !CanContinueGripping())
        {
            Abort();
            return;
        }
        if (!_popped && _elapsed >= PopAt) Pop();
        if (_elapsed >= PryDuration) FinishPry(open: true);
    }

    private bool CanContinueGripping() => _elapsed < SeatSeconds
        ? CanLoadShaft(_player, _spike, _spikeHand)
        : CanGripShaft(_player, _spike, _spikeHand, _spike.GlobalTransform);

    private bool Interrupted() => !IsInstanceValid(_player) || !CanWorkOnFoot(_player) ||
        _player.GlobalPosition.DistanceSquaredTo(_pryOrigin) > PryDrift * PryDrift ||
        !CanSeeLip(_player, PryAim(_player), HoldReach, HoldFacing);

    private static Transform3D Lever(MarlinspikeItem spike, KeeperHand leadingHand, float angle, float insertion)
    {
        // The lower grip sits farther from its shoulder, so the shaft angles toward that side.
        float yaw = leadingHand == KeeperHand.Right ? -BraceLeverYaw : BraceLeverYaw;
        var basis = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, angle);
        return new Transform3D(basis, -(basis * spike.PryTip) + Vector3.Back * insertion);
    }

    private void Seat(float u)
    {
        float reach = Mathf.SmoothStep(0, 1, Mathf.Min(1, u / ReachShare));
        float drive = Mathf.SmoothStep(0, 1, Mathf.Max(0, (u - ReachShare) / (1 - ReachShare)));
        var lever = Lever(_spike, _spikeHand, Mathf.Lerp(InsertAngle, SeatAngle, drive), -InsertionTravel * (1 - drive));
        _spike.Transform = _spikeFrom.InterpolateWith(lever, reach);
        _press = SeatPress * drive;
    }

    private void Jerk(float t)
    {
        int jerk = Mathf.Min(JerkCount - 1, (int)(t / JerkSeconds));
        float u = t / JerkSeconds - jerk;
        if (jerk >= _jerksCued) CueJerk(jerk);
        float load = Mathf.SmoothStep(0, LoadPeak, u) * (1 - LoadRelease * Mathf.SmoothStep(.5f, 1, u));
        // Each jerk leaves the seal a little more broken, so the lever rests lower afterwards.
        float give = (jerk + Mathf.SmoothStep(.3f, .5f, u)) / JerkCount;
        _spike.Transform = Lever(_spike, _spikeHand, Mathf.Lerp(SeatAngle, JerkAngle, GiveShare * give + LoadShare * load), 0);
        _lid.Rotation = new(CrackPerJerk * JerkCount * give * (.6f + .4f * load), 0, 0);
        _press = BasePress + LoadPress * load;
    }

    private void CueJerk(int jerk)
    {
        _jerksCued = jerk + 1;
        _scrape.VolumeDb = JerkVolumeDb;
        Play(_scrape, JerkPitch + JerkPitchStep * jerk);
    }

    private void FollowThrough(float u)
    {
        float release = Mathf.Lerp(SeatAngle, JerkAngle, GiveShare + LoadShare * (1 - LoadRelease));
        _spike.Transform = Lever(_spike, _spikeHand, Mathf.Lerp(release, PopAngle, Mathf.SmoothStep(0, FollowShare, u)), 0);
        _press = (BasePress + LoadPress) * (1 - Mathf.SmoothStep(0, 1, u));
    }

    private void Pop()
    {
        _popped = true;
        (_lidVelocity, LidSettled) = (PopVelocity, false);
        Play(_snap, 1);
        Play(_creak, .92f);
        AnyBoxOpened?.Invoke();
        _audio?.CaptionKey("UI_CAPTION_BOX_OPENED", LipPoint, AcousticCaptionPriority.Interaction);
    }

    private void FinishPry(bool open)
    {
        // Ending our contacts calls Released, so publish the result before withdrawing either hand.
        State = open ? RustedBoxState.Open : RustedBoxState.Closed;
        _press = 0;
        if (!IsInstanceValid(_player)) throw new InvalidOperationException($"{Name} lost the keeper holding its marlinspike.");
        foreach (var hand in KeeperHands.All)
            if (_owned[KeeperHands.Slot(hand)]) _player.HandActions.End(hand, this);
        _player.Hands.ReturnMarlinspike(_spikeHand, _spike);
        (_player, _spike) = (null, null);
    }

    private void Play(AudioStreamPlayer3D voice, float pitch)
    {
        voice.PitchScale = pitch;
        if (_audio == null) { voice.Play(); return; }
        voice.Bus = _audio.NearBus;
        _audio.Voices.Play(voice, AcousticVoiceClass.Focus);
    }
}
