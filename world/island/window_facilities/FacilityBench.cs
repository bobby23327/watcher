using Godot;
using System;
using Watcher.Domain.Acoustics;

public partial class FacilityBench : Marker3D
{
    public enum Equipment { Diesel, SoundingLine, Reflector, Mast, Recorder }
    public event Action<Equipment> Operated;
    private const float ServiceReach = 2.65f;
    private const float FacingThreshold = 0.48f;
    private const float TestDuration = 1.35f;
    private const float DieselIdleEnergy = 1.1f;
    private const float RecorderIdleEnergy = 0.59f;
    private const float RaisedCableScale = 0.68f;
    private const string InteractionToken = "{interact}";
    private static readonly StringName InteractionAction = ControlCatalog.Interact;
    [Export] public Equipment Test { get; set; }
    [Export] public Node3D Mechanism { get; set; }
    [Export] public AudioStream Sample { get; set; }
    [Export] public string Legend { get; set; }
    [Export] public float StandHeight { get; set; }
    internal Func<bool> ValidateOperation { get; set; }
    private Label3D _readout;
    private string _legendTemplate;
    private ControlBinding? _legendBinding;
    private AudioStreamPlayer3D _sound;
    private ImmersionAudio _audio;
    internal void BindAudio(ImmersionAudio audio)
    {
        _audio = audio;
        _sound.Bus = audio.LocalBus;
    }
    private double _remaining;
    private bool _adjusted;
    private HandControl _control;
    private float _travel, _effort;
    private bool _dragged, _attemptedDetent;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Mechanism);
        ArgumentNullException.ThrowIfNull(Sample);
        ArgumentException.ThrowIfNullOrWhiteSpace(Legend);
        if (Legend.Contains(InteractionToken, StringComparison.Ordinal)) _legendTemplate = Legend;
        RefreshLegend(BindingDevice.KeyboardMouse);
        ValidateMechanism();
        BuildControl();
        _readout = new Label3D { Font = InkUiTheme.CreateWorldReadoutFont(), FontSize = 32, PixelSize = 0.0038f, OutlineSize = 4,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Modulate = new Color(0.86f,0.87f,0.72f),
            VisibilityRangeEnd = 4, Text = Legend, Visible = false };
        _sound = new AudioStreamPlayer3D { Stream = Sample, UnitSize = 0.8f, MaxDistance = 9 };
        AddChild(_readout);
        AddChild(_sound);
        SetProcess(_remaining > 0);
    }

    private void BuildControl()
    {
        bool dial = Test is Equipment.Reflector or Equipment.Recorder or Equipment.Mast;
        string path = dial ? "dial_hand_control" : "hand_control";
        _control = GD.Load<PackedScene>($"res://world/island/window_facilities/{path}.tscn").Instantiate<HandControl>();
        _control.Grip = dial ? KeeperGrip.Pinch : KeeperGrip.Cylinder;
        _control.TravelDegrees = Test == Equipment.SoundingLine ? 155 : dial ? 112 : 54;
        _control.StartDegrees = -.5f * _control.TravelDegrees;
        AddChild(_control);
        if (StandHeight <= 0) return;
        var stand = GD.Load<PackedScene>("res://world/island/window_facilities/bench_pedestal.tscn").Instantiate<Node3D>();
        stand.Scale = new(1, StandHeight, 1);
        AddChild(stand);
    }

    internal KeeperHandContact Contact(KeeperHand hand, KeeperContactPose pose = KeeperContactPose.BenchGrip) =>
        _control.Contact(hand, .25f + .75f * _effort) with { Pose = pose };

    internal void BeginGrip()
    {
        _dragged = _attemptedDetent = false;
        _travel = _adjusted ? 1f : 0f;
        _effort = 0;
    }

    internal void Drag(float distance)
    {
        if (_attemptedDetent || _remaining > 0) return;
        _travel = Mathf.Clamp(_travel + distance, 0f, 1f);
        float progress = _adjusted ? 1f - _travel : _travel;
        _dragged |= progress > .026f;
        const float detent = .58f;
        if (progress >= detent)
        {
            _attemptedDetent = true;
            Operate(releaseDetent: true);
            return;
        }
        _effort = Mathf.SmoothStep(.06f, .56f, progress);
        _control.LoadDetent(_effort);
        // Compress virtual travel at the notch while the hand loads the spring.
        float flex = progress - .11f * _effort;
        _control.SetDemand(_adjusted ? 1f - flex : flex);
    }

    internal void EndGrip(bool cancelled)
    {
        if (!cancelled && !_dragged && !_attemptedDetent) Operate();
        ResetGripDemand();
    }

    private void ResetGripDemand()
    {
        _control.LoadDetent(0);
        _control.SetDemand(_adjusted ? 1f : 0f);
        _effort = 0;
    }

    private void ValidateMechanism()
    {
        bool compatible = Test switch
        {
            Equipment.Diesel or Equipment.Recorder => Mechanism is Light3D,
            Equipment.Reflector => Mechanism is AcousticMirror,
            Equipment.Mast => Mechanism is NeedleMotion,
            Equipment.SoundingLine => true,
            _ => throw new ArgumentOutOfRangeException(nameof(Test)),
        };
        if (!compatible) throw new InvalidOperationException($"{GetPath()} cannot use {Mechanism.GetType().Name} for {Test}.");
    }

    internal PatrolInteractionChoice Choice(PatrolPlayer player, string stableId)
    {
        var choice = PatrolInteractionChoice.Aim(PatrolInteractionKind.OperateBench, this, GlobalPosition, player.Lens, stableId);
        return choice.DistanceSquared <= ServiceReach * ServiceReach && choice.Facing >= FacingThreshold &&
            CanOperateFrom(player) ? choice : default;
    }

    internal bool CanOperateFrom(PatrolPlayer player)
    {
        // The recorder is within service reach from the far side of the shelter wall.
        if (Test != Equipment.Recorder) return true;
        using var hit = InteractionRay.Cast(player, player.Lens.GlobalPosition, GlobalPosition, hitFromInside: true);
        return hit.Count == 0;
    }

    internal void RefreshLegend(BindingDevice device)
    {
        if (_legendTemplate == null) return;
        var binding = ControlBindingRuntime.ReadForPrompt(InteractionAction, device);
        if (_legendBinding == binding) return;
        _legendBinding = binding;
        Legend = _legendTemplate.Replace(InteractionToken, ControlPrompt.Label(binding), StringComparison.Ordinal);
        if (_remaining <= 0 && IsInstanceValid(_readout)) _readout.Text = Legend;
    }

    internal void ShowReadout(bool focused)
    {
        if (IsInstanceValid(_readout)) _readout.Visible = focused;
    }

    internal void Operate() => Operate(releaseDetent: false);

    private void Operate(bool releaseDetent)
    {
        if (_remaining > 0) return;
        if (ValidateOperation?.Invoke() == false)
        {
            if (releaseDetent) ResetGripDemand();
            return;
        }
        _adjusted = !_adjusted;
        if (releaseDetent) _control.ReleaseDetent(_adjusted);
        _control.SetDemand(_adjusted ? 1f : 0f);
        _effort = 0;
        _remaining = TestDuration;
        SetProcess(true);
        _readout.Text = ApplyTest();
        PlayResult();
        Operated?.Invoke(Test);
    }

    private void PlayResult()
    {
        if (_audio == null) { _sound.Play(); return; }
        _sound.Bus = _audio.NearBus;
        _audio.Voices.Play(_sound, AcousticVoiceClass.Focus);
        _audio.CaptionKey("UI_CAPTION_EQUIPMENT_RESPONSE", _sound.GlobalPosition, AcousticCaptionPriority.Interaction);
    }

    public override void _Process(double delta)
    {
        if (_remaining <= 0) return;
        _remaining -= delta;
        if (_remaining > 0) return;
        SetProcess(false);
        _readout.Text = Legend;
        if (Test == Equipment.Diesel) ((Light3D)Mechanism).LightEnergy = DieselIdleEnergy;
        if (Test == Equipment.Recorder) ((Light3D)Mechanism).LightEnergy = RecorderIdleEnergy;
    }

    private string ApplyTest()
    {
        switch (Test)
        {
            case Equipment.Diesel:
                ((Light3D)Mechanism).LightEnergy = 3.5f;
                return "油压正常";
            case Equipment.SoundingLine:
                Mechanism.Scale = new Vector3(1, _adjusted ? RaisedCableScale : 1f, 1);
                return _adjusted ? "探头已收浅" : "探头已放深";
            case Equipment.Reflector:
                ((AcousticMirror)Mechanism).DepressionDegrees = _adjusted ? -16 : -7;
                return _adjusted ? "俯角 −16°" : "俯角 −7°";
            case Equipment.Mast:
                ((NeedleMotion)Mechanism).AdvanceCalibration(0.75f);
                return "陀螺校准脉冲";
            case Equipment.Recorder:
                ((Light3D)Mechanism).LightEnergy = 2.4f;
                return "记录轨迹正常";
            default: throw new ArgumentOutOfRangeException(nameof(Test));
        }
    }
}
