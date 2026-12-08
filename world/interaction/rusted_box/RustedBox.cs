using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Acoustics;

internal enum RustedBoxState { Closed, Prying, Open }

public partial class RustedBox : StaticBody3D, IKeeperHandAction
{
    // Hinge dynamics: gravity torque over inertia for a 0.42 m plate, hinge friction, and the stop chain.
    private const float LidGravity = 34f, LidFriction = 1.6f, LidStop = 1.78f, StopRestitution = .28f;
    private const float SettledVelocity = .3f;
    private const float HintSeconds = 1.8f;

    [Export] public AudioStreamWav Creak { get; set; }
    [Export] public AudioStream Snap { get; set; }
    internal RustedBoxState State { get; private set; } = RustedBoxState.Closed;
    internal bool OpenForSave => State == RustedBoxState.Open || _popped;
    internal float LidAngle => _lid.Rotation.X;
    internal bool LidSettled { get; private set; } = true;
    internal string LastHint { get; private set; } = "";
    internal IReadOnlyList<HandheldItem> Contents => _contents;

    private readonly record struct SalvageSlot(StringName Name, Transform3D Pose);
    private readonly Dictionary<string, SalvageSlot> _slots = new(StringComparer.Ordinal);
    private readonly List<HandheldItem> _contents = new();
    private readonly Dictionary<HandheldItem, string> _itemFocusIds = new();
    private string _focusId;
    private float _itemRadiusFromLip;
    private Node3D _lid, _wedge, _storage;
    private Transform3D _wedgeRest;
    private AudioStreamPlayer3D _creak, _snap, _scrape;
    private Label3D _readout;
    private ImmersionAudio _audio;
    private float _lidVelocity, _hintTime;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Creak);
        ArgumentNullException.ThrowIfNull(Snap);
        _lid = GetNode<Node3D>("Model/Lid");
        _wedge = GetNode<Node3D>("Wedge");
        _wedgeRest = _wedge.Transform;
        BindContents();
        BuildVoices();
        _readout = new Label3D { Font = InkUiTheme.CreateWorldReadoutFont(), FontSize = 32, PixelSize = .0038f, OutlineSize = 4, Position = new(0, 1.08f, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Modulate = new Color(.86f, .87f, .72f),
            VisibilityRangeEnd = 4, Visible = false };
        AddChild(_readout);
    }

    private void BindContents()
    {
        _storage = GetNode<Node3D>("Contents");
        foreach (var node in _storage.GetChildren())
        {
            if (node is not HandheldItem item)
                throw new InvalidOperationException($"{node.Name} in {Name} is not a handheld item.");
            if (string.IsNullOrEmpty(item.SceneFilePath) || !_slots.TryAdd(item.SceneFilePath, new(item.Name, item.Transform)))
                throw new InvalidOperationException($"{item.Name} in {Name} needs a unique salvage scene.");
            RequireHookable(item);
            _contents.Add(item);
            _itemRadiusFromLip = Mathf.Max(_itemRadiusFromLip, item.GlobalPosition.DistanceTo(LipPoint));
        }
        if (_contents.Count == 0) throw new InvalidOperationException($"{Name} holds no salvage.");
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
        // The imported clip also drives the porch door, where continuous motion needs its loop.
        var hinge = (AudioStreamWav)Creak.Duplicate();
        hinge.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;
        _creak = new AudioStreamPlayer3D { Name = "LidCreak", Stream = hinge, Position = lip,
            UnitSize = .8f, MaxDistance = 9, VolumeDb = -6 };
        _snap = new AudioStreamPlayer3D { Stream = Snap, Position = lip, UnitSize = .8f, MaxDistance = 12, VolumeDb = -9 };
        _scrape = new AudioStreamPlayer3D { Stream = Snap, Position = lip, UnitSize = .6f, MaxDistance = 6 };
        foreach (var voice in new[] { _creak, _snap, _scrape }) AddChild(voice);
    }

    internal void BindPatrol(ImmersionAudio audio, string focusId)
    {
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentException.ThrowIfNullOrWhiteSpace(focusId);
        _focusId = focusId;
        IndexItemFocus();
        _audio = audio;
        foreach (var voice in new[] { _creak, _snap, _scrape }) voice.Bus = audio.LocalBus;
    }

    internal bool Holds(HandheldItem item) => _contents.Contains(item);

    private void IndexItemFocus()
    {
        _itemFocusIds.Clear();
        foreach (var item in _contents) _itemFocusIds.Add(item, $"{_focusId}/{item.Name}");
    }

    internal void Surrender(HandheldItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!_contents.Remove(item)) throw new ArgumentException($"{item.DisplayLabel} is not in {Name}.", nameof(item));
        _itemFocusIds.Remove(item);
        if (_contents.Count == 0) ShowLabel(null);
    }

    internal void RestoreInventory(bool open, IReadOnlyList<HandheldItem> contents)
    {
        var placements = ResolvePlacements(contents);
        Abort();
        _contents.Clear();
        foreach (var (item, slot) in placements)
        {
            item.Name = slot.Name;
            if (item.GetParent() == null) _storage.AddChild(item);
            item.Dress(slot.Pose, moving: false);
            item.ResetPhysicsInterpolation();
            _contents.Add(item);
        }
        IndexItemFocus();
        State = open ? RustedBoxState.Open : RustedBoxState.Closed;
        (_popped, _lidVelocity, LidSettled) = (open, 0, true);
        _lid.Rotation = new(open ? LidStop : 0, 0, 0);
        _lid.ResetPhysicsInterpolation();
        StopCreak();
        _hintTime = 0;
        LastHint = "";
        ShowLabel(null);
    }

    private List<(HandheldItem Item, SalvageSlot Slot)> ResolvePlacements(IReadOnlyList<HandheldItem> contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        var placements = new List<(HandheldItem, SalvageSlot)>(contents.Count);
        var scenes = new HashSet<string>(StringComparer.Ordinal);
        var selected = new HashSet<HandheldItem>();
        foreach (var item in contents)
        {
            if (!IsInstanceValid(item) || item.IsQueuedForDeletion() ||
                !_slots.TryGetValue(item.SceneFilePath, out var slot) || !scenes.Add(item.SceneFilePath) ||
                (item.GetParent() != null && item.GetParent() != _storage))
                throw new ArgumentException($"{Name} needs one live item per authored salvage slot.", nameof(contents));
            RequireHookable(item);
            selected.Add(item);
            placements.Add((item, slot));
        }
        foreach (var node in _storage.GetChildren())
            if (node is not HandheldItem item || !selected.Contains(item))
                throw new InvalidOperationException($"Clear {node.Name} from {Name} before restoring its contents.");
        return placements;
    }

    internal void Refuse(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        LastHint = reason;
        _hintTime = HintSeconds;
        _readout.Text = reason;
        _readout.Visible = true;
        _audio?.CaptionKey("UI_CAPTION_HANDS_FULL", LipPoint, AcousticCaptionPriority.Interaction);
    }

    internal void ShowLabel(HandheldItem item)
    {
        if (_hintTime > 0) return;
        _readout.Visible = item != null;
        if (item != null) _readout.Text = item.DisplayLabel;
    }

    private void AdvanceHint(float dt)
    {
        if (_hintTime <= 0) return;
        _hintTime -= dt;
        if (_hintTime <= 0) _readout.Visible = false;
    }

    private void SwingLid(float dt)
    {
        float angle = LidAngle;
        _lidVelocity += (-LidGravity * Mathf.Cos(angle) - LidFriction * _lidVelocity) * dt;
        angle += _lidVelocity * dt;
        if (angle >= LidStop) angle = Rebound(LidStop);
        else if (angle <= 0) angle = Rebound(0);
        _lid.Rotation = new(angle, 0, 0);
    }

    private float Rebound(float stop)
    {
        _lidVelocity *= -StopRestitution;
        if (Mathf.Abs(_lidVelocity) < SettledVelocity)
        {
            (_lidVelocity, LidSettled) = (0, true);
            StopCreak();
        }
        return stop;
    }

    private void StopCreak()
    {
        if (_audio == null) _creak.Stop();
        else _audio.Voices.Stop(_creak);
    }
}
