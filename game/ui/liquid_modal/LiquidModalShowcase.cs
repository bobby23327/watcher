using Godot;

public partial class LiquidModalShowcase : Control
{
    private const float SagRecoverySeconds = 0.48f;
    private LiquidModalController _modal;
    private Label _status, _readout, _timeLabel, _windLabel, _signalLabel;
    private float _sagTime;

    public override void _Ready()
    {
        _modal = GetNode<LiquidModalController>("Modal");
        _status = GetNode<Label>("Dispatch/Status");
        _readout = GetNode<Label>("Debug/Readout");
        _timeLabel = GetNode<Label>("Debug/Levels/Time/Value");
        _windLabel = GetNode<Label>("Debug/Levels/Wind/Value");
        _signalLabel = GetNode<Label>("Debug/Levels/Signal/Value");
        var font = (FontFile)((FontFile)Theme.DefaultFont).Duplicate();
        font.MultichannelSignedDistanceField = true;
        Theme.DefaultFont = font;
        BindDebugControls();
        GetNode<Timer>("Telemetry").Timeout += RefreshReadout;
        SetProcess(false);
        _modal.Choices[0].Pressed += RelayMessage;
        _modal.Choices[1].Pressed += KeepTheWatch;
        _modal.Open();
    }

    private void BindDebugControls()
    {
        GetNode<Button>("Debug/Actions/Toggle").Pressed += _modal.Toggle;
        GetNode<Button>("Debug/Actions/Sag").Pressed += PulseVoltage;
        GetNode<CheckButton>("Debug/Actions/Motion").Toggled += enabled => _modal.ReduceMotion = enabled;
        GetNode<Slider>("Debug/Levels/Time/Slider").ValueChanged += SetSlowMotion;
        GetNode<Slider>("Debug/Levels/Wind/Slider").ValueChanged += SetWind;
        GetNode<Slider>("Debug/Levels/Signal/Slider").ValueChanged += SetSignal;
    }

    public override void _Input(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false } key ||
            key.Keycode is not (Key.Space or Key.Escape)) return;
        GetViewport().SetInputAsHandled();
        _modal.Toggle();
    }

    public override void _Process(double delta)
    {
        _sagTime = Mathf.Max(0f, _sagTime - (float)delta);
        float remaining = _sagTime / SagRecoverySeconds;
        _modal.VoltageSag = remaining * remaining;
        if (_sagTime == 0f) SetProcess(false);
    }

    private void RefreshReadout()
    {
        var state = _modal.State;
        string allocations = _modal.IsProcessing() ? $"{_modal.LastProcessAllocatedBytes} B / update" : "updates stopped";
        _readout.Text = $"{state.Phase,-8}   P {state.Progress:F3}   V {state.Velocity:+0.00;-0.00;0.00}/s   GC {allocations}";
    }

    private void PulseVoltage()
    {
        _sagTime = SagRecoverySeconds;
        SetProcess(true);
    }

    private void SetSlowMotion(double value)
    {
        _modal.TimeScale = (float)value;
        _timeLabel.Text = $"{value:F2}×";
    }

    private void SetWind(double value)
    {
        _modal.WindSpeed = (float)value;
        _windLabel.Text = $"{value:F1}";
    }

    private void SetSignal(double value)
    {
        _modal.SignalIntegrity = (float)value;
        _signalLabel.Text = $"{value:P0}";
    }

    private void RelayMessage() => Resolve("Relayed to North Reach. Beacon kept on watch.");
    private void KeepTheWatch() => Resolve("Beacon kept on watch. The frequency stays open.");

    private void Resolve(string result)
    {
        _status.Text = result;
        _modal.Close();
    }
}
