using Godot;
using System;
using System.Collections.Generic;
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

    private const int NarrowWindowPixels = 1100;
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
    private Action[] _previewEdits;
    private QualitySettingsPage _quality;
    private AccessibilitySettingsPage _accessibility;
    private ControlsSettingsPage _controls;
    private LighthousePreview _preview;
    private SettingsEtching[] _etchings = [];
    private ConfigFile _baseline;
    private ConfigFile _selection;
    private readonly Dictionary<ISettingsPage, HashSet<SettingField>> _editedPages = new();
    private Page _activePage;
    private bool _sessionBackdrop;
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
        using var saved = LoadConfig();
        if (saved.GetSections().Length > 0)
            Apply(saved);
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
        FitLayout();
    }

    private void BindPages()
    {
        _tabs = GetNode<HBoxContainer>("%Tabs").GetChildren().Cast<Button>().ToArray();
        _pageControls = GetNode<VBoxContainer>("%Pages").GetChildren().Cast<Control>().ToArray();
        _pages = _pageControls.Cast<ISettingsPage>().ToArray();
        var pages = Enum.GetValues<Page>();
        if (_tabs.Length != pages.Length || _pages.Length != pages.Length)
            throw new InvalidOperationException("Each settings page needs one navigation button.");
        _quality = GetPage<QualitySettingsPage>(Page.Quality);
        _accessibility = GetPage<AccessibilitySettingsPage>(Page.Accessibility);
        _accessibility.PreferencesChanged += OnPresentationPreferences;
        _controls = GetPage<ControlsSettingsPage>(Page.Controls);
        _controls.PreferencesChanged += OnControlPreferences;
        _previewEdits = _pages.Select(page => (Action)(() => PreviewChanges(page))).ToArray();
        foreach (var page in pages)
        {
            int index = (int)page;
            _pages[index].Edited += _previewEdits[index];
            _tabs[index].Pressed += () => SelectPage(page);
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
                .Select(control => SettingsEtching.Attach(control, etchedBrass, PresentationPreferences.Motion)).ToArray();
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
        foreach (var etching in _etchings) etching.SetMotion(preferences.Motion);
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
        if (_previewEdits != null)
            for (int index = 0; index < _previewEdits.Length; index++)
                _pages[index].Edited -= _previewEdits[index];
        ClearEdits();
    }

    public void Open()
    {
        if (Visible) throw new InvalidOperationException("The settings panel is already open.");
        _baseline = new ConfigFile();
        _selection = new ConfigFile();
        using var live = new ConfigFile();
        foreach (var page in _pages)
        {
            page.Capture(live);
            page.Edit(live);
            page.Write(_selection);
        }
        _scroll.ScrollVertical = 0;
        Show();
        foreach (var etching in _etchings) etching.Refresh();
        _preview.StartPreview();
        if (!_sessionBackdrop) _sceneDrawSuspension.Suspend(GetViewport());
        _tabs[(int)_activePage].GrabFocus();
    }

    private readonly record struct SettingField(string Section, string Key)
    {
        internal Variant Read(ConfigFile state) => state.GetValue(Section, Key);
        internal void Copy(ConfigFile source, ConfigFile target) => target.SetValue(Section, Key, Read(source));
    }

    private void PreviewChanges(ISettingsPage page)
    {
        if (!Visible) return;
        using var selected = new ConfigFile();
        page.Write(selected);
        var changed = Fields(selected)
            .Where(field => !Equals(field.Read(selected).Obj, field.Read(_selection).Obj)).ToArray();
        if (changed.Length == 0) return;
        using var live = new ConfigFile();
        page.Capture(live);
        ApplyEdits(page, selected, live, changed);
        if (!_editedPages.TryGetValue(page, out var edits)) _editedPages.Add(page, edits = []);
        foreach (var field in changed)
        {
            if (edits.Add(field)) field.Copy(live, _baseline);
            field.Copy(selected, _selection);
        }
    }

    private static IEnumerable<SettingField> Fields(ConfigFile state) =>
        state.GetSections().SelectMany(section => state.GetSectionKeys(section).Select(key => new SettingField(section, key)));

    private void ApplyEdits(ISettingsPage page, ConfigFile edits, ConfigFile live, IEnumerable<SettingField> changed)
    {
        // The display page applies sparse fields directly, so FPS or VSync cannot write the window mode or size.
        using var patch = new ConfigFile();
        if (page is not DisplaySettingsPage)
            foreach (var field in Fields(live)) field.Copy(live, patch);
        foreach (var field in changed) field.Copy(edits, patch);
        ApplyPage(page, patch);
    }

    private void Apply(ConfigFile state)
    {
        foreach (var page in _pages)
            ApplyPage(page, state);
    }

    private void ApplyPage(ISettingsPage page, ConfigFile state)
    {
        if (page != _quality)
        {
            page.Apply(state);
            return;
        }
        var before = _quality.Current();
        page.Apply(state);
        _preview.RefreshQuality(_quality.Current() != before);
    }

    public void Cancel()
    {
        RequireOpen();
        foreach (var (page, fields) in _editedPages)
        {
            using var live = new ConfigFile();
            page.Capture(live);
            ApplyEdits(page, _baseline, live, fields);
        }
        ClosePanel();
    }

    public void SaveAndClose()
    {
        RequireOpen();
        if (_editedPages.Count > 0)
        {
            using var saved = LoadConfig();
            foreach (var page in _pages)
                if (page is DisplaySettingsPage display) display.Persist(saved);
                else page.Write(saved);
            SaveConfig(saved);
        }
        ClosePanel();
    }

    private void RequireOpen()
    {
        if (!Visible) throw new InvalidOperationException("The settings panel is already closed.");
    }

    private ConfigFile LoadConfig()
    {
        var config = new ConfigFile();
        var error = config.Load(ConfigPath);
        if (error != Error.Ok && error != Error.FileNotFound)
            throw new IOException($"Cannot read {ConfigPath}: {error}.");
        return config;
    }

    private void SaveConfig(ConfigFile config)
    {
        var path = ProjectSettings.GlobalizePath(ConfigPath);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, config.EncodeToText());
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private void ClosePanel()
    {
        _preview.StopPreview();
        Hide();
        _sceneDrawSuspension.Resume();
        ClearEdits();
        Closed?.Invoke();
    }

    private void ClearEdits()
    {
        _selection?.Dispose();
        _baseline?.Dispose();
        _selection = _baseline = null;
        _editedPages.Clear();
    }
}
