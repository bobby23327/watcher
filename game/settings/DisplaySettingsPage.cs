using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class DisplaySettingsPage : VBoxContainer, ISettingsPage
{
    public event Action Edited;

    internal const string Section = "display";
    internal const string WindowModeKey = "window_mode";
    internal const string WindowSizeKey = "window_size";
    private const string VsyncKey = "vsync";
    private const string FpsLimitKey = "fps_limit";
    private const int DefaultFpsLimit = 0;
    private static readonly Window.ModeEnum[] ModeOptions =
        [Window.ModeEnum.Windowed, Window.ModeEnum.Maximized, Window.ModeEnum.Fullscreen, Window.ModeEnum.ExclusiveFullscreen];
    private static readonly (DisplayServer.VSyncMode Mode, string Label)[] SyncOptions =
    [
        (DisplayServer.VSyncMode.Disabled, "UI_SETTINGS_OFF"),
        (DisplayServer.VSyncMode.Enabled, "UI_SETTINGS_ON"),
        (DisplayServer.VSyncMode.Adaptive, "UI_SETTINGS_VSYNC_ADAPTIVE"),
        (DisplayServer.VSyncMode.Mailbox, "UI_SETTINGS_VSYNC_MAILBOX"),
    ];

    private static readonly Vector2I[] WindowSizes =
    {
        new(960, 540), new(1280, 720), new(1280, 800), new(1366, 768), new(1440, 810),
        new(1440, 900), new(1600, 900), new(1920, 1080), new(1920, 1200),
        new(2560, 1440), new(2560, 1600), new(3440, 1440), new(3840, 2160)
    };
    private static readonly int[] FpsLimits = { 0, 30, 40, 60, 75, 90, 120, 144, 165, 240 };
    private static readonly SettingField<int> WindowMode = new(Section, WindowModeKey, value => value,
        Integer, value => Array.IndexOf(ModeOptions, (Window.ModeEnum)value) >= 0);
    private static readonly SettingField<Vector2I> WindowSize = new(Section, WindowSizeKey, value => value,
        value => value.AsVector2I(), value => value.X > 0 && value.Y > 0);
    private static readonly SettingField<int> Vsync = new(Section, VsyncKey, value => value,
        Integer, value => Array.Exists(SyncOptions, option => option.Mode == (DisplayServer.VSyncMode)value));
    private static readonly SettingField<int> FrameLimit = new(Section, FpsLimitKey, value => value,
        Integer, value => value >= 0);

    private SettingsChoice _mode, _resolution, _vsync, _fpsLimit;
    private Label _windowHint;
    private Window _nativeWindow;
    private Vector2I _windowedSize;
    private Vector2I[] _resolutions;
    private int[] _limits;
    private (DisplayServer.VSyncMode Mode, string Label)[] _syncOptions;
    private bool _isD3D12;

    private bool HasDisplay => DisplayServer.GetName() != "headless";
    internal bool HasNativeWindow => HasDisplay && !Engine.IsEmbeddedInEditor();

    public override void _EnterTree()
    {
        if (!HasNativeWindow) return;
        _nativeWindow = GetWindow();
        _nativeWindow.SizeChanged += RememberWindowedSize;
        RememberWindowedSize();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_nativeWindow)) _nativeWindow.SizeChanged -= RememberWindowedSize;
        _nativeWindow = null;
    }

    public override void _Ready()
    {
        _mode = GetNode<SettingsChoice>("%Mode");
        _resolution = GetNode<SettingsChoice>("%Resolution");
        _vsync = GetNode<SettingsChoice>("%Vsync");
        _fpsLimit = GetNode<SettingsChoice>("%FpsLimit");
        _windowHint = GetNode<Label>("%WindowHint");
        _isD3D12 = HasDisplay && RenderingServer.GetCurrentRenderingDriverName() == "d3d12";
        _syncOptions = _isD3D12 ? SyncOptions.Where(option => option.Mode != DisplayServer.VSyncMode.Adaptive).ToArray()
            : SyncOptions;
        _mode.ValueChanged += () => { UpdateWindowControls(); Edited?.Invoke(); };
        _resolution.ValueChanged += () => Edited?.Invoke();
        _vsync.ValueChanged += () => Edited?.Invoke();
        _fpsLimit.ValueChanged += () => Edited?.Invoke();
    }

    public void Capture(ConfigFile state)
    {
        CaptureWindow(state);
        if (HasDisplay)
            Vsync.Write(state, (int)NormalizeVsync(DisplayServer.WindowGetVsyncMode(GetWindow().GetWindowId())));
        FrameLimit.Write(state, Engine.MaxFps);
    }

    internal void WriteDefaults(ConfigFile state)
    {
        if (HasNativeWindow)
        {
            WindowMode.Write(state, (int)Window.ModeEnum.Windowed);
            WindowSize.Write(state, new Vector2I(ProjectWindowDimension("width"), ProjectWindowDimension("height")));
        }
        if (HasDisplay) Vsync.Write(state, (int)DisplayServer.VSyncMode.Enabled);
        FrameLimit.Write(state, DefaultFpsLimit);
    }

    internal void MigrateSavedVsync(ConfigFile state)
    {
        int enabled = (int)DisplayServer.VSyncMode.Enabled;
        if (_isD3D12 && Vsync.Read(state, enabled) == (int)DisplayServer.VSyncMode.Adaptive)
            Vsync.Write(state, enabled);
    }

    internal void CaptureWindow(ConfigFile state)
    {
        if (!HasNativeWindow) return;
        WindowMode.Write(state, (int)CurrentMode());
        WindowSize.Write(state, CurrentWindowedSize());
    }

    public void Edit(ConfigFile state)
    {
        var settings = Read(state);
        _mode.SetLocalizedOptions(Array.IndexOf(ModeOptions, settings.Mode), "UI_SETTINGS_WINDOWED",
            "UI_SETTINGS_MAXIMIZED", "UI_SETTINGS_BORDERLESS", "UI_SETTINGS_EXCLUSIVE");
        _vsync.SetOptions(_syncOptions.Select(option => UiText.Label(option.Label)),
            Array.FindIndex(_syncOptions, option => option.Mode == settings.Vsync));
        _vsync.Disabled = !HasDisplay;
        PopulateResolutions(settings.WindowSize);
        PopulateFrameRates(settings.Fps);
        UpdateWindowControls();
    }

    public void Write(ConfigFile state)
    {
        if (HasNativeWindow)
        {
            WindowMode.Write(state, (int)ModeOptions[_mode.SelectedIndex]);
            WindowSize.Write(state, _resolutions[_resolution.SelectedIndex]);
        }
        if (HasDisplay)
            Vsync.Write(state, (int)_syncOptions[_vsync.SelectedIndex].Mode);
        FrameLimit.Write(state, _limits[_fpsLimit.SelectedIndex]);
    }

    public void Validate(ConfigFile state) => _ = Read(state);

    public void Apply(ConfigFile state)
    {
        ApplySafeOptions(state);
        ApplyWindowOptions(state);
    }

    internal void ApplySafeOptions(ConfigFile state, ConfigFile previous = null)
    {
        var settings = Read(state);
        if (HasDisplay && HasChange(state, previous, VsyncKey))
        {
            int id = GetWindow().GetWindowId();
            if (DisplayServer.WindowGetVsyncMode(id) != settings.Vsync)
                DisplayServer.WindowSetVsyncMode(settings.Vsync, id);
        }
        if (HasChange(state, previous, FpsLimitKey) && Engine.MaxFps != settings.Fps)
            Engine.MaxFps = settings.Fps;
    }

    private static bool HasChange(ConfigFile state, ConfigFile previous, string key) =>
        state.HasSectionKey(Section, key) && (previous == null || !SettingsValues.MatchesKey(state, previous, Section, key));

    internal bool HasWindowChange(ConfigFile draft, ConfigFile baseline) => HasNativeWindow &&
        (!SettingsValues.MatchesKey(draft, baseline, Section, WindowModeKey) ||
         !SettingsValues.MatchesKey(draft, baseline, Section, WindowSizeKey));

    internal static void CopyWindowOptions(ConfigFile source, ConfigFile target)
    {
        foreach (var key in new[] { WindowModeKey, WindowSizeKey })
            if (source.HasSectionKey(Section, key))
                target.SetValue(Section, key, source.GetValue(Section, key));
    }

    internal void ApplyWindowOptions(ConfigFile state)
    {
        if (!HasNativeWindow ||
            !(state.HasSectionKey(Section, WindowModeKey) || state.HasSectionKey(Section, WindowSizeKey))) return;
        var settings = Read(state);
        ApplyWindow(settings.Mode, settings.WindowSize);
    }

    internal bool WindowMatches(ConfigFile state)
    {
        var settings = Read(state);
        return _nativeWindow.Mode == settings.Mode && (settings.Mode != Window.ModeEnum.Windowed ||
            _nativeWindow.Size == ConstrainWindowSize(settings.WindowSize));
    }

    internal Rect2I ScreenBounds
    {
        get
        {
            int screen = _nativeWindow.CurrentScreen;
            return new(DisplayServer.ScreenGetPosition(screen), DisplayServer.ScreenGetSize(screen));
        }
    }
    internal Vector2I WindowPosition => _nativeWindow.Position;

    internal void RestoreWindow(ConfigFile baseline, Rect2I screenBounds, Vector2I position)
    {
        if (ScreenBounds == screenBounds)
        {
            ApplyWindowOptions(baseline);
            if (_nativeWindow.Mode == Window.ModeEnum.Windowed)
            {
                _nativeWindow.Position = position;
                ResizeWindowedClient(_nativeWindow, _nativeWindow.Size);
            }
            return;
        }
        _nativeWindow.Mode = Window.ModeEnum.Windowed;
        _nativeWindow.CurrentScreen = DisplayServer.GetPrimaryScreen();
        ResizeWindowedClient(_nativeWindow, new Vector2I(ProjectWindowDimension("width"), ProjectWindowDimension("height")));
    }

    private void UpdateWindowControls()
    {
        bool windowed = ModeOptions[_mode.SelectedIndex] == Window.ModeEnum.Windowed;
        _mode.Disabled = !HasNativeWindow;
        _resolution.Disabled = !HasNativeWindow || !windowed;
        _windowHint.Text = WindowHint(windowed);
        _windowHint.Visible = _windowHint.Text.Length > 0;
    }

    private string WindowHint(bool windowed)
    {
        if (HasNativeWindow)
            return windowed ? "" : UiText.Label("UI_SETTINGS_WINDOW_FOLLOW_DISPLAY");
        return UiText.Label(HasDisplay ? "UI_SETTINGS_WINDOW_EMBEDDED" : "UI_SETTINGS_WINDOW_HEADLESS");
    }

    private void PopulateResolutions(Vector2I current)
    {
        var available = HasNativeWindow ? UsableClientSize() : current;
        var sizes = new SortedSet<Vector2I>(Comparer<Vector2I>.Create((a, b) =>
            a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y))) { current };
        foreach (var size in WindowSizes)
            if (size.X <= available.X && size.Y <= available.Y)
                sizes.Add(size);
        _resolutions = sizes.ToArray();
        _resolution.SetOptions(_resolutions.Select(size => UiText.Format("UI_SETTINGS_RESOLUTION_VALUE", size.X, size.Y)),
            Array.IndexOf(_resolutions, current));
    }

    private void PopulateFrameRates(int current)
    {
        _limits = new SortedSet<int>(FpsLimits) { current }.ToArray();
        _fpsLimit.SetOptions(_limits.Select(FrameRateLabel), Array.IndexOf(_limits, current));
    }

    private static string FrameRateLabel(int limit) => limit == 0
        ? UiText.Label("UI_SETTINGS_UNCAPPED") : UiText.Format("UI_SETTINGS_FPS_VALUE", limit);

    private Window.ModeEnum CurrentMode()
    {
        var mode = GetWindow().Mode;
        return mode == Window.ModeEnum.Minimized ? Window.ModeEnum.Windowed : mode;
    }

    private Vector2I CurrentWindowedSize()
    {
        if (_nativeWindow != null) RememberWindowedSize();
        if (_windowedSize != Vector2I.Zero)
            return _windowedSize;
        return new Vector2I(ProjectWindowDimension("width"), ProjectWindowDimension("height"));
    }

    private void RememberWindowedSize()
    {
        if (_nativeWindow.Mode != Window.ModeEnum.Windowed) return;
        var size = _nativeWindow.Size;
        if (size.X > 0 && size.Y > 0) _windowedSize = size;
    }

    private static int ProjectWindowDimension(string dimension)
    {
        const string path = "display/window/size/";
        int value = (int)ProjectSettings.GetSetting(path + "window_" + dimension + "_override");
        return value > 0 ? value : (int)ProjectSettings.GetSetting(path + "viewport_" + dimension);
    }

    private Vector2I UsableClientSize()
    {
        var window = GetWindow();
        var frame = window.GetSizeWithDecorations() - window.Size;
        return DisplayServer.ScreenGetUsableRect(window.CurrentScreen).Size - frame;
    }

    private void ApplyWindow(Window.ModeEnum mode, Vector2I size)
    {
        var window = _nativeWindow;
        if (window.Mode != mode)
            window.Mode = mode;
        if (mode != Window.ModeEnum.Windowed)
        {
            _windowedSize = size;
            return;
        }
        if (window.Size != size) ResizeWindowedClient(window, size);
        RememberWindowedSize();
    }

    private void ResizeWindowedClient(Window window, Vector2I size)
    {
        window.Size = ConstrainWindowSize(size);
        var workArea = DisplayServer.ScreenGetUsableRect(window.CurrentScreen);
        var frameOffset = window.Position - window.GetPositionWithDecorations();
        var lastCorner = workArea.End - window.GetSizeWithDecorations();
        var position = window.GetPositionWithDecorations().Clamp(workArea.Position, lastCorner.Max(workArea.Position));
        if (position + frameOffset != window.Position)
            window.Position = position + frameOffset;
    }

    private readonly record struct DisplayOptions(Window.ModeEnum Mode, Vector2I WindowSize,
        DisplayServer.VSyncMode Vsync, int Fps);

    private Vector2I ConstrainWindowSize(Vector2I size) => size.Min(UsableClientSize()).Max(Vector2I.One);

    private DisplayOptions Read(ConfigFile state)
    {
        var currentSync = HasDisplay ? DisplayServer.WindowGetVsyncMode(GetWindow().GetWindowId()) : DisplayServer.VSyncMode.Disabled;
        return new((Window.ModeEnum)WindowMode.Read(state, (int)CurrentMode()),
            WindowSize.Read(state, CurrentWindowedSize()), NormalizeVsync((DisplayServer.VSyncMode)Vsync.Read(state, (int)currentSync)),
            FrameLimit.Read(state, Engine.MaxFps));
    }

    private DisplayServer.VSyncMode NormalizeVsync(DisplayServer.VSyncMode mode) =>
        _isD3D12 && mode == DisplayServer.VSyncMode.Adaptive ? DisplayServer.VSyncMode.Enabled : mode;

    private static int Integer(Variant value) => value.AsInt64() is >= 0 and <= int.MaxValue ? value.AsInt32() : -1;
}
