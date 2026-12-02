using Godot;
using System;
using System.IO;
using System.Linq;

public partial class SettingsPanel : CanvasLayer
{
    internal enum Page { Display, Quality, Audio, Accessibility, Controls }

    [Export(PropertyHint.File, "*.cfg")]
    public string ConfigPath { get; set; } = "user://settings.cfg";
    [Export] public Surf Shore { get; set; }
    [Export] public WatchStation Station { get; set; }
    [Export] public LighthouseBeacon Beacon { get; set; }
    public event Action Closed;
    internal event Action<UiPreferences> PresentationPreferencesChanged;
    internal UiPreferences PresentationPreferences => _accessibility?.Preferences ?? UiPreferences.Defaults;
    internal event Action<ControlPreferences> ControlPreferencesChanged;
    internal ControlPreferences ControlPreferences => _controls?.Preferences ?? ControlPreferences.Defaults;

    private const int NarrowWindowPixels = 1350;
    private const float NarrowAspectRatio = 1.4f;
    private const float PreviewAspectRatio = 16f / 9f;
    private const float WidePreviewShare = 0.58f;
    private const float MaxNarrowPreviewHeight = 420f;
    private Window _window;
    private Control _interface;
    private ColorRect _fallbackBackdrop;
    private MarginContainer _margins;
    private BoxContainer _body;
    private ScrollContainer _scroll;
    private AspectRatioContainer _aperture;
    private Button[] _tabs;
    private Control[] _pageControls;
    private ISettingsPage[] _pages;
    private Action[] _pageEdits;
    private static readonly string[] Sections = [DisplaySettingsPage.Section, "quality", "audio", "ui", "controls"];
    private const string FirstRunCompletedKey = "first_run_completed";
    private DisplaySettingsPage _display;
    private QualitySettingsPage _quality;
    private AccessibilitySettingsPage _accessibility;
    private ControlsSettingsPage _controls;
    private LighthousePreview _preview;
    private SettingsEtching[] _etchings = [];
    private ConfigFile _baseline;
    private ConfigFile _draft;
    private ConfigFile _applied;
    private ConfigFile _defaults;
    private Page _activePage;
    private bool _sessionBackdrop, _recoveredConfig;
    private readonly Viewport3DSuspension _sceneDrawSuspension = new();

    public override void _Ready()
    {
        BindLayout();
        BindPages();
        _preview = GetNode<LighthousePreview>("%PreviewViewport");
        _quality.BindShore(Shore);
        if (IsInstanceValid(Station) && !Station.IsNodeReady())
            NodeSignal.Connect(Station, Node.SignalName.Ready, this, MethodName.InitializeSettings);
        else InitializeSettings();
    }

    private void InitializeSettings()
    {
        DisconnectStationReady();
        BindLighting();
        _defaults = CaptureSettings();
        _quality.WriteDefaultPreset(_defaults);
        RestoreSavedOptions();
    }

    private void DisconnectStationReady()
    {
        if (IsInstanceValid(Station))
            NodeSignal.Disconnect(Station, Node.SignalName.Ready, this, MethodName.InitializeSettings);
    }

    private void BindLayout()
    {
        _interface = GetNode<Control>("Interface");
        _fallbackBackdrop = GetNode<ColorRect>("%FallbackBackdrop");
        _fallbackBackdrop.Visible = !_sessionBackdrop;
        _margins = GetNode<MarginContainer>("%Margins");
        _body = GetNode<BoxContainer>("%Body");
        _scroll = GetNode<ScrollContainer>("%Scroll");
        _aperture = GetNode<AspectRatioContainer>("%Aperture");
        _window = GetWindow();
        _window.SizeChanged += FitLayout;
        _window.DpiChanged += FitLayout;
        GetNode<Button>("%Done").Pressed += SaveAndClose;
        GetNode<Button>("%Cancel").Pressed += Cancel;
        GetNode<Button>("%ResetPage").Pressed += ResetPage;
        GetNode<Button>("%ResetAll").Pressed += PromptResetAll;
        BindDialogs();
        FitLayout();
    }

    private void BindPages()
    {
        _tabs = GetNode<HBoxContainer>("%Tabs").GetChildren().Cast<Button>().ToArray();
        _pageControls = GetNode<VBoxContainer>("%Pages").GetChildren().Cast<Control>().ToArray();
        _pages = _pageControls.Cast<ISettingsPage>().ToArray();
        var pages = Enum.GetValues<Page>();
        if (_tabs.Length != pages.Length || _pages.Length != pages.Length || Sections.Length != pages.Length)
            throw new InvalidOperationException("Each settings page needs one navigation button.");
        _display = GetPage<DisplaySettingsPage>(Page.Display);
        _quality = GetPage<QualitySettingsPage>(Page.Quality);
        _accessibility = GetPage<AccessibilitySettingsPage>(Page.Accessibility);
        _accessibility.PreferencesChanged += OnPresentationPreferences;
        _controls = GetPage<ControlsSettingsPage>(Page.Controls);
        _controls.PreferencesChanged += OnControlPreferences;
        _quality.TrialRequested += TryQuality;
        _pageEdits = new Action[pages.Length];
        foreach (var page in pages)
        {
            _pageEdits[(int)page] = () => EditPage(page);
            _pages[(int)page].Edited += _pageEdits[(int)page];
            _tabs[(int)page].Pressed += () => SelectPage(page);
        }
        SelectPage(_activePage);
    }

    internal void SelectPage(Page page)
    {
        for (int index = 0; index < _pages.Length; index++)
        {
            bool selected = index == (int)page;
            _pageControls[index].Visible = selected;
            _tabs[index].SetPressedNoSignal(selected);
        }
        if (_activePage != page) _scroll.ScrollVertical = 0;
        _activePage = page;
    }

    internal T GetPage<T>(Page page) where T : Control => (T)_pageControls[(int)page];

    internal void UseSessionBackdrop()
    {
        if (Visible) throw new InvalidOperationException("Set the session backdrop before opening settings.");
        _sessionBackdrop = true;
        _fallbackBackdrop?.Hide();
    }

    internal void ApplySeaInkTheme(Theme theme, Shader previewMask, Shader etchedBrass = null)
    {
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(previewMask);
        _interface.Theme = theme;
        _preview.ApplyMask(previewMask);
        if (etchedBrass != null)
            _etchings = _interface.FindChildren("*", "Control", owned: false)
                .OfType<Control>().Where(control => control is HSlider or CheckButton or SettingsChoice { UseStepper: false })
                .Select(control => SettingsEtching.Attach(control, etchedBrass, PresentationPreferences.AnimateInterface)).ToArray();
    }

    public void BindPreview(ObservationPoint point, Camera3D player, Compositor compositor)
    {
        _preview.Bind(point, player, compositor, Station);
        GetNode<Label>("%PreviewTitle").Text = point.Title;
    }

    private void FitLayout()
    {
        var pixels = _window.Size;
        bool narrow = pixels.X < NarrowWindowPixels || pixels.X < pixels.Y * NarrowAspectRatio;
        int gutter = narrow ? 36 : 64;
        _margins.AddThemeConstantOverride("margin_left", gutter);
        _margins.AddThemeConstantOverride("margin_right", gutter);
        _body.Vertical = narrow;
        float width = _window.GetVisibleRect().Size.X - gutter * 2;
        if (!narrow) width = (width - _body.GetThemeConstant("separation")) * WidePreviewShare;
        float height = Mathf.Max(0f, width / PreviewAspectRatio);
        _aperture.CustomMinimumSize = new Vector2(0, narrow ? Mathf.Min(height, MaxNarrowPreviewHeight) : height);
        foreach (var etching in _etchings) etching.Measure();
    }

    private void OnPresentationPreferences(UiPreferences preferences)
    {
        GetNode<Label>("%ShortcutHint").Visible = preferences.ShowButtonHints;
        foreach (var etching in _etchings) etching.SetMotion(preferences.AnimateInterface);
        PresentationPreferencesChanged?.Invoke(preferences);
    }

    private void OnControlPreferences(ControlPreferences preferences) => ControlPreferencesChanged?.Invoke(preferences);

    private void BindLighting()
    {
        if (IsInstanceValid(Station))
            _quality.BindSolarLight(Station.Ocean?.Atmosphere ??
                throw new InvalidOperationException("The settings need the station's ready sun."));
        if (IsInstanceValid(Beacon))
        {
            _quality.BindBeacon(Beacon.Signal);
            return;
        }
        if (!IsInstanceValid(Station)) throw new InvalidOperationException("The settings need a station or beacon.");
        _quality.BindBeacon(Station.BeaconSignal);
        Station.SummitLoaded += BindStationBeacon;
        BindStationBeacon();
    }

    private void BindStationBeacon() => Beacon = Station.Beacon;

    public override void _ExitTree()
    {
        _sceneDrawSuspension.Resume();
        DisconnectStationReady();
        if (IsInstanceValid(Station)) Station.SummitLoaded -= BindStationBeacon;
        if (IsInstanceValid(_window))
        {
            _window.SizeChanged -= FitLayout;
            _window.DpiChanged -= FitLayout;
        }
        if (IsInstanceValid(_accessibility)) _accessibility.PreferencesChanged -= OnPresentationPreferences;
        if (IsInstanceValid(_controls)) _controls.PreferencesChanged -= OnControlPreferences;
        if (IsInstanceValid(_quality)) _quality.TrialRequested -= TryQuality;
        for (int index = 0; index < (_pageEdits?.Length ?? 0); index++)
            _pages[index].Edited -= _pageEdits[index];
        _defaults?.Dispose();
        DisposeDraft();
    }

    public void Open()
    {
        if (Visible) throw new InvalidOperationException("The settings panel is already open.");
        _baseline = CaptureSettings();
        _draft = new ConfigFile();
        _applied = new ConfigFile();
        SettingsValues.Copy(_baseline, _draft);
        SettingsValues.Copy(_baseline, _applied);
        foreach (var page in _pages) page.Edit(_draft);
        _locale = TranslationServer.GetLocale();
        _status.Hide();
        RefreshActionText();
        _scroll.ScrollVertical = 0;
        Show();
        foreach (var etching in _etchings) etching.Refresh();
        _preview.StartPreview();
        if (!_sessionBackdrop) _sceneDrawSuspension.Suspend(GetViewport());
        _tabs[(int)_activePage].GrabFocus();
        if (_recoveredConfig) ShowStatus(ReleaseLabel("设置已从可用副本或默认值恢复。", "Settings recovered from a backup or defaults."));
    }

    private ConfigFile CaptureSettings()
    {
        var state = new ConfigFile();
        foreach (var page in _pages) page.Capture(state);
        return state;
    }

    private void EditPage(Page page)
    {
        if (!Visible || _baseline == null) return;
        _pages[(int)page].Write(_draft);
        PreviewPage(page);
    }

    private void PreviewPage(Page page)
    {
        try
        {
            if (page is Page.Display or Page.Audio or Page.Accessibility)
            {
                _pages[(int)page].Validate(_draft);
                ApplyPage(page, _draft);
            }
            if (page == Page.Display && _display.HasWindowChange(_draft, _baseline)) StartDisplayTrial();
            if (page == Page.Accessibility) RefreshPageLabels(page);
            RefreshActionText();
        }
        catch (Exception failure) when (IsSettingFailure(failure))
        {
            if (_windowTrial != null) RevertDisplayTrial();
            ShowFailure(failure);
        }
    }

    private void RefreshPageLabels(Page edited)
    {
        string locale = TranslationServer.GetLocale();
        if (_locale == locale) return;
        _locale = locale;
        for (int index = 0; index < _pages.Length; index++)
            if (index != (int)edited) _pages[index].Edit(_draft);
    }

    private void TryQuality()
    {
        RequireOpen();
        try
        {
            _quality.Validate(_draft);
            ApplyPage(Page.Quality, _draft);
        }
        catch (Exception failure) when (IsSettingFailure(failure)) { ShowFailure(failure); }
    }

    private void ApplyPage(Page page, ConfigFile state)
    {
        string section = Sections[(int)page];
        if (SettingsValues.Matches(state, _applied, section)) return;
        var previousQuality = page == Page.Quality ? _quality.Current() : default;
        try { ApplyRuntime(page, state, _applied); }
        catch (Exception failure) when (IsSettingFailure(failure))
        {
            ApplyRuntime(page, _applied, state);
            throw;
        }
        SettingsValues.CopySection(state, _applied, section);
        if (page == Page.Quality) _preview.RefreshQuality(_quality.Current() != previousQuality);
    }

    private void ApplyRuntime(Page page, ConfigFile state, ConfigFile previous)
    {
        if (page == Page.Display) _display.ApplySafeOptions(state, previous);
        else _pages[(int)page].Apply(state);
    }

    private bool HasEdits() => Sections.Any(section => !SettingsValues.Matches(_draft, _baseline, section));

    internal void HandleBack()
    {
        if (!Visible) return;
        if (_windowTrial != null) RevertDisplayTrial();
        else if (_backPrompt.Visible) ClosePrompt(_backPrompt);
        else if (_resetPrompt.Visible) ClosePrompt(_resetPrompt);
        else if (CancelPageInput()) return;
        else if (HasEdits()) ShowBackPrompt();
        else ClosePanel();
    }

    private void ClosePrompt(Window prompt)
    {
        prompt.Hide();
        FocusActiveTab();
    }

    public void Cancel()
    {
        RequireOpen();
        RestoreSession();
        ClosePanel();
    }

    public void SaveAndClose()
    {
        RequireOpen();
        if (_windowTrial != null) return;
        if (HasEdits() && !CommitSettings()) return;
        ClosePanel();
    }

    private bool CommitSettings()
    {
        try
        {
            foreach (var page in _pages) page.Validate(_draft);
            foreach (var page in Enum.GetValues<Page>()) ApplyPage(page, _draft);
            using var saved = SettingsStorage.Load(ConfigPath);
            SettingsValues.Copy(_draft, saved);
            _display.CaptureWindow(saved);
            SettingsStorage.Save(ConfigPath, saved, _recoveredConfig);
            _recoveredConfig = false;
            return true;
        }
        catch (Exception failure) when (IsSettingFailure(failure))
        {
            RestoreSession();
            ShowFailure(failure);
            return false;
        }
    }

    private void RequireOpen()
    {
        if (!Visible) throw new InvalidOperationException("The settings panel is already closed.");
    }

    private void RestoreSavedOptions()
    {
        using var saved = SettingsStorage.Load(ConfigPath, out _recoveredConfig);
        if (TryApplyStoredOptions(saved)) return;
        _recoveredConfig = true;
        using var backup = SettingsStorage.LoadBackup(ConfigPath);
        if (!TryApplyStoredOptions(backup)) TryApplyStoredOptions(_defaults);
    }

    private bool TryApplyStoredOptions(ConfigFile config)
    {
        try
        {
            if (config.GetSections().Length == 0) return true;
            ApplyInitialQualityDefault(config);
            foreach (var page in _pages) page.Validate(config);
            foreach (var page in _pages) page.Apply(config);
            return true;
        }
        catch (Exception failure) when (IsSettingFailure(failure))
        {
            GD.PushWarning(failure.Message);
            return false;
        }
    }

    private void ApplyInitialQualityDefault(ConfigFile config)
    {
        var firstRun = config.GetValue("ui", FirstRunCompletedKey, false);
        if (!config.HasSection("quality") && firstRun.VariantType == Variant.Type.Bool && firstRun.AsBool())
            _quality.WriteDefaultPreset(config);
    }

    private static bool IsSettingFailure(Exception failure) =>
        failure is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException;

    private void RestoreSession()
    {
        if (_windowTrial != null) RevertDisplayTrial();
        foreach (var page in Enum.GetValues<Page>()) ApplyPage(page, _baseline);
    }

    private void ResetPage()
    {
        string section = Sections[(int)_activePage];
        SettingsValues.CopySection(_defaults, _draft, section);
        _pages[(int)_activePage].Edit(_draft);
        PreviewPage(_activePage);
    }

    private void ResetAll()
    {
        SettingsValues.Copy(_defaults, _draft);
        foreach (var page in _pages) page.Edit(_draft);
        foreach (var page in Enum.GetValues<Page>()) PreviewPage(page);
    }

    private void ClosePanel()
    {
        _preview.StopPreview();
        Hide();
        _sceneDrawSuspension.Resume();
        DisposeDraft();
        Closed?.Invoke();
    }

    private void DisposeDraft()
    {
        _draft?.Dispose();
        _applied?.Dispose();
        _baseline?.Dispose();
        _draft = _applied = _baseline = null;
    }
}
