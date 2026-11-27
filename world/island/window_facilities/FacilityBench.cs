using Godot;
using System;

public partial class FacilityBench : Marker3D
{
    public enum Equipment { Diesel, SoundingLine, Reflector, Mast, Recorder }
    private const float ServiceReach = 2.65f;
    private const float FacingThreshold = 0.48f;
    private const float TestDuration = 1.35f;
    private const float DieselIdleEnergy = 1.1f;
    private const float RecorderIdleEnergy = 0.59f;
    [Export] public Equipment Test { get; set; }
    [Export] public Node3D Mechanism { get; set; }
    [Export] public AudioStream Sample { get; set; }
    [Export] public string Legend { get; set; }
    private Label3D _readout;
    private AudioStreamPlayer3D _sound;
    private double _remaining;
    private bool _adjusted;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Mechanism);
        ArgumentNullException.ThrowIfNull(Sample);
        ArgumentException.ThrowIfNullOrWhiteSpace(Legend);
        ValidateMechanism();
        _readout = new Label3D { FontSize = 32, PixelSize = 0.0038f, OutlineSize = 4,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Modulate = new Color(0.86f,0.87f,0.72f),
            VisibilityRangeEnd = 4, Text = Legend, Visible = false };
        _sound = new AudioStreamPlayer3D { Stream = Sample, UnitSize = 0.8f, MaxDistance = 9 };
        AddChild(_readout);
        AddChild(_sound);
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

    internal PatrolInteractionChoice Choice(Camera3D eye, string stableId)
    {
        var choice = PatrolInteractionChoice.Aim(PatrolInteractionKind.OperateBench, this, GlobalPosition, eye, stableId);
        return choice.DistanceSquared <= ServiceReach * ServiceReach && choice.Facing >= FacingThreshold ? choice : default;
    }

    internal void ShowReadout(bool focused)
    {
        if (IsInstanceValid(_readout)) _readout.Visible = focused;
    }

    internal void Operate()
    {
        if (_remaining > 0) return;
        _adjusted = !_adjusted;
        _remaining = TestDuration;
        _readout.Text = ApplyTest();
        _sound.Play();
    }

    public override void _Process(double delta)
    {
        if (_remaining <= 0) return;
        _remaining -= delta;
        if (_remaining > 0) return;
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
                Mechanism.Scale = new Vector3(1, _adjusted ? 0.68f : 1, 1);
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
