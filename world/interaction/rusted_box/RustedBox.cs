using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Acoustics;

internal enum RustedBoxState { Closed, Prying, Open }

// A rusted deck locker on the supply quay. A held marlinspike pries the lid; the salvage inside can then be taken.
// The open state lives on this node, so it lasts for the session; no facility save format exists yet.
public partial class RustedBox : StaticBody3D, IKeeperHandAction
{
    private const float PryReach = 1.6f, PryFacing = .62f, HoldReach = 1.9f, HoldFacing = .30f;
    private const float ItemReach = 1.5f, ItemFacing = .80f;
    private const float SeatSeconds = .30f, JerkSeconds = .26f, FollowSeconds = .40f;
    private const int JerkCount = 3;
    private const float PopAt = SeatSeconds + JerkCount * JerkSeconds;
    internal const float PryDuration = PopAt + FollowSeconds;
    // Lever angles of the shaft from vertical toward the keeper, in radians about the locker's X axis.
    private const float InsertAngle = -.62f, SeatAngle = -.75f, JerkAngle = -.95f, PopAngle = -1.05f;
    private const float InsertionTravel = .028f, OffHandSpacing = .085f, TremorAmplitude = .0018f;
    private const float CrackPerJerk = .012f;
    // Hinge dynamics: gravity torque over inertia for a 0.42 m plate, hinge friction, and the stop chain.
    private const float LidGravity = 34f, LidFriction = 1.6f, LidStop = 1.78f, StopRestitution = .28f;
    private const float PopVelocity = 10.8f, SettledVelocity = .3f;
    private const float HintSeconds = 1.8f;
    private const string HoldingFull = "双手和胸前挂钩都已占满";

    [Export] public AudioStream Creak { get; set; }
    [Export] public AudioStream Snap { get; set; }
    internal RustedBoxState State { get; private set; } = RustedBoxState.Closed;
    internal float LidAngle => _lid.Rotation.X;
    internal bool LidSettled { get; private set; } = true;
    internal string LastHint { get; private set; } = "";
    internal IReadOnlyList<HandheldItem> Contents => _contents;

    private readonly List<HandheldItem> _contents = new();
    private readonly bool[] _owned = new bool[2];
    private Node3D _lid, _wedge;
    private Transform3D _wedgeRest;
    private AudioStreamPlayer3D _creak, _snap, _scrape;
    private Label3D _readout;
    private ImmersionAudio _audio;
    private PatrolPlayer _player;
    private MarlinspikeItem _spike;
    private KeeperHand _spikeHand;
    private Transform3D _spikeFrom;
    private float _elapsed, _press, _lidVelocity, _hintTime;
    private int _jerksCued;
    private bool _popped;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Creak);
        ArgumentNullException.ThrowIfNull(Snap);
        _lid = GetNode<Node3D>("Model/Lid");
        _wedge = GetNode<Node3D>("Wedge");
        _wedgeRest = _wedge.Transform;
        foreach (var node in GetNode("Contents").GetChildren())
            _contents.Add(node as HandheldItem ?? throw new InvalidOperationException($"{node.Name} in {Name} is not a handheld item."));
        if (_contents.Count == 0) throw new InvalidOperationException($"{Name} holds no salvage.");
        foreach (var item in _contents) RequireHookable(item);
        BuildVoices();
        _readout = new Label3D { FontSize = 32, PixelSize = .0038f, OutlineSize = 4, Position = new(0, 1.08f, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Modulate = new Color(.86f, .87f, .72f),
            VisibilityRangeEnd = 4, Visible = false };
        AddChild(_readout);
    }

    private static void RequireHookable(HandheldItem item)
    {
        item.BindMarkers();
        if (item.HookGrip == null || !item.HasGrip(KeeperHand.Left) || !item.HasGrip(KeeperHand.Right))
            throw new InvalidOperationException($"Salvage {item.DisplayLabel} needs both hand grips and a HookGrip.");
    }

    private void BuildVoices()
    {
        var lip = _wedgeRest.Origin;
        _creak = new AudioStreamPlayer3D { Stream = Creak, Position = lip, UnitSize = .8f, MaxDistance = 9, VolumeDb = -6 };
        _snap = new AudioStreamPlayer3D { Stream = Snap, Position = lip, UnitSize = .8f, MaxDistance = 12, VolumeDb = -9 };
        _scrape = new AudioStreamPlayer3D { Stream = Snap, Position = lip, UnitSize = .6f, MaxDistance = 6 };
        foreach (var voice in new[] { _creak, _snap, _scrape }) AddChild(voice);
    }

    internal void BindAudio(ImmersionAudio audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        _audio = audio;
        foreach (var voice in new[] { _creak, _snap, _scrape }) voice.Bus = audio.LocalBus;
    }

    internal bool Prying => State == RustedBoxState.Prying;
    internal Vector3 LipPoint => ToGlobal(_wedgeRest.Origin);

    internal PatrolInteractionChoice Choice(Camera3D eye, string stableId, bool spikeReady) => State switch
    {
        RustedBoxState.Closed when spikeReady =>
            Within(PatrolInteractionChoice.Aim(PatrolInteractionKind.PryRustedBox, this, LipPoint, eye, stableId), PryReach, PryFacing),
        RustedBoxState.Open when _spike == null => ItemChoice(eye, stableId),
        _ => default,
    };

    private PatrolInteractionChoice ItemChoice(Camera3D eye, string stableId)
    {
        PatrolInteractionChoice best = default;
        foreach (var item in _contents)
        {
            var aim = PatrolInteractionChoice.Aim(PatrolInteractionKind.TakeBoxItem, item, item.GlobalPosition, eye,
                $"{stableId}/{item.Name}");
            var choice = Within(aim, ItemReach, ItemFacing);
            if (choice.Outranks(best)) best = choice;
        }
        return best;
    }

    private static PatrolInteractionChoice Within(PatrolInteractionChoice choice, float reach, float facing) =>
        choice.DistanceSquared <= reach * reach && choice.Facing >= facing ? choice : default;

    // The keeper must keep the lip in view and in reach while leaning on the lever.
    internal bool StillEngaged(Camera3D eye)
    {
        var aim = PatrolInteractionChoice.Aim(PatrolInteractionKind.PryRustedBox, this, LipPoint, eye, "");
        return aim.DistanceSquared <= HoldReach * HoldReach && aim.Facing >= HoldFacing;
    }

    internal bool Holds(HandheldItem item) => _contents.Contains(item);

    internal void Surrender(HandheldItem item)
    {
        if (!_contents.Remove(item)) throw new ArgumentException($"{item.DisplayLabel} is not in {Name}.", nameof(item));
        if (_contents.Count == 0) ShowLabel(null);
    }

    internal void Refuse(string reason = HoldingFull)
    {
        LastHint = reason;
        _hintTime = HintSeconds;
        _readout.Text = reason;
        _readout.Visible = true;
        _audio?.Caption($"［{reason}］", LipPoint, AcousticCaptionPriority.Interaction);
    }

    internal void ShowLabel(HandheldItem item)
    {
        if (_hintTime > 0) return;
        _readout.Visible = item != null;
        if (item != null) _readout.Text = item.DisplayLabel;
    }
}
