using Godot;
using System;

internal sealed partial class ShiftEpilogueOverlay : Control
{
    internal enum Phase { Hidden, HoldingSilence, FadingToBlack, ShowingEpilogue }

    private const double CardFadeSeconds = 0.65;
    private const float MaxPageWidth = 560f;
    private const float PageFraction = 0.86f;
    private const int PagePadding = 34;
    private static readonly Color Paper = new("#d9d3c7");
    private static readonly Color Muted = new("#bdb9af");
    private static readonly Color Rule = new("#9e835490");

    private ColorRect _blackout;
    private Control _epilogue;
    private PanelContainer _card;
    private Label _title, _message, _stats;
    private Button[] _actions;
    private double _phaseElapsed, _silenceSeconds, _fadeSeconds;
    private bool _logbookOpen;

    internal Phase CurrentPhase { get; private set; }
    internal event Action OpenLogbookRequested;
    internal event Action FreeRoamRequested;
    internal event Action RestartShiftRequested;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        VisibilityChanged += UpdateProcessing;
        ResetToHidden();
    }

    internal void BeginBlackoutSequence(TimeSpan shiftElapsed, int loggedFacts, int totalFacts, Theme inkTheme,
        double silenceSeconds = 3.0, double fadeSeconds = 3.5)
    {
        ArgumentNullException.ThrowIfNull(inkTheme);
        if (!IsNodeReady()) throw new InvalidOperationException("Add the epilogue overlay to the tree before beginning the blackout.");
        if (shiftElapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(shiftElapsed));
        if (totalFacts < 0) throw new ArgumentOutOfRangeException(nameof(totalFacts));
        if (loggedFacts < 0 || loggedFacts > totalFacts) throw new ArgumentOutOfRangeException(nameof(loggedFacts));
        if (!double.IsFinite(silenceSeconds) || silenceSeconds < 0d) throw new ArgumentOutOfRangeException(nameof(silenceSeconds));
        if (!double.IsFinite(fadeSeconds) || fadeSeconds <= 0d) throw new ArgumentOutOfRangeException(nameof(fadeSeconds));

        Theme = inkTheme;
        if (_card == null) BuildPage();
        SetCopy(shiftElapsed, loggedFacts, totalFacts);
        _silenceSeconds = silenceSeconds;
        _fadeSeconds = fadeSeconds;
        _phaseElapsed = 0d;
        _logbookOpen = false;
        CurrentPhase = Phase.HoldingSilence;
        MouseFilter = MouseFilterEnum.Ignore;
        _blackout.Color = new(0f, 0f, 0f, 0f);
        _blackout.Hide();
        _epilogue.Hide();
        _card.Modulate = new(1f, 1f, 1f, 0f);
        foreach (var action in _actions) action.Disabled = true;
        Show();
        UpdateProcessing();
    }

    public override void _Process(double delta)
    {
        _phaseElapsed += delta;
        if (CurrentPhase == Phase.HoldingSilence)
        {
            if (_phaseElapsed < _silenceSeconds) return;
            _phaseElapsed -= _silenceSeconds;
            CurrentPhase = Phase.FadingToBlack;
            MouseFilter = MouseFilterEnum.Stop;
            _blackout.Show();
        }
        if (CurrentPhase == Phase.FadingToBlack)
        {
            _blackout.Color = new(0f, 0f, 0f, Ease(_phaseElapsed / _fadeSeconds));
            if (_phaseElapsed < _fadeSeconds) return;
            _phaseElapsed -= _fadeSeconds;
            CurrentPhase = Phase.ShowingEpilogue;
            _epilogue.Show();
        }
        if (CurrentPhase == Phase.ShowingEpilogue) FadeCard();
    }

    internal void HideForLogbook()
    {
        if (CurrentPhase != Phase.ShowingEpilogue)
            throw new InvalidOperationException("The logbook returns to a visible epilogue.");
        _logbookOpen = true;
        HideOverlay();
    }

    internal void ReturnFromLogbook()
    {
        if (!_logbookOpen) throw new InvalidOperationException("No epilogue is waiting for the logbook to close.");
        _logbookOpen = false;
        CurrentPhase = Phase.ShowingEpilogue;
        MouseFilter = MouseFilterEnum.Stop;
        Show();
        FinishCardFade();
    }

    internal void ResetToHidden()
    {
        _logbookOpen = false;
        HideOverlay();
    }

    private void HideOverlay()
    {
        CurrentPhase = Phase.Hidden;
        SetProcess(false);
        Hide();
    }

    private void FadeCard()
    {
        if (_phaseElapsed >= CardFadeSeconds)
        {
            FinishCardFade();
            return;
        }
        _card.Modulate = new(1f, 1f, 1f, Ease(_phaseElapsed / CardFadeSeconds));
    }

    private void FinishCardFade()
    {
        _phaseElapsed = CardFadeSeconds;
        _card.Modulate = Colors.White;
        foreach (var action in _actions) action.Disabled = false;
        _actions[0].GrabFocus();
        SetProcess(false);
    }

    private static float Ease(double fraction) => Mathf.SmoothStep(0f, 1f, (float)fraction);

    private void UpdateProcessing()
    {
        bool animating = CurrentPhase is Phase.HoldingSilence or Phase.FadingToBlack
            || (CurrentPhase == Phase.ShowingEpilogue && _phaseElapsed < CardFadeSeconds);
        SetProcess(animating && IsVisibleInTree());
    }

    private void BuildPage()
    {
        _blackout = new ColorRect { Name = "Blackout", MouseFilter = MouseFilterEnum.Ignore };
        _epilogue = new Control { Name = "Epilogue", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_blackout);
        AddChild(_epilogue);
        _blackout.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _epilogue.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _card = new PanelContainer { Name = "Card", MouseFilter = MouseFilterEnum.Ignore };
        _card.AddThemeStyleboxOverride("panel", new StyleBoxEmpty
        {
            ContentMarginLeft = PagePadding, ContentMarginRight = PagePadding,
            ContentMarginTop = PagePadding, ContentMarginBottom = PagePadding,
        });
        _epilogue.AddChild(_card);
        BuildCard();
        Resized += FitPage;
        _card.MinimumSizeChanged += FitPage;
        FitPage();
    }

    private void BuildCard()
    {
        var page = new VBoxContainer { Name = "Page", MouseFilter = MouseFilterEnum.Ignore };
        page.AddThemeConstantOverride("separation", 18);
        _card.AddChild(page);
        _title = AddLabel(page, "Title", "SeaInkLogbookTitle", Paper);
        page.AddChild(new ColorRect { Color = Rule, CustomMinimumSize = new(0f, 1f), MouseFilter = MouseFilterEnum.Ignore });
        _message = AddLabel(page, "Message", "SeaInkLogbookBody", Paper);
        _message.AddThemeConstantOverride("line_spacing", 8);
        _stats = AddLabel(page, "Stats", "SeaInkLogbookTime", Muted);
        var actions = new VBoxContainer { Name = "Actions", MouseFilter = MouseFilterEnum.Ignore };
        actions.AddThemeConstantOverride("separation", 8);
        page.AddChild(actions);
        _actions =
        [
            AddAction(actions, "OpenLogbook", () => OpenLogbookRequested?.Invoke()),
            AddAction(actions, "FreeRoam", () => FreeRoamRequested?.Invoke()),
            AddAction(actions, "RestartShift", () => RestartShiftRequested?.Invoke()),
        ];
    }

    private void FitPage()
    {
        Vector2 available = Size * PageFraction;
        if (available.X <= 0f || available.Y <= 0f) return;
        Vector2 minimum = _card.GetMinimumSize();
        _card.Size = new(Mathf.Max(minimum.X, Mathf.Min(available.X, MaxPageWidth)), minimum.Y);
        Vector2 size = _card.Size;
        float scale = Mathf.Min(1f, Mathf.Min(available.X / size.X, available.Y / size.Y));
        _card.Scale = Vector2.One * scale;
        _card.Position = (Size - size * scale) * 0.5f;
    }

    private void SetCopy(TimeSpan elapsed, int loggedFacts, int totalFacts)
    {
        bool chinese = TranslationServer.GetLocale().StartsWith("zh", StringComparison.Ordinal);
        var clock = FormattableString.Invariant($"{elapsed.Ticks / TimeSpan.TicksPerMinute:00}:{elapsed.Seconds:00}");
        _title.Text = chinese ? "值守结束" : "End of watch";
        _message.Text = chinese ? "撤离警报已发出。\n无应答。" : "Evacuation warning transmitted.\nNo response.";
        _stats.Text = chinese ? $"值守耗时 {clock}   ·   值班簿 {loggedFacts} / {totalFacts}"
            : $"Elapsed {clock}   ·   Logbook {loggedFacts} / {totalFacts}";
        _actions[0].Text = chinese ? "查看值班簿" : "View logbook";
        _actions[1].Text = chinese ? "继续巡航北海区" : "Continue patrolling North Reach";
        _actions[2].Text = chinese ? "重新开始本班值守" : "Restart this watch";
    }

    private static Label AddLabel(Control parent, string name, StringName variant, Color color)
    {
        var label = new Label
        {
            Name = name, ThemeTypeVariation = variant, HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeColorOverride("font_color", color);
        parent.AddChild(label);
        return label;
    }

    private static Button AddAction(Control parent, string name, Action onPressed)
    {
        var button = new Button
        {
            Name = name, ThemeTypeVariation = "SeaInkOption", CustomMinimumSize = new(0f, 43f),
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        button.Pressed += onPressed;
        parent.AddChild(button);
        return button;
    }
}
