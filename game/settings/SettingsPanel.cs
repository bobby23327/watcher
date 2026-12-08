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
    internal event Action<InkQualityTier> InkQualityChanged;
    internal InkQualityTier CurrentInkQuality { get; private set; } = InkQualityTier.Balanced;

    private const int NarrowWindowPixels = 1280;
    private const float NarrowAspectRatio = 1.38f;
    private const float PreviewAspectRatio = 16f / 9f;
    private const float WidePreviewShare = 0.50f;
    private const float MaxNarrowPreviewHeight = 320f;
    private const int InkBackdropLayer = 8;

    private Window _window;
    private Control _interface;
    private ColorRect _fallbackBackdrop;
    private MarginContainer _margins;
    private BoxContainer _body;
    private Control _controlsIsland, _controlsPadding;
    private Control _previewIsland, _previewPadding;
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
    private SettingsPageRenderCache _pageRenderCache;
    private CanvasLayer _inkLayer;
    private InkModalController _controlsInk, _previewInk;
    private Vector2 _wind;
    private float _gale;
    private ConfigFile _baseline;
    private ConfigFile _draft;
    private ConfigFile _applied;
    private ConfigFile _defaults;
    private readonly ConfigFile _savedOptions = new();
    private Page _activePage;
    private bool _sessionBackdrop, _recoveredConfig;
    private readonly Viewport3DSuspension _sceneDrawSuspension = new();

    public override void _Ready()
    {
        BindLayout();
        BindPages();
        _preview = GetNode<LighthousePreview>("%PreviewViewport");
        BindPageRendering();
        SetProcess(false);
        _quality.BindShore(Shore);
        if (IsInstanceValid(Station) && !Station.IsNodeReady())
            NodeSignal.Connect(Station, Node.SignalName.Ready, this, MethodName.InitializeSettings);
        else InitializeSettings();
    }

    private void InitializeSettings()
    {
        DisconnectStationReady();
        BindLighting();
        _defaults = CreateDefaults();
        RestoreSavedOptions();
        PublishInkQuality();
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
        _controlsIsland = GetNode<Control>("%ControlsIsland");
        _controlsPadding = GetNode<Control>("%ControlsPadding");
        _previewIsland = GetNode<Control>("%PreviewIsland");
        _previewPadding = GetNode<Control>("%PreviewPadding");
        _scroll = GetNode<ScrollContainer>("%Scroll");
        _aperture = GetNode<AspectRatioContainer>("%Aperture");
        _window = GetWindow();
        _window.SizeChanged += FitLayout;
        _window.DpiChanged += FitLayout;
        GetNode<Button>("%Done").Pressed += SaveAndClose;
        GetNode<Button>("%Cancel").Pressed += Cancel;
        GetNode<Button>("%ResetPage").Pressed += ResetPage;
        GetNode<Button>("%ResetAll").Pressed += PromptResetAll;
        BuildInkIslands();
        BindDialogs();
        FitLayout();
    }

    private void BuildInkIslands()
    {
        _inkLayer = new CanvasLayer
        {
            Name = "SettingsInkLayer",
            Layer = InkBackdropLayer,
            ProcessMode = ProcessModeEnum.Always,
        };
        AddChild(_inkLayer);
        _controlsInk = new InkModalController { Name = "ControlsInk" };
        _previewInk = new InkModalController { Name = "PreviewInk" };
        _inkLayer.AddChild(_controlsInk);
        _inkLayer.AddChild(_previewInk);
        _controlsInk.Configure(InkModalConfig.FloatingPanel, _controlsPadding, animateContentOffset: false);
        _previewInk.Configure(InkModalConfig.FloatingPanel, _previewPadding, animateContentOffset: false);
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
        UpdatePageRendering();
    }

    private void BindPageRendering()
    {
        if (RenderingServer.GetRenderingDevice() == null) return;
        _pageRenderCache = new SettingsPageRenderCache(_scroll, _controlsPadding);
        VisibilityChanged += UpdatePageRendering;
        _controlsInk.Opened += _pageRenderCache.Invalidate;
        UpdatePageRendering();
    }

    private void UpdatePageRendering()
    {
        bool cachePage = Visible && _activePage is Page.Controls or Page.Accessibility;
        _pageRenderCache?.SetPage(cachePage ? _pageControls[(int)_activePage] : null);
    }

    internal T GetPage<T>(Page page) where T : Control => (T)_pageControls[(int)page];

    internal void UseSessionBackdrop()
    {
        if (Visible) throw new InvalidOperationException("Set the session backdrop before opening settings.");
        _sessionBackdrop = true;
        _fallbackBackdrop?.Hide();
    }

    internal void ApplySeaInkTheme(Theme theme, Shader previewMask)
    {
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(previewMask);
        _pageRenderCache?.Invalidate();
        _interface.Theme = theme;
        _preview.ApplyMask(previewMask);
        InkUiTheme.ApplyButtonPalette(GetNode<Button>("%Done"), InkThemePreset.Abyssal, primary: true);
    }

    internal void SetWind(Vector2 wind, float gale)
    {
        (_wind, _gale) = (wind, gale);
        _controlsInk?.SetWind(wind, gale);
        _previewInk?.SetWind(wind, gale);
        _preview?.SetWind(wind, gale);
    }

    internal void SetInkQuality(InkQualityTier quality)
    {
        CurrentInkQuality = quality;
        _controlsInk?.SetQuality(quality);
        _previewInk?.SetQuality(quality);
    }

    internal void PresentInkForMeasure()
    {
        var prefs = PresentationPreferences;
        ApplyInkAppearance(prefs);
        _controlsInk.OpenModal(_controlsIsland, new InkOpenOptions(Theme: InkThemePreset.Abyssal));
        _previewInk.OpenModal(_previewIsland, new InkOpenOptions(Theme: InkThemePreset.Abyssal));
    }

    internal void ResetInkImmediate()
    {
        _pageRenderCache?.Invalidate();
        _controlsInk?.ResetImmediate();
        _previewInk?.ResetImmediate();
        _preview?.SetApertureProgress(0f);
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
        int gutterX = narrow ? 44 : 76;
        int gutterY = narrow ? 36 : 56;
        _margins.AddThemeConstantOverride("margin_left", gutterX);
        _margins.AddThemeConstantOverride("margin_right", gutterX);
        _margins.AddThemeConstantOverride("margin_top", gutterY);
        _margins.AddThemeConstantOverride("margin_bottom", gutterY);
        _body.Vertical = narrow;
        _body.AddThemeConstantOverride("separation", narrow ? 34 : 56);
        _previewIsland.SizeFlagsVertical = narrow ? Control.SizeFlags.ShrinkBegin : Control.SizeFlags.ShrinkCenter;

        float width = _window.GetVisibleRect().Size.X - gutterX * 2f;
        if (!narrow) width = (width - 56f) * WidePreviewShare;
        float innerWidth = Mathf.Max(120f, width - 56f);
        float height = Mathf.Max(0f, innerWidth / PreviewAspectRatio);
        _aperture.CustomMinimumSize = new Vector2(0, narrow ? Mathf.Min(height, MaxNarrowPreviewHeight) : height);
        _pageRenderCache?.Invalidate();
        _preview?.RequestResize();
    }

    private void OnPresentationPreferences(UiPreferences preferences)
    {
        _pageRenderCache?.Invalidate();
        GetNode<Label>("%ShortcutHint").Visible = preferences.ShowButtonHints;
        ApplyInkAppearance(preferences);
        PresentationPreferencesChanged?.Invoke(preferences);
    }

    private void ApplyInkAppearance(UiPreferences preferences)
    {
        bool reduceMotion = !preferences.AnimateInterface;
        _controlsInk?.SetAppearance(preferences.InkOpacity, reduceMotion, preferences.ReduceFlashes);
        _previewInk?.SetAppearance(preferences.InkOpacity, reduceMotion, preferences.ReduceFlashes);
        _preview?.SetMotion(preferences.AnimateInterface);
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

    public override void _Process(double delta)
    {
        if (_previewInk.IsOpenOrOpening) _preview.SetApertureProgress(_previewInk.Progress);
        if (_previewInk.Phase != InkModalPhase.Opening) SetProcess(false);
    }

    public override void _ExitTree()
    {
        UnbindPageRendering();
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
        _savedOptions.Dispose();
        DisposeDraft();
    }

    private void UnbindPageRendering()
    {
        if (_pageRenderCache == null) return;
        VisibilityChanged -= UpdatePageRendering;
        _controlsInk.Opened -= _pageRenderCache.Invalidate;
        _pageRenderCache.Dispose();
        _pageRenderCache = null;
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
        ApplyInkAppearance(PresentationPreferences);
        _controlsInk.SetQuality(CurrentInkQuality);
        _previewInk.SetQuality(CurrentInkQuality);
        _controlsInk.SetWind(_wind, _gale);
        _previewInk.SetWind(_wind, _gale);
        _controlsInk.OpenModal(_controlsIsland, new InkOpenOptions(Theme: InkThemePreset.Abyssal));
        _previewInk.OpenModal(_previewIsland, new InkOpenOptions(Theme: InkThemePreset.Abyssal));
        _preview.StartPreview();
        _preview.SetApertureProgress(_previewInk.Progress);
        SetProcess(_previewInk.Phase == InkModalPhase.Opening);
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

    private ConfigFile CreateDefaults()
    {
        var state = new ConfigFile();
        _display.WriteDefaults(state);
        _quality.WriteDefaultPreset(state);
        AudioSettingsPage.WriteDefaults(state);
        UiPreferences.Defaults.Write(state);
        ControlPreferences.Defaults.Write(state);
        ControlBindings.Defaults.Write(state);
        return state;
    }

    private void EditPage(Page page)
    {
        if (!Visible || _baseline == null) return;
        _pageRenderCache?.Invalidate();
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
        if (page == Page.Quality)
        {
            _preview.RefreshQuality(_quality.Current() != previousQuality);
            PublishInkQuality();
        }
    }

    private void PublishInkQuality()
    {
        var tier = InkModalConfig.FromRenderPreset(_quality.CurrentPreset());
        if (CurrentInkQuality == tier) return;
        SetInkQuality(tier);
        InkQualityChanged?.Invoke(tier);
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
        if (HasSettingsPrompt) _prompt.CancelActive();
        else if (CancelPageInput()) return;
        else if (HasEdits()) ShowBackPrompt();
        else ClosePanel();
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
        bool saved = HasEdits();
        if (saved && !CommitSettings()) return;
        ClosePanel();
    }

    private bool CommitSettings()
    {
        try
        {
            foreach (var page in _pages) page.Validate(_draft);
            foreach (var page in Enum.GetValues<Page>()) ApplyPage(page, _draft);
            using var saved = ReadOptionsForSave();
            SettingsValues.Copy(_draft, saved);
            _display.CaptureWindow(saved);
            SaveOptions(saved);
            return true;
        }
        catch (Exception failure) when (IsSettingFailure(failure))
        {
            RestoreSession();
            ShowFailure(failure);
            return false;
        }
    }

    private ConfigFile ReadOptionsForSave()
    {
        if (!_recoveredConfig) return SettingsStorage.Load(ConfigPath, out _recoveredConfig);
        var copy = new ConfigFile();
        SettingsValues.Copy(_savedOptions, copy);
        return copy;
    }

    private void SaveOptions(ConfigFile config)
    {
        foreach (var page in _pages) page.Validate(config);
        _display.MigrateSavedVsync(config);
        SettingsStorage.Save(ConfigPath, config, _recoveredConfig);
        SettingsValues.Copy(config, _savedOptions);
        _recoveredConfig = false;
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
        if (!TryApplyStoredOptions(backup)) ApplyStoredOptions(_defaults);
    }

    private bool TryApplyStoredOptions(ConfigFile config)
    {
        try
        {
            ApplyStoredOptions(config);
            return true;
        }
        catch (Exception failure) when (IsSettingFailure(failure))
        {
            GD.PushWarning(failure.Message);
            return false;
        }
    }

    private void ApplyStoredOptions(ConfigFile config)
    {
        if (config.GetSections().Length == 0) return;
        ApplyInitialQualityDefault(config);
        foreach (var page in _pages) page.Validate(config);
        _display.MigrateSavedVsync(config);
        foreach (var page in _pages) page.Apply(config);
        SettingsValues.Copy(config, _savedOptions);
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
        DismissSettingsPrompt();
        _preview.StopPreview();
        SetProcess(false);
        Hide();
        if (PresentationPreferences.AnimateInterface)
        {
            _controlsInk?.CloseModal();
            _previewInk?.CloseModal();
        }
        else
        {
            _controlsInk?.ResetImmediate();
            _previewInk?.ResetImmediate();
        }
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
