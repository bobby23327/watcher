using Godot;

internal partial class UiPresentationHub : CanvasLayer
{
    private const int WorldPresentationLayer = 5;
    private static readonly StringName EnvironmentState = "u_ui_env_state";
    private static readonly StringName PaperWhite = "u_ui_paper_white";
    private static readonly StringName MenuFocusVariant = "SeaInkOption";
    private static readonly StringName StackAction = ControlCatalog.Interact;
    private FocusAffordance _focusView;
    private InteractionStackHud _stackHud;
    private PauseBackdrop _backdrop;
    private NarrativeOverlay _story;
    private ObjectiveTrackerHud _objectives;
    private ActionHintsHud _actionHints;
    private UiPreferences _preferences = UiPreferences.Defaults;
    private InkQualityTier _inkQuality = InkQualityTier.Balanced;
    private PatrolFocus _focus;
    private PatrolInteractionStackView _interactionStack;
    private Vector2 _wind;
    private float _gale, _sag;
    private bool _presenting, _hasPublishedEnvironment, _hasBackdrop;
    private BindingDevice _hintDevice;

    internal Theme InkTheme { get; private set; }
    internal NarrativeOverlay Story => _story;
    internal ObjectiveTrackerHud Objectives => _objectives;
    internal ActionHintsHud ActionHints => _actionHints;
    internal LiquidPrompt Prompts { get; private set; }
    internal BindingDevice HintDevice => _hintDevice;
    internal bool HasBackdrop => _hasBackdrop;
    internal Vector2 CurrentWind => _wind;
    internal float CurrentGale => _gale;
    internal event System.Action<BindingDevice> HintDeviceChanged;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        Layer = WorldPresentationLayer;
        InkTheme = (Theme)SeaInkAssets.Theme.Duplicate();
        _stackHud = new() { Name = "CenterPoint", Theme = InkTheme };
        AddChild(_stackHud);
        _focusView = new() { Name = "InteractionFocus", Theme = InkTheme };
        AddChild(_focusView);
        _backdrop = new() { Name = "FrozenWorld" };
        AddChild(_backdrop);
        _story = new() { Name = "Narrative", Theme = InkTheme };
        AddChild(_story);
        _story.Bind();
        _story.SetPresenting(false);
        _objectives = new() { Name = "ObjectiveTracker", Theme = InkTheme };
        AddChild(_objectives);
        _objectives.SetPresenting(false);
        _actionHints = new() { Name = "ActionHints", Theme = InkTheme };
        AddChild(_actionHints);
        _actionHints.SetPresenting(false);
        Prompts = new() { Name = "LiquidPrompt" };
        AddChild(Prompts);
        SetProcess(false);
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
        _stackHud.Apply(preferences);
        _focusView.SetMotion(preferences.AnimateInterface);
        _backdrop.ApplyAppearance(preferences.AnimateInterface, preferences.InkOpacity);
        _story.ApplyAppearance(preferences);
        _objectives.ApplyAppearance(preferences);
        _actionHints.ApplyAppearance(preferences);
        Prompts.Apply(preferences);
        RefreshInteraction();
        SetProcess(_backdrop.NeedsTick && preferences.AnimateInterface);
    }

    internal void SetInkQuality(InkQualityTier quality)
    {
        _inkQuality = quality;
        _stackHud?.SetInkQuality(quality);
        _story?.SetInkQuality(quality);
        Prompts?.SetQuality(quality);
    }

    private void ApplyTextSize(UiPreferences preferences)
    {
        InkUiTheme.ApplyTextScale(InkTheme, SeaInkAssets.Theme, preferences);
        _focusView.ApplyTextSize(preferences);
    }

    internal void SetPresenting(bool presenting)
    {
        _presenting = presenting;
        if (!presenting)
        {
            _focus = default;
            _interactionStack = default;
        }
        _story.SetPresenting(presenting);
        _objectives.SetPresenting(presenting);
        _actionHints.SetPresenting(presenting);
        RefreshInteraction();
    }

    internal void ChangeFocus(PatrolFocus focus)
    {
        _focus = focus;
        RefreshInteraction();
    }

    internal void ChangeInteractionStack(PatrolInteractionStackView view)
    {
        view.Validate();
        if (_interactionStack == view) return;
        _interactionStack = view;
        RefreshInteraction();
    }

    internal void ChangeActionContext(PatrolActionContext context) => _actionHints.SetContext(context);

    internal void RefreshControls()
    {
        RefreshInteraction();
        _actionHints.Refresh();
    }

    private void RefreshInteraction()
    {
        bool legacyFocus = _presenting && _interactionStack.Count == 0 && _focus.Kind != PatrolInteractionKind.None;
        _stackHud.Present(_presenting && !legacyFocus, _interactionStack, StackHint());
        if (!legacyFocus)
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
        var device = ControlPrompt.Observe(input, _hintDevice);
        if (_hintDevice == device) return;
        _hintDevice = device;
        RefreshInteraction();
        _actionHints.SetDevice(device);
        HintDeviceChanged?.Invoke(device);
    }

    private string StackHint()
    {
        var view = _interactionStack;
        if (!_presenting || !_preferences.ShowButtonHints || (view.Selecting && view.Count > 1) ||
            string.IsNullOrEmpty(view.SelectedLabel)) return null;
        string binding = ControlPrompt.For(StackAction, _hintDevice);
        return binding == null ? view.SelectedLabel : $"{binding}  {view.SelectedLabel}";
    }

    private string HintFor(PatrolFocus focus)
    {
        string action = focus.Kind switch
        {
            PatrolInteractionKind.PullLanternLever or PatrolInteractionKind.ExtractClimateData or
                PatrolInteractionKind.ToggleEmergencyBreaker or PatrolInteractionKind.HoldEvacTelegraph =>
                PatrolInteractionLabel.For(focus.Kind, null),
            _ => UiText.Label(focus.Kind switch
            {
                PatrolInteractionKind.TakeHelm => "UI_HELM",
                PatrolInteractionKind.LowerAnchor => "UI_WINDLASS_LOWER",
                PatrolInteractionKind.RaiseAnchor => "UI_WINDLASS_RAISE",
                PatrolInteractionKind.PushDoor => "UI_PUSH_DOOR",
                PatrolInteractionKind.OperateBench => "UI_OPERATE_BENCH",
                PatrolInteractionKind.TakeBoatHook => "UI_TAKE_BOAT_HOOK",
                PatrolInteractionKind.ReturnBoatHook => "UI_RETURN_BOAT_HOOK",
                PatrolInteractionKind.OpenOffshoreCanister => "UI_OPEN_OFFSHORE_CANISTER",
                PatrolInteractionKind.RepairOffshoreHull => "UI_REPAIR_OFFSHORE_HULL",
                PatrolInteractionKind.ListenRadio => "UI_LISTEN_RADIO",
                PatrolInteractionKind.RecordRadio => "UI_RECORD_RADIO",
                PatrolInteractionKind.PryRustedBox => "UI_PRY_RUSTED_BOX",
                PatrolInteractionKind.TakeBoxItem => "UI_TAKE_BOX_ITEM",
                PatrolInteractionKind.TakeLooseItem => "UI_TAKE_SALVAGE",
                PatrolInteractionKind.PunchSaveClock => "UI_PUNCH_SAVE_CLOCK",
                PatrolInteractionKind.RestAtCot => "UI_KEEPER_REST_AT_COT",
                PatrolInteractionKind.TakeSupplyDrop => "UI_TAKE_SUPPLY_DROP",
                PatrolInteractionKind.TakeStrandedFlotsam => "UI_TAKE_SALVAGE",
                _ => throw new System.InvalidOperationException($"Unhandled UI focus kind {focus.Kind}."),
            }),
        };
        string binding = ControlPrompt.For(focus.Action, _hintDevice);
        return binding == null ? action : $"{binding}  {action}";
    }

    private static int MarkFor(PatrolInteractionKind kind) => kind switch
    {
        PatrolInteractionKind.OperateBench => 1,
        PatrolInteractionKind.PushDoor => 3,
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
        _stackHud.SetWind(_wind, _gale);
        Prompts.SetWeather(_wind, _gale, _sag);
    }

    internal void SetVoltageSag(float sag)
    {
        _sag = sag;
        _story.ApplyConditions(_wind, sag);
        Prompts.SetWeather(_wind, _gale, sag);
        if (!_focusView.Visible) return;
        _focusView.ApplySag(sag);
        PublishEnvironment();
    }

    internal void ShowBackdrop(PauseFrame frame)
    {
        _hasBackdrop = true;
        _backdrop.Present(frame, _preferences.AnimateInterface, _preferences.InkOpacity);
        PublishEnvironment();
        SetProcess(_backdrop.NeedsTick && _preferences.AnimateInterface);
    }

    internal void SetReading(bool reading) => _backdrop.SetReading(reading);

    internal void ClearBackdrop(bool retreat = false)
    {
        _hasBackdrop = false;
        _backdrop.Clear(retreat && _preferences.AnimateInterface);
        SetProcess(_backdrop.NeedsTick);
    }

    public override void _Process(double delta)
    {
        _backdrop.Advance((float)delta, _wind, _gale);
        if (!_backdrop.NeedsTick) SetProcess(false);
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
        HintDeviceChanged = null;
        if (_hasPublishedEnvironment) RenderingServer.GlobalShaderParameterSet(EnvironmentState, Vector4.Zero);
    }
}
