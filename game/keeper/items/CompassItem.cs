using Godot;
using System;
using Watcher.Domain.Acoustics;
using Watcher.Domain.Magnetic;
using NumVec3 = System.Numerics.Vector3;

// Open-face brass mariner's pocket compass.
// Runs live both in hand and hanging on a chest hook; holding the hand's use key raises it for
// steady precision reading, and wheel / D-pad smoothly turns its spring-damped outer heading bezel.
[GlobalClass]
public partial class CompassItem : HandheldItem, IKeeperCarryPose, IKeeperItemInput
{
    private const float RaiseSeconds = 0.24f;
    private const float CarryTiltRadians = 0.46f;   // ~26 deg toward keeper eye for at-a-glance walk reading
    private const float RaisedTiltRadians = 0.94f;  // ~54 deg toward lens for clear parchment dial inspection
    private const float RaiseArc = 0.032f;
    private const float BreathPitch = 0.0020f;
    private const float BezelStepRadians = 0.15707963f; // ~9 deg smooth spring impulse per wheel notch
    private const float BezelHoldRateRadiansPerSecond = 1.65f;
    private const float GlassTapCooldownSeconds = 0.28f;
    private const float BezelSoundCooldownSeconds = 0.11f;
    private const float NeedleSeedOffset = 4.19f;
    // The authored 24.6 mm tip keeps at least 0.5 mm of clearance above the dial at this pitch.
    private const float MaxVisualDipRadians = 0.12f;

    private CompassNeedleState _needle;
    private CompassBezelState _bezel;
    private Node3D _bezelRing;
    private Node3D _needlePivot;
    private AudioStreamPlayer3D _glassTap;
    private AudioStreamPlayer3D _bezelTurn;
    private MagneticFieldService _field;
    private PatrolPlayer _observer;
    private Camera3D _lens;
    private Skeleton3D _rig;
    private float _raise;
    private float _keeperBreath;
    private float _glassTapCooldown;
    private float _bezelSoundCooldown;
    private float _bezelHoldDirection;
    private float _presentedYaw;
    private float _presentedDip;
    private bool _needleReady;

    internal float Raise => Mathf.SmoothStep(0f, 1f, _raise);
    internal float NeedleYawRadians => _presentedYaw;
    internal float NeedleDipRadians => _presentedDip;
    internal float BezelAngleRadians => _bezel.AngleRadians;
    internal float LastAnomalyIntensity { get; private set; }
    internal MagneticAnomalyKind LastAnomalyKind { get; private set; }

    public override void _Ready()
    {
        _bezelRing = GetNode<Node3D>("Model/BezelRing");
        _needlePivot = GetNode<Node3D>("Model/NeedlePivot");
        _glassTap = GetNodeOrNull<AudioStreamPlayer3D>("GlassTap");
        _bezelTurn = GetNodeOrNull<AudioStreamPlayer3D>("BezelTurn");
        ProcessPriority = 3;
        SetProcess(true);
    }

    public override void _EnterTree()
    {
        _field = MagneticFieldService.ForTree(GetTree());
    }

    public override void _ExitTree()
    {
        CancelViewing();
        _field = null;
        _needleReady = false;
    }

    public override void _Process(double elapsed)
    {
        if (!IsVisibleInTree()) return;
        float dt = (float)elapsed;
        if (dt < 0f || !float.IsFinite(dt)) return;
        _field ??= MagneticFieldService.ForTree(GetTree());

        if (_bezelHoldDirection != 0f && IsUsing)
            _bezel.Nudge(_bezelHoldDirection * BezelHoldRateRadiansPerSecond * dt);

        StepBezel(dt);
        StepNeedle(dt);
    }

    protected override void OnUseChanged(bool pressed)
    {
        if (!pressed)
        {
            _bezelHoldDirection = 0f;
            return;
        }
        if (_observer != null) return;
        var player = FindAncestor<PatrolPlayer>() ?? throw new InvalidOperationException("Only a keeper can raise the compass.");
        var rig = FindAncestor<Skeleton3D>() ?? throw new InvalidOperationException("A raised compass must be in a keeper's hand.");
        player.ClaimCompass(this, UsingHand ?? throw new InvalidOperationException("A raised compass needs an operating hand."));
        _observer = player;
        _lens = player.Lens;
        _rig = rig;
    }

    internal void AdvanceRaise(float delta)
    {
        _raise = Mathf.MoveToward(_raise, IsUsing ? 1f : 0f, delta / RaiseSeconds);
        if (!IsUsing && _raise == 0f) ReleaseView();
    }

    internal void CancelViewing()
    {
        _bezelHoldDirection = 0f;
        Use(false);
        _raise = 0f;
        ReleaseView();
    }

    internal void ResetForRestore()
    {
        CancelViewing();
        _bezel.Reset();
        _needle.Reset();
        _needleReady = false;
        if (IsNodeReady())
        {
            _bezelRing.Basis = Basis.Identity;
            _needlePivot.Basis = Basis.Identity;
        }
    }

    Transform3D? IKeeperCarryPose.CarryPose(KeeperHand hand, Transform3D carry, KeeperHandMotion signal)
    {
        float side = hand == KeeperHand.Left ? -1f : 1f;
        var grip = Grip(hand);
        var carriedItem = carry * grip.AffineInverse();
        var tiltedBasis = carriedItem.Basis * new Basis(Vector3.Right, CarryTiltRadians)
            * new Basis(Vector3.Up, -side * 0.14f);
        var carryPalm = new Transform3D(tiltedBasis, carriedItem.Origin) * grip;

        float raise = Raise;
        if (raise <= 0f || _observer == null || _lens == null || _rig == null) return carryPalm;

        _keeperBreath = signal.Breath;
        var raisedPalm = RaisedPose(hand, _keeperBreath) * grip;
        var pose = carryPalm.InterpolateWith(raisedPalm, raise);
        pose.Origin += new Vector3(side * RaiseArc * 4f * raise * (1f - raise), 0f, 0f);
        return pose;
    }

    bool IKeeperItemInput.ReceiveItemInput(InputEvent input, KeeperHand hand)
    {
        if (!IsUsing) return false;
        if (input.IsAction(ControlCatalog.FilterNext)) return HandleBezelInput(input, ControlCatalog.FilterNext, 1f);
        if (input.IsAction(ControlCatalog.FilterPrevious)) return HandleBezelInput(input, ControlCatalog.FilterPrevious, -1f);
        return false;
    }

    private bool HandleBezelInput(InputEvent input, StringName action, float direction)
    {
        ControlBinding.TryReadEvent(input, out var binding);
        if (input.IsEcho()) return true;
        bool held = ControlBinding.IsHeld(input, action);
        if (binding.IsWheel)
        {
            if (held) _bezel.Nudge(direction * BezelStepRadians);
            return true;
        }
        if (held)
        {
            _bezel.Nudge(direction * BezelStepRadians * 0.6f);
            _bezelHoldDirection = direction;
            return true;
        }
        if (Mathf.IsEqualApprox(_bezelHoldDirection, direction)) _bezelHoldDirection = 0f;
        return false;
    }

    private Transform3D RaisedPose(KeeperHand hand, float breath)
    {
        var toRig = _rig.GetGlobalTransformInterpolated().Orthonormalized().AffineInverse();
        float side = hand == KeeperHand.Left ? -1f : 1f;
        float pitchSway = _observer.Comfort.ReducedMotion ? 0f : BreathPitch * breath;
        // Raised right into lower-center lens frame, pitched toward the eye so the parchment rose reads sharply.
        var orientation = new Basis(Vector3.Right, RaisedTiltRadians + pitchSway)
            * new Basis(Vector3.Up, -side * 0.06f);
        var localOffset = new Vector3(side * 0.048f, -0.105f, -0.235f);
        return toRig * _lens.GetGlobalTransformInterpolated() * new Transform3D(orientation, localOffset);
    }

    private void StepBezel(float delta)
    {
        float angle = _bezel.Step(delta);
        _bezelRing.Basis = new Basis(Vector3.Up, -angle);

        _bezelSoundCooldown = Mathf.Max(0f, _bezelSoundCooldown - delta);
        float speed = _bezel.AngularSpeedRadiansPerSecond;
        if (_bezelTurn == null || _bezelSoundCooldown > 0f || speed < 0.25f) return;
        _bezelSoundCooldown = BezelSoundCooldownSeconds;
        _bezelTurn.VolumeDb = Mathf.Lerp(-31f, -20f, Mathf.Clamp(speed / 4.5f, 0f, 1f));
        _bezelTurn.PitchScale = Mathf.Lerp(0.92f, 1.14f, Mathf.Clamp(speed / 6f, 0f, 1f));
        PlayNearAudio(_bezelTurn);
    }

    private void StepNeedle(float delta)
    {
        var sample = _field?.SampleAtWorld(GlobalPosition) ?? MagneticSample.Nominal;
        var basis = GlobalBasis.Orthonormalized();
        float stepDt = _needleReady ? delta : 0f;
        var output = _needle.Step(sample, ToNum(basis.X), ToNum(-basis.Z),
            CompassNeedleProfile.HandheldDry, stepDt, NeedleSeedOffset);
        _needleReady = true;
        _presentedYaw = output.YawRadians;
        _presentedDip = output.DipRadians;
        LastAnomalyIntensity = output.AnomalyIntensity;
        LastAnomalyKind = sample.DominantKind;

        float visibleDip = Mathf.Clamp(output.DipRadians, -MaxVisualDipRadians, MaxVisualDipRadians);
        _needlePivot.Basis = new Basis(Vector3.Up, -output.YawRadians) * new Basis(Vector3.Right, visibleDip);
        PresentGlassTap(delta, output);
    }

    private void PresentGlassTap(float delta, in CompassNeedleOutput output)
    {
        _glassTapCooldown = Mathf.Max(0f, _glassTapCooldown - delta);
        if (_glassTap == null || _glassTapCooldown > 0f || output.GlassContactImpulse <= 0f) return;
        _glassTapCooldown = GlassTapCooldownSeconds;
        _glassTap.VolumeDb = Mathf.Lerp(-29f, -18f, Mathf.Clamp(output.GlassContactImpulse / 5.5f, 0f, 1f));
        _glassTap.PitchScale = Mathf.Lerp(0.94f, 1.12f, Mathf.Clamp(output.AnomalyIntensity, 0f, 1f));
        PlayNearAudio(_glassTap);
    }

    private void PlayNearAudio(AudioStreamPlayer3D player)
    {
        var audio = _observer?.TelescopeAudio;
        if (audio == null) player.Play();
        else
        {
            player.Bus = audio.NearBus;
            audio.Voices.Play(player, AcousticVoiceClass.Focus);
        }
    }

    private void ReleaseView()
    {
        if (_observer == null) return;
        _observer.ReleaseCompass(this);
        (_observer, _lens, _rig) = (null, null, null);
        _keeperBreath = 0f;
    }

    private T FindAncestor<T>() where T : Node
    {
        for (var node = GetParent(); node != null; node = node.GetParent())
            if (node is T match) return match;
        return null;
    }

    private static NumVec3 ToNum(Vector3 v) => new(v.X, v.Y, v.Z);
}
