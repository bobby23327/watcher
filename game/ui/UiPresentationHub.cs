using Godot;

internal partial class UiPresentationHub : CanvasLayer
{
    private const int WorldPresentationLayer = 5;
    private const float CenterPointRadius = 2f;
    private const float CenterPointOutline = 1f;
    private static readonly Color CenterPointInk = new("#111b20");
    private static readonly Color CenterPointPaper = new("#d9d3c7");
    private static readonly StringName EnvironmentState = "u_ui_env_state";
    private static readonly StringName PaperWhite = "u_ui_paper_white";
    private static readonly StringName MenuFocusVariant = "SeaInkOption";
    private FocusAffordance _focusView;
    private Control _centerPoint;
    private PauseBackdrop _backdrop;
    private NarrativeOverlay _story;
    private UiPreferences _preferences = UiPreferences.Defaults;
    private PatrolFocus _focus;
    private Vector2 _wind;
    private float _gale, _sag;
    private bool _presenting, _pad, _hasPublishedEnvironment, _hasBackdrop, _hasKeyboardLayout;

    internal Theme InkTheme { get; private set; }
    internal NarrativeOverlay Story => _story;
    internal bool HasBackdrop => _hasBackdrop;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        Layer = WorldPresentationLayer;
        _hasKeyboardLayout = DisplayServer.GetName() != "headless";
        InkTheme = (Theme)SeaInkAssets.Theme.Duplicate();
        AddCenterPoint();
        _focusView = new() { Name = "InteractionFocus", Theme = InkTheme };
        AddChild(_focusView);
        _backdrop = new() { Name = "FrozenWorld" };
        AddChild(_backdrop);
        _story = new() { Name = "Narrative", Theme = InkTheme };
        AddChild(_story);
        _story.Bind(SeaInkAssets.Ink, SeaInkAssets.Brass);
        _story.SetPresenting(false);
        SetProcess(false);
    }

    private void AddCenterPoint()
    {
        _centerPoint = new Control { Name = "CenterPoint", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        AddChild(_centerPoint);
        _centerPoint.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        _centerPoint.Draw += () =>
        {
            _centerPoint.DrawCircle(Vector2.Zero, CenterPointRadius + CenterPointOutline, CenterPointInk, antialiased: true);
            _centerPoint.DrawCircle(Vector2.Zero, CenterPointRadius, CenterPointPaper, antialiased: true);
        };
    }

    internal void StyleMenu(Control menu)
    {
        menu.Theme = InkTheme;
        foreach (var child in menu.FindChildren("*", "Button", true, false))
            ((Button)child).ThemeTypeVariation = MenuFocusVariant;
    }

    internal void Apply(UiPreferences preferences)
    {
        if (preferences.TextScale != _preferences.TextScale) ApplyTextSize(preferences);
        _preferences = preferences;
        _focusView.SetMotion(preferences.AnimateInterface);
        _backdrop.ApplyAppearance(preferences.AnimateInterface, preferences.InkOpacity);
        _story.ApplyAppearance(preferences);
        RefreshCenterPoint();
        RefreshFocus();
        SetProcess(_backdrop.Visible && preferences.AnimateInterface);
    }

    private void ApplyTextSize(UiPreferences preferences)
    {
        var source = SeaInkAssets.Theme;
        InkTheme.DefaultFontSize = preferences.ScaleFontSize(source.DefaultFontSize);
        foreach (string type in source.GetTypeList())
        foreach (string item in source.GetFontSizeList(type))
            InkTheme.SetFontSize(item, type, preferences.ScaleFontSize(source.GetFontSize(item, type)));
        _focusView.ApplyTextSize(preferences);
    }

    private void RefreshCenterPoint() => _centerPoint.Visible = _presenting && _preferences.CenterPoint;

    internal void SetPresenting(bool presenting)
    {
        _presenting = presenting;
        if (!presenting) _focus = default;
        _story.SetPresenting(presenting);
        RefreshCenterPoint();
        RefreshFocus();
    }

    internal void ChangeFocus(PatrolFocus focus)
    {
        _focus = focus;
        RefreshFocus();
    }

    private void RefreshFocus()
    {
        if (!_presenting || _focus.Kind == PatrolInteractionKind.None)
        {
            if (_focusView.Visible) _focusView.Clear();
            return;
        }
        string hint = _preferences.ShowButtonHints ? HintFor(_focus) : string.Empty;
        _focusView.Present(MarkFor(_focus.Kind), _focus.Engaged, hint, _sag);
        PublishEnvironment();
    }

    internal void ObserveDevice(InputEvent input)
    {
        bool pad = input switch
        {
            InputEventJoypadButton { Pressed: true } => true,
            InputEventJoypadMotion motion when Mathf.Abs(motion.AxisValue) > 0.3f => true,
            InputEventKey { Pressed: true } or InputEventMouseButton { Pressed: true } => false,
            _ => _pad,
        };
        if (_pad == pad) return;
        _pad = pad;
        RefreshFocus();
    }

    private string HintFor(PatrolFocus focus)
    {
        string action = UiText.Label(focus.Kind switch
        {
            PatrolInteractionKind.Board => "UI_BOARD",
            PatrolInteractionKind.TakeHelm => "UI_HELM",
            PatrolInteractionKind.StepAshore => "UI_STEP_ASHORE",
            PatrolInteractionKind.PushDoor => "UI_PUSH_DOOR",
            PatrolInteractionKind.OperateBench => "UI_OPERATE_BENCH",
            PatrolInteractionKind.TakeBoatHook => "UI_TAKE_BOAT_HOOK",
            PatrolInteractionKind.ReturnBoatHook => "UI_RETURN_BOAT_HOOK",
            PatrolInteractionKind.ReadBuoyLocker => "UI_READ_BUOY_LOCKER",
            PatrolInteractionKind.OpenOffshoreCanister => "UI_OPEN_OFFSHORE_CANISTER",
            PatrolInteractionKind.RepairOffshoreHull => "UI_REPAIR_OFFSHORE_HULL",
            PatrolInteractionKind.ListenRadio => "UI_LISTEN_RADIO",
            PatrolInteractionKind.RecordRadio => "UI_RECORD_RADIO",
            PatrolInteractionKind.PryRustedBox => "UI_PRY_RUSTED_BOX",
            PatrolInteractionKind.TakeBoxItem => "UI_TAKE_BOX_ITEM",
            PatrolInteractionKind.PunchSaveClock => "UI_PUNCH_SAVE_CLOCK",
            PatrolInteractionKind.TakeSupplyDrop => "UI_TAKE_SUPPLY_DROP",
            _ => throw new System.InvalidOperationException($"Unhandled UI focus kind {focus.Kind}."),
        });
        foreach (var input in InputMap.ActionGetEvents(focus.Action))
        {
            if (_pad && input is InputEventJoypadButton button) return $"{button.ButtonIndex}  {action}";
            if (!_pad && input is InputEventKey key) return $"{KeyName(key)}  {action}";
        }
        return action;
    }

    private string KeyName(InputEventKey key)
    {
        if (key.PhysicalKeycode == Key.None) return OS.GetKeycodeString(key.Keycode);
        return OS.GetKeycodeString(_hasKeyboardLayout
            ? DisplayServer.KeyboardGetKeycodeFromPhysical(key.PhysicalKeycode) : key.PhysicalKeycode);
    }

    private static int MarkFor(PatrolInteractionKind kind) => kind switch
    {
        PatrolInteractionKind.OperateBench => 1,
        PatrolInteractionKind.PushDoor => 3,
        PatrolInteractionKind.Board or PatrolInteractionKind.StepAshore or
            PatrolInteractionKind.TakeBoatHook or PatrolInteractionKind.ReturnBoatHook => 2,
        _ => 0,
    };

    internal void SetWind(Vector2 wind, float gale)
    {
        if (_wind == wind && _gale == gale) return;
        _wind = wind;
        _gale = gale;
        if (_focusView.Visible) PublishEnvironment();
        _story.ApplyConditions(_wind, _sag);
    }

    internal void SetVoltageSag(float sag)
    {
        _sag = sag;
        _story.ApplyConditions(_wind, sag);
        if (!_focusView.Visible) return;
        _focusView.ApplySag(sag);
        PublishEnvironment();
    }

    internal void ShowBackdrop(PauseFrame frame)
    {
        _hasBackdrop = true;
        _backdrop.Present(frame, _preferences.AnimateInterface, _preferences.InkOpacity);
        PublishEnvironment();
        SetProcess(_preferences.AnimateInterface);
    }

    internal void SetReading(bool reading) => _backdrop.SetReading(reading);

    internal void ClearBackdrop(bool retreat = false)
    {
        _hasBackdrop = false;
        _backdrop.Clear(retreat && _preferences.AnimateInterface);
        SetProcess(_backdrop.Visible);
    }

    public override void _Process(double delta)
    {
        _backdrop.Advance((float)delta, _wind, _gale);
        if (!_backdrop.Visible) SetProcess(false);
    }

    private void PublishEnvironment()
    {
        if (RenderingServer.GetRenderingDevice() == null) return;
        RenderingServer.GlobalShaderParameterSet(EnvironmentState, new Vector4(_wind.X, _wind.Y, _gale, _sag));
        if (_hasPublishedEnvironment) return;
        _hasPublishedEnvironment = true;
        RenderingServer.GlobalShaderParameterSet(PaperWhite, 1f);
    }

    public override void _ExitTree()
    {
        if (_hasPublishedEnvironment) RenderingServer.GlobalShaderParameterSet(EnvironmentState, Vector4.Zero);
    }
}
