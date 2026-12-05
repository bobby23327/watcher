using Godot;

public partial class LiquidModalShowcase : Control
{
    private InkModalController _modal;
    private Control _panel, _content;
    private Button _relay, _listen;
    private Label _status;
    private InkThemePreset _theme = InkThemePreset.Abyssal;

    public InkModalController Modal => _modal;
    public Control PanelControl => _panel;
    public Button RelayButton => _relay;
    public Button ListenButton => _listen;

    public override void _Ready()
    {
        Theme = InkUiTheme.BaseTheme;
        _modal = GetNode<InkModalController>("Modal");
        _panel = GetNode<Control>("%Panel");
        _panel.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _content = GetNode<Control>("%Content");
        _relay = GetNode<Button>("%Relay");
        _listen = GetNode<Button>("%Listen");
        _status = GetNode<Label>("Dispatch/Status");

        _modal.Configure(InkModalConfig.ModalDefault, _content, animateContentOffset: false);
        _modal.Revealed += OnRevealed;
        _modal.Closed += OnClosed;

        _relay.Pressed += () => Resolve("Relayed to North Reach. Beacon kept on watch.", burst: true);
        _listen.Pressed += () => Resolve("Beacon kept on watch. The frequency stays open.", burst: false);

        ApplyTheme(_theme);
        OpenModal();
    }

    public override void _Input(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (key.Keycode is Key.Space or Key.Escape)
        {
            GetViewport().SetInputAsHandled();
            ToggleModal();
        }
        else if (key.Keycode == Key.B)
        {
            GetViewport().SetInputAsHandled();
            _modal.TriggerBurst();
        }
    }

    public void OpenModal()
    {
        _panel.Show();
        SetChoicesEnabled(false);
        _modal.OpenModal(_panel, new InkOpenOptions(Theme: _theme));
    }

    public void ToggleModal()
    {
        if (_modal.IsOpenOrOpening)
        {
            SetChoicesEnabled(false);
            _modal.CloseModal();
        }
        else
        {
            OpenModal();
        }
    }

    public void ApplyTheme(InkThemePreset preset)
    {
        _theme = preset;
        _modal.SetTheme(preset);
        InkUiTheme.ApplyButtonPalette(_relay, preset, primary: true);
        InkUiTheme.ApplyButtonPalette(_listen, preset, primary: false);
        var p = InkThemePalette.For(preset);
        GetNode<Label>("%Channel").AddThemeColorOverride("font_color", p.AccentBright);
    }

    private void OnRevealed()
    {
        SetChoicesEnabled(true);
        _relay.GrabFocus();
    }

    private void OnClosed()
    {
        SetChoicesEnabled(false);
        _panel.Hide();
    }

    private void SetChoicesEnabled(bool enabled)
    {
        _relay.Disabled = !enabled;
        _listen.Disabled = !enabled;
        var mode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
        _relay.FocusMode = mode;
        _listen.FocusMode = mode;
    }

    private void Resolve(string result, bool burst)
    {
        _status.Text = result;
        SetChoicesEnabled(false);
        if (burst) _modal.TriggerBurst();
        _modal.CloseModal(waitForBurstBloom: burst);
    }
}
