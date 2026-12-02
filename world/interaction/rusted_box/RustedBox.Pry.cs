using Godot;
using System;
using Watcher.Domain.Acoustics;

// The pry: the held marlinspike is wedged under the lid lip, both hands take the shaft and lean on it in
// a few short jerks until the rusted seal lets go and the lid springs up on its hinge.
public partial class RustedBox
{
    private const float ReachShare = .6f, LoadPeak = .38f, LoadRelease = .55f, GiveShare = .35f, LoadShare = .55f;
    private const float FollowShare = .35f, SeatPress = .3f, BasePress = .45f, LoadPress = .5f;
    private const float TremorRate = 71f, PryDrift = .15f, ReturnPatience = .6f;
    private const float JerkVolumeDb = -15f, JerkPitch = .78f, JerkPitchStep = .07f;
    private Vector3 _pryOrigin;
    private float _returnWait;
    private bool _finishing;

    // The spike hand keeps its carry grip at the top of the shaft; the other hand closes just below it.
    // Both reuse the spike's authored grip markers so the palm frame matches how the tool is carried.
    public bool TryGetContact(PatrolPlayer player, KeeperHand hand, out KeeperHandContact contact)
    {
        contact = default;
        if (State != RustedBoxState.Prying || _spike == null) return false;
        float side = hand == KeeperHand.Left ? -1 : 1;
        var palm = ShaftGrip(hand, _spike.GetGlobalTransformInterpolated().Orthonormalized());
        var tremor = palm.Basis.Z.Normalized() * (TremorAmplitude * _press * Mathf.Sin(_elapsed * TremorRate + side));
        contact = new(palm.Translated(tremor), _spike.Profile.Grip, _spike.Profile.GripRadius, _press);
        return true;
    }

    // Where each palm closes on the wedged shaft, before the effort tremor.
    internal Transform3D ShaftGrip(KeeperHand hand, Transform3D shaft)
    {
        float along = hand == _spikeHand ? 0 : -OffHandSpacing;
        return shaft * new Transform3D(Basis.Identity, new Vector3(0, along, 0)) * _spike.Grip(hand);
    }

    internal MarlinspikeItem WedgedSpike => _spike;

    public void Released(KeeperHand hand)
    {
        _owned[KeeperHands.Slot(hand)] = false;
        if (State == RustedBoxState.Prying && !_finishing) Abort();
    }

    internal void BeginPry(PatrolPlayer player, KeeperHand hand)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (State != RustedBoxState.Closed) throw new InvalidOperationException($"{Name} is {State}, not closed.");
        if (player.Hands.GetHeld(hand) is not MarlinspikeItem spike || player.Hands.GetEquipped(hand) != spike)
            throw new InvalidOperationException($"The {hand} hand does not hold a marlinspike.");
        var start = spike.GetGlobalTransformInterpolated();
        player.Hands.Unequip(hand);
        _wedge.AddChild(spike);
        spike.GlobalTransform = start;
        spike.ResetPhysicsInterpolation();
        (_player, _spike, _spikeHand, _spikeFrom) = (player, spike, hand, spike.Transform);
        (_elapsed, _press, _jerksCued, _popped, _returnWait) = (0, 0, 0, false, 0);
        _pryOrigin = player.GlobalPosition;
        (_lidVelocity, LidSettled) = (0, true);
        State = RustedBoxState.Prying;
        foreach (var each in KeeperHands.All)
        {
            player.HandActions.Begin(each, this);
            _owned[KeeperHands.Slot(each)] = true;
        }
    }

    internal void Abort()
    {
        if (State != RustedBoxState.Prying) return;
        // Once the seal has let go the lid is open whatever the keeper does next.
        if (_popped) { Finish(); return; }
        ReleaseHands();
        State = RustedBoxState.Closed;
        _press = 0;
        // The cracked lid drops back onto its seal under its own weight.
        (_lidVelocity, LidSettled) = (0, false);
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        AdvanceHint(dt);
        if (State == RustedBoxState.Prying) AdvancePry(dt);
        else if (_spike != null) ReturnSpike(dt);
        if (!LidSettled) SwingLid(dt);
    }

    // The locker only leaves with the whole station, so a spike still in the wedge leaves with it.
    public override void _ExitTree() => Abort();

    private void AdvancePry(float dt)
    {
        if (Interrupted()) { Abort(); return; }
        _elapsed += dt;
        if (_elapsed < SeatSeconds) Seat(_elapsed / SeatSeconds);
        else if (_elapsed < PopAt) Jerk(_elapsed - SeatSeconds);
        else FollowThrough((_elapsed - PopAt) / FollowSeconds);
        if (_elapsed >= PryDuration) Finish();
    }

    private bool Interrupted() => !IsInstanceValid(_player) || !_player.HasControlInput ||
        _player.GlobalPosition.DistanceSquaredTo(_pryOrigin) > PryDrift * PryDrift || !StillEngaged(_player.Lens);

    private Transform3D Lever(float angle, float insertion)
    {
        var basis = new Basis(Vector3.Right, angle);
        return new Transform3D(basis, -(basis * _spike.PryTip) + Vector3.Back * insertion);
    }

    private void Seat(float u)
    {
        float reach = Mathf.SmoothStep(0, 1, Mathf.Min(1, u / ReachShare));
        float drive = Mathf.SmoothStep(0, 1, Mathf.Max(0, (u - ReachShare) / (1 - ReachShare)));
        var lever = Lever(Mathf.Lerp(InsertAngle, SeatAngle, drive), -InsertionTravel * (1 - drive));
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
        _spike.Transform = Lever(Mathf.Lerp(SeatAngle, JerkAngle, GiveShare * give + LoadShare * load), 0);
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
        if (!_popped) Pop();
        float release = Mathf.Lerp(SeatAngle, JerkAngle, GiveShare + LoadShare * (1 - LoadRelease));
        _spike.Transform = Lever(Mathf.Lerp(release, PopAngle, Mathf.SmoothStep(0, FollowShare, u)), 0);
        _press = (BasePress + LoadPress) * (1 - Mathf.SmoothStep(0, 1, u));
    }

    private void Pop()
    {
        _popped = true;
        (_lidVelocity, LidSettled) = (PopVelocity, false);
        Play(_snap, 1);
        Play(_creak, .92f);
        _audio?.CaptionKey("UI_CAPTION_BOX_OPENED", LipPoint, AcousticCaptionPriority.Interaction);
    }

    private void Finish()
    {
        ReleaseHands();
        State = RustedBoxState.Open;
        _press = 0;
    }

    private void ReleaseHands()
    {
        if (!IsInstanceValid(_player)) { Array.Clear(_owned); return; }
        _finishing = true;
        try
        {
            foreach (var hand in KeeperHands.All)
                if (_owned[KeeperHands.Slot(hand)]) _player.HandActions.End(hand, this);
        }
        finally { _finishing = false; }
    }

    // Wait for the hand to come free of the pry so the spike is taken straight from the wedge into the palm.
    private void ReturnSpike(float dt)
    {
        _returnWait += dt;
        if (!IsInstanceValid(_player)) throw new InvalidOperationException($"{Name} lost the keeper holding its marlinspike.");
        if (_player.Hands.CanTakeIntoHand(_spikeHand, _spike))
        {
            _player.Hands.TakeIntoHand(_spikeHand, _spike);
            _spike = null;
        }
        else if (_returnWait > ReturnPatience) ReturnSpikeNow();
    }

    // The keeper may have filled that hand from a hook meanwhile; the spike then goes to a hook instead.
    private void ReturnSpikeNow()
    {
        var hands = _player.Hands;
        if (hands.GetEquipped(_spikeHand) == null)
        {
            _wedge.RemoveChild(_spike);
            hands.Equip(_spikeHand, _spike);
        }
        else if (hands.FirstEmptyHook() is { } hook) hands.HangFromWorld(hook, _spike);
        else throw new InvalidOperationException($"No hand or hook is free to take back the marlinspike from {Name}.");
        _spike = null;
    }

    private void SwingLid(float dt)
    {
        float angle = _lid.Rotation.X;
        _lidVelocity += (-LidGravity * Mathf.Cos(angle) - LidFriction * _lidVelocity) * dt;
        angle += _lidVelocity * dt;
        if (angle >= LidStop) angle = Rebound(LidStop);
        else if (angle <= 0) angle = Rebound(0);
        _lid.Rotation = new(angle, 0, 0);
    }

    private float Rebound(float stop)
    {
        _lidVelocity *= -StopRestitution;
        if (Mathf.Abs(_lidVelocity) < SettledVelocity) (_lidVelocity, LidSettled) = (0, true);
        return stop;
    }

    private void AdvanceHint(float dt)
    {
        if (_hintTime <= 0) return;
        _hintTime -= dt;
        if (_hintTime <= 0) _readout.Visible = false;
    }

    private void Play(AudioStreamPlayer3D voice, float pitch)
    {
        voice.PitchScale = pitch;
        if (_audio == null) { voice.Play(); return; }
        voice.Bus = _audio.NearBus;
        _audio.Voices.Play(voice, AcousticVoiceClass.Focus);
    }
}
