using Godot;
using System;
using System.Collections.Generic;
using System.IO;

public partial class DisplaySettingsPage : VBoxContainer, ISettingsPage
{
    public event Action Edited;

    private const string Section = "display";
    private const string WindowModeKey = "window_mode";
    private const string WindowSizeKey = "window_size";
    private const string VsyncKey = "vsync";
    private const string FpsLimitKey = "fps_limit";

    private static readonly Vector2I[] WindowSizes =
    {
        new(960, 540), new(1280, 720), new(1280, 800), new(1366, 768), new(1440, 810),
        new(1440, 900), new(1600, 900), new(1920, 1080), new(1920, 1200),
        new(2560, 1440), new(2560, 1600), new(3440, 1440), new(3840, 2160)
    };
    private static readonly int[] FpsLimits = { 0, 30, 60, 75, 90, 120, 144, 165, 240 };

    private OptionButton _mode;
    private OptionButton _resolution;
    private OptionButton _vsync;
    private OptionButton _fpsLimit;
    private Label _windowHint;
    private Vector2I _windowedSize;

    private bool HasDisplay => DisplayServer.GetName() != "headless";
    private bool HasNativeWindow => HasDisplay && !Engine.IsEmbeddedInEditor();

    public override void _Ready()
    {
        _mode = GetNode<OptionButton>("%Mode");
        _resolution = GetNode<OptionButton>("%Resolution");
        _vsync = GetNode<OptionButton>("%Vsync");
        _fpsLimit = GetNode<OptionButton>("%FpsLimit");
        _windowHint = GetNode<Label>("%WindowHint");
        _mode.AddItem("窗口", (int)Window.ModeEnum.Windowed);
        _mode.AddItem("最大化", (int)Window.ModeEnum.Maximized);
        _mode.AddItem("无边框全屏", (int)Window.ModeEnum.Fullscreen);
        _mode.AddItem("独占全屏", (int)Window.ModeEnum.ExclusiveFullscreen);
        _vsync.AddItem("关闭", (int)DisplayServer.VSyncMode.Disabled);
        _vsync.AddItem("开启", (int)DisplayServer.VSyncMode.Enabled);
        _vsync.AddItem("自适应", (int)DisplayServer.VSyncMode.Adaptive);
        _vsync.AddItem("邮箱模式", (int)DisplayServer.VSyncMode.Mailbox);
        _mode.ItemSelected += _ => { UpdateWindowControls(); Edited?.Invoke(); };
        _resolution.ItemSelected += _ => Edited?.Invoke();
        _vsync.ItemSelected += _ => Edited?.Invoke();
        _fpsLimit.ItemSelected += _ => Edited?.Invoke();
    }

    public void Capture(ConfigFile state)
    {
        if (HasNativeWindow)
        {
            state.SetValue(Section, WindowModeKey, (int)CurrentMode());
            state.SetValue(Section, WindowSizeKey, CurrentWindowedSize());
        }
        if (HasDisplay)
            state.SetValue(Section, VsyncKey, (int)DisplayServer.WindowGetVsyncMode(GetWindow().GetWindowId()));
        state.SetValue(Section, FpsLimitKey, Engine.MaxFps);
    }

    public void Edit(ConfigFile state)
    {
        var settings = Read(state);
        _mode.Select(_mode.GetItemIndex((int)settings.Mode));
        _vsync.Select(_vsync.GetItemIndex((int)settings.Vsync));
        _vsync.Disabled = !HasDisplay;
        PopulateResolutions(settings.WindowSize);
        PopulateFrameRates(settings.Fps);
        UpdateWindowControls();
    }

    public void Write(ConfigFile state)
    {
        if (HasNativeWindow)
        {
            state.SetValue(Section, WindowModeKey, _mode.GetSelectedId());
            state.SetValue(Section, WindowSizeKey, _resolution.GetSelectedMetadata());
        }
        if (HasDisplay)
            state.SetValue(Section, VsyncKey, _vsync.GetSelectedId());
        state.SetValue(Section, FpsLimitKey, _fpsLimit.GetSelectedId());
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
        bool windowed = _mode.GetSelectedId() == (int)Window.ModeEnum.Windowed;
        _mode.Disabled = !HasNativeWindow;
        _resolution.Disabled = !HasNativeWindow || !windowed;
        _windowHint.Text = HasNativeWindow
            ? (windowed ? "" : "最大化和全屏时，分辨率跟随显示器。")
            : (HasDisplay ? "编辑器嵌入模式由编辑器控制窗口。独立运行游戏可调整尺寸和全屏。"
                : "无头运行时没有可调整的显示窗口。");
        _windowHint.Visible = _windowHint.Text.Length > 0;
    }

    private void PopulateResolutions(Vector2I current)
    {
        var available = HasNativeWindow ? UsableClientSize() : current;
        var sizes = new SortedSet<Vector2I>(Comparer<Vector2I>.Create((a, b) =>
            a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y))) { current };
        foreach (var size in WindowSizes)
            if (size.X <= available.X && size.Y <= available.Y)
                sizes.Add(size);
        _resolution.Clear();
        foreach (var size in sizes)
        {
            _resolution.AddItem($"{size.X} × {size.Y}");
            int index = _resolution.ItemCount - 1;
            _resolution.SetItemMetadata(index, size);
            if (size == current)
                _resolution.Select(index);
        }
    }

    private void PopulateFrameRates(int current)
    {
        var limits = new SortedSet<int>(FpsLimits) { current };
        _fpsLimit.Clear();
        foreach (int limit in limits)
            _fpsLimit.AddItem(limit == 0 ? "不限" : $"{limit} FPS", limit);
        _fpsLimit.Select(_fpsLimit.GetItemIndex(current));
    }

    private Window.ModeEnum CurrentMode()
    {
        var mode = GetWindow().Mode;
        return mode == Window.ModeEnum.Minimized ? Window.ModeEnum.Windowed : mode;
    }

    private Vector2I CurrentWindowedSize()
    {
        var window = GetWindow();
        if (HasNativeWindow && window.Mode == Window.ModeEnum.Windowed)
            return window.Size;
        if (_windowedSize != Vector2I.Zero)
            return _windowedSize;
        return new Vector2I(ProjectWindowDimension("width"), ProjectWindowDimension("height"));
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
        var window = GetWindow();
        _windowedSize = size;
        if (window.Mode != mode)
            window.Mode = mode;
        if (mode != Window.ModeEnum.Windowed || window.Size == size)
            return;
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
