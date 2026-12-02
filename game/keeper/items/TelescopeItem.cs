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
    private const float SeatedAtEye = .72f;
    private const uint WorldLayer = 1u, HeadLayer = 1u << 17;
    // Matches build_tools.telescope(): the eyecap of the fully drawn tube sits this far above the grip.
    private const float EyecapFromGrip = .152f, EyeRelief = .022f;
    // Collapsed, each draw rests its collar on the tube below it; the eye draw rides inside the middle draw.
    private const float DrawTubeTravel = .030f, EyeDrawTravel = .041f;
    private const float BreathPitch = .0012f, RaiseArc = .04f;
    // A third of a degree: the arm spring may trail the eye, but the reticle must not wander off the field.
    private const float MaxAimDrift = .006f;
    private static readonly Basis TubeAlongView = new(Vector3.Right, Vector3.Back, Vector3.Down);

    public float Magnification => 1 + (RaisedMagnification - 1) * Raise;
    internal float Raise => Mathf.SmoothStep(0, 1, _raise);
    internal TelescopeFilter Filter { get; private set; }
    internal bool ViewVisible => _view.Visible;

    private readonly HashSet<(ControlSource Source, ControlBinding Binding, int Step)> _ringInputs = [];
    private Node3D _frontRing, _drawTube, _eyeDraw;
    private MeshInstance3D[] _meshes;
    private TelescopeView _view;
    private PatrolPlayer _observer;
    private Camera3D _lens;
    private Skeleton3D _rig;
    private float _raise, _ring;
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
        ProcessPriority = 2;
        PoseModel();
    }

    public override void _Process(double elapsed)
    {
        float dt = (float)elapsed;
        _ring = Mathf.MoveToward(_ring, (int)Filter, dt / RingTurnSeconds);
        PoseModel();
    }

    public override void _ExitTree()
    {
        CancelViewing();
        PoseModel();
    }

    protected override void OnUseChanged(bool pressed)
    {
        if (!pressed)
        {
            _ringInputs.Clear();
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
    }

    internal void AdvanceRaise(float delta)
    {
        _raise = Mathf.MoveToward(_raise, IsUsing ? 1 : 0, delta / RaiseSeconds);
        if (_raise == 0f) ReleaseView();
    }

    internal void CancelViewing()
    {
        Use(false);
        _raise = 0f;
        ReleaseView();
    }

    private void ReleaseView()
    {
        if (_observer == null) return;
        _rig.SkeletonUpdated -= PresentView;
        _view.Conceal();
        _observer.ReleaseTelescope(this);
        (_observer, _lens, _rig) = (null, null, null);
    }

    Transform3D? IKeeperCarryPose.CarryPose(KeeperHand hand, Transform3D carry, KeeperHandMotion signal)
    {
        if (_raise <= 0) return null;
        float raise = Raise;
        var palm = EyePose(signal.Breath) * Grip(hand);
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
        var sway = new Transform3D(new Basis(Vector3.Right, BreathPitch * breath), Vector3.Zero);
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
        float raise = Raise, ring = Mathf.SmoothStep(0, 1, _ring);
        _drawTube.Position = Vector3.Down * (DrawTubeTravel * (1 - raise));
        _eyeDraw.Position = Vector3.Down * (EyeDrawTravel * (1 - raise));
        // A quarter turn carries the amber pip from the side onto the index line.
        _frontRing.Rotation = new Vector3(0, Mathf.Pi * .5f * ring, 0);
        uint layers = raise > SeatedAtEye ? HeadLayer : WorldLayer;
        if (layers == _layers) return;
        _layers = layers;
        foreach (var mesh in _meshes) mesh.Layers = layers;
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
        _view.Present(new(Raise, AimTangent(), _lens.Fov, _lens.KeepAspect,
            Mathf.SmoothStep(0, 1, _ring), Filter, tide, RingControls()));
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
    private Vector2 AimTangent()
    {
        var aim = _lens.GlobalBasis.Transposed() * -GlobalBasis.Y.Normalized();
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
