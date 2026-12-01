using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public partial class DisplaySettingsPage : VBoxContainer, ISettingsPage
{
    public event Action Edited;

    private const string Section = "display";
    private const string WindowModeKey = "window_mode";
    private const string WindowSizeKey = "window_size";
    private const string VsyncKey = "vsync";
    private const string FpsLimitKey = "fps_limit";
    private static readonly Window.ModeEnum[] ModeOptions =
        [Window.ModeEnum.Windowed, Window.ModeEnum.Maximized, Window.ModeEnum.Fullscreen, Window.ModeEnum.ExclusiveFullscreen];
    private static readonly DisplayServer.VSyncMode[] SyncOptions =
        [DisplayServer.VSyncMode.Disabled, DisplayServer.VSyncMode.Enabled, DisplayServer.VSyncMode.Adaptive, DisplayServer.VSyncMode.Mailbox];

    private static readonly Vector2I[] WindowSizes =
    {
        new(960, 540), new(1280, 720), new(1280, 800), new(1366, 768), new(1440, 810),
        new(1440, 900), new(1600, 900), new(1920, 1080), new(1920, 1200),
        new(2560, 1440), new(2560, 1600), new(3440, 1440), new(3840, 2160)
    };
    private static readonly int[] FpsLimits = { 0, 30, 60, 75, 90, 120, 144, 165, 240 };

    private SettingsChoice _mode, _resolution, _vsync, _fpsLimit;
    private Label _windowHint;
    private Window _nativeWindow;
    private Vector2I _windowedSize;
    private Vector2I[] _resolutions;
    private int[] _limits;

    private bool HasDisplay => DisplayServer.GetName() != "headless";
    private bool HasNativeWindow => HasDisplay && !Engine.IsEmbeddedInEditor();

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
        _mode.ValueChanged += () => { UpdateWindowControls(); Edited?.Invoke(); };
        _resolution.ValueChanged += () => Edited?.Invoke();
        _vsync.ValueChanged += () => Edited?.Invoke();
        _fpsLimit.ValueChanged += () => Edited?.Invoke();
    }

    public void Capture(ConfigFile state)
    {
        CaptureWindow(state);
        if (HasDisplay)
            state.SetValue(Section, VsyncKey, (int)DisplayServer.WindowGetVsyncMode(GetWindow().GetWindowId()));
        state.SetValue(Section, FpsLimitKey, Engine.MaxFps);
    }

    private void CaptureWindow(ConfigFile state)
    {
        if (!HasNativeWindow) return;
        state.SetValue(Section, WindowModeKey, (int)CurrentMode());
        state.SetValue(Section, WindowSizeKey, CurrentWindowedSize());
    }

    internal void Persist(ConfigFile state)
    {
        Write(state);
        // The native window can change while another settings page has focus.
        CaptureWindow(state);
    }

    public void Edit(ConfigFile state)
    {
        var settings = Read(state);
        _mode.SetLocalizedOptions(Array.IndexOf(ModeOptions, settings.Mode), "UI_SETTINGS_WINDOWED",
            "UI_SETTINGS_MAXIMIZED", "UI_SETTINGS_BORDERLESS", "UI_SETTINGS_EXCLUSIVE");
        _vsync.SetLocalizedOptions(Array.IndexOf(SyncOptions, settings.Vsync),
            "UI_SETTINGS_OFF", "UI_SETTINGS_ON", "UI_SETTINGS_VSYNC_ADAPTIVE", "UI_SETTINGS_VSYNC_MAILBOX");
        _vsync.Disabled = !HasDisplay;
        PopulateResolutions(settings.WindowSize);
        PopulateFrameRates(settings.Fps);
        UpdateWindowControls();
    }

    public void Write(ConfigFile state)
    {
        if (HasNativeWindow)
        {
            state.SetValue(Section, WindowModeKey, (int)ModeOptions[_mode.SelectedIndex]);
            state.SetValue(Section, WindowSizeKey, _resolutions[_resolution.SelectedIndex]);
        }
        if (HasDisplay)
            state.SetValue(Section, VsyncKey, (int)SyncOptions[_vsync.SelectedIndex]);
        state.SetValue(Section, FpsLimitKey, _limits[_fpsLimit.SelectedIndex]);
    }

    public void Apply(ConfigFile state)
    {
        var settings = Read(state);
        if (HasDisplay && state.HasSectionKey(Section, VsyncKey))
        {
            int id = GetWindow().GetWindowId();
            if (DisplayServer.WindowGetVsyncMode(id) != settings.Vsync)
                DisplayServer.WindowSetVsyncMode(settings.Vsync, id);
        }
        if (Engine.MaxFps != settings.Fps)
            Engine.MaxFps = settings.Fps;
        if (HasNativeWindow &&
            (state.HasSectionKey(Section, WindowModeKey) || state.HasSectionKey(Section, WindowSizeKey)))
        {
            ApplyWindow(settings.Mode, settings.WindowSize);
        }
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
        window.Size = size.Min(UsableClientSize()).Max(Vector2I.One);
        var workArea = DisplayServer.ScreenGetUsableRect(window.CurrentScreen);
        var frameOffset = window.Position - window.GetPositionWithDecorations();
        var lastCorner = workArea.End - window.GetSizeWithDecorations();
        var position = window.GetPositionWithDecorations().Clamp(workArea.Position, lastCorner.Max(workArea.Position));
        if (position + frameOffset != window.Position)
            window.Position = position + frameOffset;
    }

    private readonly record struct DisplayOptions(Window.ModeEnum Mode, Vector2I WindowSize,
        DisplayServer.VSyncMode Vsync, int Fps);

    private DisplayOptions Read(ConfigFile state)
    {
        var mode = (Window.ModeEnum)ReadInteger(state, WindowModeKey, (int)CurrentMode());
        if (!Enum.IsDefined(mode) || mode == Window.ModeEnum.Minimized)
            throw new InvalidDataException($"Invalid display/{WindowModeKey}: {mode}.");
        Variant size = state.GetValue(Section, WindowSizeKey, CurrentWindowedSize());
        if (size.VariantType != Variant.Type.Vector2I || size.AsVector2I().X < 1 || size.AsVector2I().Y < 1)
            throw new InvalidDataException($"Invalid display/{WindowSizeKey}: {size}.");
        var currentSync = HasDisplay ? DisplayServer.WindowGetVsyncMode(GetWindow().GetWindowId()) : DisplayServer.VSyncMode.Disabled;
        var sync = (DisplayServer.VSyncMode)ReadInteger(state, VsyncKey, (int)currentSync);
        if (!Enum.IsDefined(sync))
            throw new InvalidDataException($"Invalid display/{VsyncKey}: {sync}.");
        return new(mode, size.AsVector2I(), sync, ReadInteger(state, FpsLimitKey, Engine.MaxFps));
    }

    private static int ReadInteger(ConfigFile state, string key, int fallback)
    {
        Variant value = state.GetValue(Section, key, fallback);
        if (value.VariantType != Variant.Type.Int || value.AsInt64() is < 0 or > int.MaxValue)
            throw new InvalidDataException($"Invalid display/{key}: {value}.");
        return value.AsInt32();
    }
}
