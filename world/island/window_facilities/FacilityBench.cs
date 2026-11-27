using Godot;
using System;

public partial class FacilityBench : Marker3D
{
    public enum Equipment { Diesel, SoundingLine, Reflector, Mast, Recorder }
    private const string ServiceAction = "voyage_beacon";
    private const float ServiceReach = 2.65f;
    private const float FacingThreshold = 0.48f;
    private const float TestDuration = 1.35f;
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
        if (!InputMap.HasAction(ServiceAction)) throw new InvalidOperationException($"Missing {ServiceAction}.");
        _readout = new Label3D { FontSize = 32, PixelSize = 0.0038f, OutlineSize = 4,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Modulate = new Color(0.86f,0.87f,0.72f),
            VisibilityRangeEnd = 4, Text = Legend, Visible = false };
        _sound = new AudioStreamPlayer3D { Stream = Sample, UnitSize = 0.8f, MaxDistance = 9 };
        AddChild(_readout);
        AddChild(_sound);
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (!input.IsActionPressed(ServiceAction) || _remaining > 0 || !InReach()) return;
        _adjusted = !_adjusted;
        _remaining = TestDuration;
        _readout.Text = Operate();
        _sound.Play();
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        _readout.Visible = InReach();
        if (_remaining <= 0) return;
        _remaining -= delta;
        if (_remaining > 0) return;
        _readout.Text = Legend;
        if (Test == Equipment.Diesel) ((Light3D)Mechanism).LightEnergy = 1.1f;
        if (Test == Equipment.Recorder) ((Light3D)Mechanism).LightEnergy = 0.59f;
    }

    private bool InReach()
    {
        var eye = GetViewport().GetCamera3D();
        if (eye?.GetParent() is not PatrolPlayer player || player.Piloting) return false;
        var toward = GlobalPosition - eye.GlobalPosition;
        return toward.LengthSquared() <= ServiceReach * ServiceReach &&
            toward.Normalized().Dot(-eye.GlobalBasis.Z) >= FacingThreshold;
    }

    private string Operate()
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
