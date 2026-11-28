using Godot;
using System;
using System.IO;
using System.Linq;

public partial class SettingsPanel : CanvasLayer
{
    [Export(PropertyHint.File, "*.cfg")]
    public string ConfigPath { get; set; } = "user://settings.cfg";
    [Export] public Surf Shore { get; set; }
    [Export] public WatchStation Station { get; set; }
    [Export] public LighthouseBeacon Beacon { get; set; }
    public event Action Closed;

    private TabContainer _tabs;
    private ISettingsPage[] _pages;
    private QualitySettingsPage _quality;
    private LighthousePreview _preview;
    private ConfigFile _baseline;
    private ConfigFile _draft;
    private bool _edited;
    private readonly Viewport3DSuspension _sceneDrawSuspension = new();

    public override void _Ready()
    {
        _tabs = GetNode<TabContainer>("%Pages");
        _pages = _tabs.GetChildren().Cast<ISettingsPage>().ToArray();
        if (_pages.Length == 0)
            throw new InvalidOperationException("The settings panel needs at least one category.");
        _preview = GetNode<LighthousePreview>("%PreviewViewport");
        _quality = _pages.OfType<QualitySettingsPage>().Single();
        _quality.BindShore(Shore);
        BindLighting();
        foreach (var page in _pages) page.Edited += PreviewChanges;
        GetNode<Button>("%Done").Pressed += SaveAndClose;
        GetNode<Button>("%Cancel").Pressed += Cancel;
        using var saved = LoadConfig();
        if (saved.GetSections().Length > 0)
            Apply(saved);
    }

    public void BindPreview(ObservationPoint point, Camera3D player, Compositor compositor) =>
        _preview.Frame(point, player, compositor);

    private void BindLighting()
    {
        if (IsInstanceValid(Beacon))
        {
            _quality.BindBeacon(Beacon);
            return;
        }
        if (!IsInstanceValid(Station)) throw new InvalidOperationException("The settings need a station or beacon.");
        Station.SummitLoaded += BindStationBeacon;
        if (Station.Beacon != null) BindStationBeacon();
    }

    private void BindStationBeacon()
    {
        Beacon = Station.Beacon;
        _quality.BindBeacon(Beacon);
    }

    public override void _ExitTree()
    {
        _sceneDrawSuspension.Resume();
        if (IsInstanceValid(Station)) Station.SummitLoaded -= BindStationBeacon;
        if (_pages != null)
            foreach (var page in _pages) page.Edited -= PreviewChanges;
        _baseline?.Dispose();
        _draft?.Dispose();
        _baseline = _draft = null;
    }

    public void Open()
    {
        if (Visible) throw new InvalidOperationException("The settings panel is already open.");
        _baseline = new ConfigFile();
        _draft = new ConfigFile();
        foreach (var page in _pages)
        {
            page.Capture(_baseline);
            page.Edit(_baseline);
        }
        _edited = false;
        Show();
        _preview.StartPreview();
        // The opaque settings backdrop covers the scene, while the preview owns its own viewport.
        _sceneDrawSuspension.Suspend(GetViewport());
        _tabs.GetTabBar().GrabFocus();
    }

    private void PreviewChanges()
    {
        if (!Visible) return;
        foreach (var page in _pages)
            page.Write(_draft);
        Apply(_draft);
        _edited = true;
    }

    private void Apply(ConfigFile state)
    {
        foreach (var page in _pages)
            page.Apply(state);
        _preview.SyncQuality();
    }

    public void Cancel()
    {
        if (_edited) Apply(_baseline);
        ClosePanel();
    }

    public void SaveAndClose()
    {
        if (_edited)
        {
            using var saved = LoadConfig();
            foreach (var page in _pages)
                page.Write(saved);
            SaveConfig(saved);
        }
        ClosePanel();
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
        _draft.Dispose();
        _baseline.Dispose();
        _baseline = _draft = null;
        Closed?.Invoke();
    }
}
