using Godot;
using System;
using System.Collections.Generic;

public enum TelescopeFilter { Clear, Polarized }

// Brass draw telescope. Raised with the holding hand's use key like the radio's PTT;
// While raised, the optical view has priority for the front ring controls.
[GlobalClass]
public partial class TelescopeItem : HandheldItem, IKeeperCarryPose, IKeeperItemInput
{
    private const float RaiseSeconds = .3f, RingTurnSeconds = .18f;
    internal const float RaisedMagnification = 6f;
    // Past this point the eyecap is inside the lens near plane; the eyepiece view stands in for the tube.
    internal const float SeatedAtEye = .72f;
    private const uint WorldLayer = 1u, SeatedLayer = 1u << (KeeperBody.HiddenFromPatrolLensLayer - 1);
    // Matches build_tools.telescope(): the eyecap of the fully drawn tube sits this far above the grip.
    private const float EyecapFromGrip = .152f, EyeRelief = .022f;
    // Collapsed, each draw rests its collar on the tube below it; the eye draw rides inside the middle draw.
    private const float DrawTubeTravel = .030f, EyeDrawTravel = .041f;
    private const float BreathPitch = .0012f, RaiseArc = .04f;
    private const float FocusStartsAtStroke = .44f, FocusProbeSeconds = .085f;
    private const float SeatStartsAtStroke = .8f, SeatSettleSeconds = .16f, SeatOvershootDegrees = .4f;
    // A third of a degree: the arm spring may trail the eye, but the reticle must not wander off the field.
    private const float MaxAimDrift = .006f;
    private const float ExitPupilRadius = .004f, MaxPupilShift = .16f;
    private static readonly Basis TubeAlongView = new(Vector3.Right, Vector3.Back, Vector3.Down);

    public float Magnification => 1 + (RaisedMagnification - 1) * Raise;
    internal float Raise => Mathf.SmoothStep(0, 1, _raise);
    internal float EyeCup => TelescopeView.EyeCupAt(Raise);
    internal TelescopeFilter Filter { get; private set; }
    internal bool ViewVisible => _view.Visible;
    internal float SeatOvershootRadians
    {
        get
        {
            if (_observer == null || _observer.Comfort.ReducedMotion || _overshootRemaining == 0f) return 0f;
            float pulse = Mathf.Sin(Mathf.Pi * _overshootRemaining / SeatSettleSeconds);
            return Mathf.DegToRad(SeatOvershootDegrees) * pulse * pulse;
        }
    }

    private readonly HashSet<(ControlSource Source, ControlBinding Binding, int Step)> _ringInputs = [];
    private readonly TelescopeOptics _optics = new();
    private Node3D _frontRing, _drawTube, _eyeDraw;
    private MeshInstance3D[] _meshes;
    private TelescopeView _view;
    private TelescopeSounds _sounds;
    private PatrolPlayer _observer;
    private Camera3D _lens;
    private Skeleton3D _rig;
    private PhysicsRayQueryParameters3D _focusRay;
    private float _focusProbeIn, _overshootRemaining, _keeperBreath;
    private float _raise, _ring, _posedRaise = -1f, _posedRing = -1f;
    private uint _layers = WorldLayer;

    public override void _Ready()
    {
        _frontRing = GetNode<Node3D>("Model/FrontRing");
        _drawTube = GetNode<Node3D>("Model/DrawTube");
        _eyeDraw = GetNode<Node3D>("Model/EyeDraw");
        var meshes = GetNode("Model").FindChildren("*", "MeshInstance3D", true, false);
        _meshes = new MeshInstance3D[meshes.Count];
        for (int i = 0; i < meshes.Count; i++) _meshes[i] = (MeshInstance3D)meshes[i];
        _view = GetNode<TelescopeView>("View");
        _sounds = new(this);
        ProcessPriority = 2;
        PoseModel();
        SetProcess(false);
        SetPhysicsProcess(false);
    }

    public override void _Process(double elapsed)
    {
        float dt = (float)elapsed;
        _ring = Mathf.MoveToward(_ring, (int)Filter, dt / RingTurnSeconds);
        PoseModel();
        if (_observer == null && _ring == (int)Filter) SetProcess(false);
    }

    public override void _ExitTree()
    {
        CancelViewing();
        _focusRay?.Dispose();
        _focusRay = null;
    }

    protected override void OnUseChanged(bool pressed)
    {
        if (!pressed)
        {
            _ringInputs.Clear();
            SetRanging(false);
            if (_observer != null) _sounds.StopDraw(_observer.TelescopeAudio);
            return;
        }
        if (_observer != null) return;
        var player = FindAncestor<PatrolPlayer>() ?? throw new InvalidOperationException("Only a keeper can raise the telescope.");
        var rig = FindAncestor<Skeleton3D>() ?? throw new InvalidOperationException("A raised telescope must be in a keeper's hand.");
        player.ClaimTelescope(this, UsingHand ?? throw new InvalidOperationException("A raised telescope needs an operating hand."));
        _observer = player;
        _lens = player.Lens;
        _rig = rig;
        // The palm targets are submitted during _Process and applied later by the skeleton modifier.
        _rig.SkeletonUpdated += PresentView;
        _sounds.Draw(_observer.TelescopeAudio);
        SetProcess(true);
    }

    internal void AdvanceRaise(float delta)
    {
        float previous = _raise;
        _raise = Mathf.MoveToward(_raise, IsUsing ? 1 : 0, delta / RaiseSeconds);
        if (!IsUsing && _raise == 0f)
        {
            ReleaseView();
            return;
        }
        if (previous < 1f && _raise == 1f) _sounds.Seat(_observer.TelescopeAudio);
        AdvanceOptics(delta, previous);
    }

    private void AdvanceOptics(float delta, float previous)
    {
        bool motion = !_observer.Comfort.ReducedMotion;
        SetRanging(motion && IsUsing && Raise >= SeatedAtEye);
        if (!motion)
        {
            _optics.Reset();
            _overshootRemaining = 0f;
            return;
        }
        _optics.Advance(delta, _observer.HandExposure, _keeperBreath, IsUsing && EyeCup > 0f);
        _overshootRemaining = Mathf.Max(0f, _overshootRemaining - delta);
        if (previous < FocusStartsAtStroke && _raise >= FocusStartsAtStroke)
            _optics.Refocus((_raise - FocusStartsAtStroke) * RaiseSeconds);
        if (previous < SeatStartsAtStroke && _raise >= SeatStartsAtStroke)
            _overshootRemaining = SeatSettleSeconds - (_raise - SeatStartsAtStroke) * RaiseSeconds;
    }

    private void SetRanging(bool enabled)
    {
        if (IsPhysicsProcessing() == enabled) return;
        if (enabled)
        {
            _focusRay ??= new();
            _focusRay.CollisionMask = _observer.CollisionMask;
            var exclude = new Godot.Collections.Array<Rid> { _observer.GetRid() };
            using var nativeExclude = (Godot.Collections.Array)exclude;
            _focusRay.Exclude = exclude;
            _focusProbeIn = 0f;
        }
        else _optics.ForgetRange();
        SetPhysicsProcess(enabled);
    }

    public override void _PhysicsProcess(double elapsed)
    {
        if (!_lens.Current || _observer.Comfort.ReducedMotion) return;
        _focusProbeIn -= (float)elapsed;
        if (_focusProbeIn > 0f) return;
        _focusProbeIn = FocusProbeSeconds;

        var eye = _lens.GetCameraTransform();
        var aim = AimTangent(eye.Basis.Transposed() * -GlobalBasis.Y.Normalized());
        var direction = eye.Basis * new Vector3(aim.X, -aim.Y, -1f).Normalized();
        _focusRay.From = eye.Origin;
        _focusRay.To = eye.Origin + direction * TelescopeOptics.ProbeRangeMeters;
        using var hit = _observer.GetWorld3D().DirectSpaceState.IntersectRay(_focusRay);
        float distance = hit.Count > 0 ? eye.Origin.DistanceTo(hit["position"].AsVector3()) : float.PositiveInfinity;
        _optics.ObserveRange(distance);
    }

    internal void CancelViewing()
    {
        Use(false);
        if (_observer != null) _sounds.StopSeat(_observer.TelescopeAudio);
        _raise = 0f;
        ReleaseView();
        if (IsNodeReady()) PoseModel();
    }

    private void ReleaseView()
    {
        if (_observer == null) return;
        SetRanging(false);
        _optics.Reset();
        _overshootRemaining = _keeperBreath = 0f;
        _rig.SkeletonUpdated -= PresentView;
        _view.Conceal();
        _observer.ReleaseTelescope(this);
        (_observer, _lens, _rig) = (null, null, null);
    }

    Transform3D? IKeeperCarryPose.CarryPose(KeeperHand hand, Transform3D carry, KeeperHandMotion signal)
    {
        if (_raise <= 0) return null;
        float raise = Raise;
        _keeperBreath = signal.Breath;
        var palm = EyePose(_keeperBreath) * Grip(hand);
        var pose = carry.InterpolateWith(palm, raise);
        // Swing out past the cheek rather than through it.
        float side = hand == KeeperHand.Left ? -1 : 1;
        pose.Origin += new Vector3(side * RaiseArc * 4 * raise * (1 - raise), 0, 0);
        return pose;
    }

    // Rig-space pose with the eyecap just in front of the lens and the tube on its axis.
    private Transform3D EyePose(float breath)
    {
        var toRig = _rig.GetGlobalTransformInterpolated().Orthonormalized().AffineInverse();
        float pitch = _observer.Comfort.ReducedMotion ? 0f : BreathPitch * breath;
        var sway = new Transform3D(new Basis(Vector3.Right, pitch), Vector3.Zero);
        var seat = new Transform3D(TubeAlongView, new Vector3(0, 0, -(EyecapFromGrip + EyeRelief)));
        return toRig * _lens.GetGlobalTransformInterpolated() * sway * seat;
    }

    bool IKeeperItemInput.ReceiveItemInput(InputEvent input, KeeperHand hand)
    {
        if (!IsUsing) return false;
        if (input.IsAction(ControlCatalog.FilterNext)) return TurnRing(input, ControlCatalog.FilterNext, 1);
        if (input.IsAction(ControlCatalog.FilterPrevious)) return TurnRing(input, ControlCatalog.FilterPrevious, -1);
        return false;
    }

    internal void RestoreFilter(TelescopeFilter filter)
    {
        if (!Enum.IsDefined(filter)) throw new ArgumentOutOfRangeException(nameof(filter), filter, "Unknown telescope filter.");
        Filter = filter;
        _ring = (int)filter;
        if (IsNodeReady()) PoseModel();
    }

    private bool TurnRing(InputEvent input, StringName action, int step)
    {
        ControlBinding.TryReadEvent(input, out var binding);
        if (input.IsEcho()) return true;
        bool held = ControlBinding.IsHeld(input, action);
        var source = (ControlSource.From(input), binding, step);
        if (!held)
        {
            _ringInputs.Remove(source);
            // The release can belong to a hand command that started before raising the lens.
            return false;
        }
        if (binding.IsWheel || _ringInputs.Add(source))
        {
            int count = Enum.GetValues<TelescopeFilter>().Length;
            Filter = (TelescopeFilter)(((int)Filter + step + count) % count);
        }
        return true;
    }

    private void PoseModel()
    {
        if (_posedRing != _ring)
        {
            _posedRing = _ring;
            // A quarter turn carries the amber pip onto the index line.
            _frontRing.Rotation = Vector3.Up * (Mathf.Pi * .5f * Mathf.SmoothStep(0, 1, _ring));
        }
        float raise = Raise;
        if (_posedRaise == raise) return;
        _posedRaise = raise;
        _drawTube.Position = Vector3.Down * (DrawTubeTravel * (1 - raise));
        _eyeDraw.Position = Vector3.Down * (EyeDrawTravel * (1 - raise));
        bool seated = raise >= SeatedAtEye;
        uint layers = seated ? SeatedLayer : WorldLayer;
        if (layers == _layers) return;
        _layers = layers;
        foreach (var mesh in _meshes) mesh.Layers = layers;
        _observer?.SetTelescopeSeated(seated);
    }

    private void PresentView()
    {
        if (_raise <= 0 || !_lens.Current)
        {
            _view.Conceal();
            return;
        }
        var sea = _observer.TelescopeSea;
        TelescopeTide? tide = IsInstanceValid(sea) ? new(sea.TideLevel, sea.ClockTideExcursion) : null;
        bool motion = !_observer.Comfort.ReducedMotion;
        var tubeInEye = _lens.GlobalTransform.Inverse() * GlobalTransform;
        var eyecap = tubeInEye * (_eyeDraw.Position + Vector3.Up * EyecapFromGrip);
        var aim = motion ? AimTangent(-tubeInEye.Basis.Y.Normalized()) : Vector2.Zero;
        var pupil = motion ? (new Vector2(-eyecap.X, eyecap.Y) / ExitPupilRadius).LimitLength(MaxPupilShift) : Vector2.Zero;
        _view.Present(new(Raise, aim, pupil, _lens.Fov, _lens.KeepAspect,
            Mathf.SmoothStep(0, 1, _ring), Filter, tide, RingControls(), motion ? _optics.Effects : default));
    }

    private string RingControls()
    {
        if (!_observer.ShowButtonHints) return "";
        var device = _observer.PromptDevice;
        string next = ControlPrompt.For(ControlCatalog.FilterNext, device);
        string previous = ControlPrompt.For(ControlCatalog.FilterPrevious, device);
        return $"{next} / {previous}";
    }

    // Where the objective points, as a tangent offset from the lens axis (+X right, +Y down the screen).
    private static Vector2 AimTangent(Vector3 aim)
    {
        var across = new Vector2(aim.X, -aim.Y);
        var tangent = aim.Z < -.01f ? across / -aim.Z : across.Normalized() * MaxAimDrift;
        return tangent.LimitLength(MaxAimDrift);
    }

    private T FindAncestor<T>() where T : Node
    {
        for (var node = GetParent(); node != null; node = node.GetParent())
            if (node is T match) return match;
        return null;
    }
}
