using Godot;
using System;
using System.Collections.Generic;

public partial class Main
{
    private enum DebugInteraction { Closed, Panel, Flight }
    private DebugInteraction _debugInteraction;
    private Control _debugMenuFocus;
    internal bool DebugToolsEnabled { get; set; } = true;
    internal RuntimeDebugConsole DebugConsole { get; private set; }
    internal DebugCamera DebugCamera { get; private set; }
    internal RuntimeDebugLog DebugLog { get; private set; }
    private bool CanUseDebugTools => DebugToolsEnabled && OS.IsDebugBuild();
    private bool CanAdjustWorld => _voyage?.IsPlacing != true;

    public override void _EnterTree()
    {
        if (!CanUseDebugTools) return;
        DebugLog = new RuntimeDebugLog();
        OS.AddLogger(DebugLog);
    }

    private void ReleaseDebugTools()
    {
        if (_debugInteraction == DebugInteraction.Flight) Input.MouseMode = Input.MouseModeEnum.Visible;
        _debugInteraction = DebugInteraction.Closed;
        if (IsInstanceValid(DebugConsole)) UnbindDebugConsole(DebugConsole);
        if (IsInstanceValid(DebugCamera)) DebugCamera.TreeExiting -= OnDebugCameraExiting;
        DebugConsole = null;
        DebugCamera = null;
        _debugMenuFocus = null;
        if (DebugLog == null) return;
        DebugLog.StopCapture();
        OS.RemoveLogger(DebugLog);
        DebugLog.Dispose();
        DebugLog = null;
    }

    private bool HandleDebugKey(Key key, InputEventKey keyboard)
    {
        switch (key)
        {
            case Key.K when keyboard is { CtrlPressed: true, AltPressed: false, MetaPressed: false }:
                OpenDebugConsole();
                if (_debugInteraction == DebugInteraction.Panel) DebugConsole.FocusSearch();
                return true;
            case Key.Quoteleft:
                if (_debugInteraction == DebugInteraction.Panel) CloseDebugConsole();
                else OpenDebugConsole();
                return true;
            case Key.Escape when _debugInteraction != DebugInteraction.Closed:
                if (DebugConsole?.TryDismissOverlay() != true) CloseDebugConsole();
                return true;
            case Key.F3:
                OpenDebugConsole(DebugRenderPanel.Id);
                DebugConsole?.RevealControl(DebugRenderPanel.PaintParametersTarget);
                return true;
            case Key.F2:
            case Key.F4:
                ToggleDebugRender(key);
                return true;
            default:
                return false;
        }
    }

    private void ToggleDebugRender(Key key)
    {
        if (!CanAdjustWorld)
        {
            DebugLog.RecordAction("航程正在恢复，稍后可调整渲染。", failed: true);
            return;
        }
        if (key == Key.F2)
        {
            SetValueStudy(!ValueStudy);
            DebugLog.RecordAction(ValueStudy ? "已开启灰阶" : "已关闭灰阶");
        }
        else
        {
            Paint.SetPaintEnabled(!Paint.PaintEnabled);
            DebugLog.RecordAction(Paint.PaintEnabled ? "已开启油画" : "已关闭油画");
        }
    }

    private void OpenDebugConsole(DebugPanelId? page = null)
    {
        if (!CanUseDebugTools || _confirmRecovery.Visible || _session is Session.Settings or Session.WindowUnfocused or Session.ReturningToBerth)
            return;
        EnsureDebugConsole();
        if (_debugInteraction == DebugInteraction.Closed)
        {
            _debugMenuFocus = _breakPanel.Visible ? GetViewport().GuiGetFocusOwner() : null;
            _voyage?.ClearPendingInteraction();
            Player.SetDebugInputCaptured(true);
            _breakPanel.Hide();
        }
        if (_debugInteraction == DebugInteraction.Flight) DebugCamera?.SetInputEnabled(false);
        _debugInteraction = DebugInteraction.Panel;
        if (_session == Session.PauseMenu) ApplyPatrolActivity();
        SyncWorldPause();
        ApplyMouseMode();
        DebugConsole.ShowPanel(page);
    }

    private void EnsureDebugConsole()
    {
        if (IsInstanceValid(DebugConsole)) return;
        const string viewpointsPath = global::DebugCamera.ViewpointsScene;
        var scene = GD.Load<PackedScene>(viewpointsPath)
            ?? throw new InvalidOperationException($"Cannot load debug viewpoints at {viewpointsPath}.");
        var points = scene.Instantiate<Node3D>();
        var console = new RuntimeDebugConsole { Name = "RuntimeDebugConsole" };
        try
        {
            console.AddChild(points);
            AddChild(console);
            BindConsolePanels(console, ObservationPoint.AttachAll(points, Station));
        }
        catch
        {
            console.Free();
            throw;
        }
        DebugConsole = console;
        BindDebugConsole(console);
    }

    private void BindConsolePanels(RuntimeDebugConsole console, IReadOnlyList<ObservationPoint> points)
    {
        var state = new DebugConsoleState(() => !CanAdjustWorld, DebugViewTitle, Station.Clock, Station.Ocean);
        var cameras = new DebugCameraPanel.Commands(RestorePlayerLens, StartDebugFlight, InspectViewpoint);
        console.Bind(state, DebugLog, actions =>
        [
            ..DebugEnvironmentPanels.Register(Station, actions),
            DebugRenderPanel.Register(this, actions),
            DebugCameraPanel.Register(points, ReadDebugStatus, cameras, actions),
            DebugDiagnosticsPanel.Register(DebugLog, ReadDebugStatus)
        ]);
    }

    private string DebugViewTitle() =>
        IsInstanceValid(DebugCamera) && DebugCamera.Current ? DebugCamera.ViewTitle : "玩家镜头";

    private void BindDebugConsole(RuntimeDebugConsole console)
    {
        console.CloseRequested += CloseDebugConsole;
        console.TreeExiting += OnDebugConsoleExiting;
    }

    private void UnbindDebugConsole(RuntimeDebugConsole console)
    {
        console.CloseRequested -= CloseDebugConsole;
        console.TreeExiting -= OnDebugConsoleExiting;
    }

    private void EnsureDebugCamera()
    {
        if (IsInstanceValid(DebugCamera)) return;
        var camera = new DebugCamera { Name = "DebugCamera" };
        try
        {
            Station.AddChild(camera);
            camera.Bind(this);
        }
        catch
        {
            camera.Free();
            throw;
        }
        DebugCamera = camera;
        camera.TreeExiting += OnDebugCameraExiting;
    }

    private void InspectViewpoint(ObservationPoint point)
    {
        if (_debugInteraction != DebugInteraction.Panel || !CanAdjustWorld) return;
        EnsureDebugCamera();
        DebugCamera.Inspect(point);
        DebugCamera.SetInputEnabled(true);
        DebugLog.RecordAction($"已切到机位 {point.Title}");
    }

    private void StartDebugFlight()
    {
        if (_debugInteraction != DebugInteraction.Panel || !CanAdjustWorld || _mouseCaptureSuspended) return;
        var source = GetViewport().GetCamera3D()
            ?? throw new InvalidOperationException("The debug camera needs an active view to start flying.");
        EnsureDebugCamera();
        DebugCamera.FlyFrom(source);
        _debugInteraction = DebugInteraction.Flight;
        DebugConsole.ShowFlightHint();
        ApplyMouseMode();
    }

    private void RestorePlayerLens()
    {
        if (IsInstanceValid(DebugCamera)) DebugCamera.SetInputEnabled(false);
        if (!IsInstanceValid(Player) || !Player.Lens.IsInsideTree() || Player.Lens.Current) return;
        if (GetViewport().GetCamera3D() is Camera3D previous) _submersion.CameraRelocated(previous);
        Player.Lens.MakeCurrent();
        _submersion.CameraRelocated(Player.Lens);
    }

    private void CloseDebugConsole()
    {
        if (_debugInteraction == DebugInteraction.Closed) return;
        _debugInteraction = DebugInteraction.Closed;
        DebugConsole?.HideConsole();
        RestorePlayerLens();
        _voyage?.ClearPendingInteraction();
        Player.SetDebugInputCaptured(false);
        _breakPanel.Visible = _session == Session.PauseMenu;
        if (_breakPanel.Visible) ApplyPatrolActivity();
        SyncWorldPause();
        if (_breakPanel.Visible) RestoreDebugMenuFocus();
        _debugMenuFocus = null;
        ApplyMouseMode();
    }

    private void RestoreDebugMenuFocus()
    {
        Control target = IsInstanceValid(_debugMenuFocus) && _debugMenuFocus.IsVisibleInTree()
            ? _debugMenuFocus : GetNode<Button>("%Resume");
        target.GrabFocus();
    }

    private void OnDebugConsoleExiting()
    {
        UnbindDebugConsole(DebugConsole);
        DebugConsole = null;
        if (_debugInteraction != DebugInteraction.Closed) Callable.From(RestoreAfterConsoleExit).CallDeferred();
    }

    private void RestoreAfterConsoleExit()
    {
        if (IsInsideTree() && DebugConsole == null) CloseDebugConsole();
    }

    private void OnDebugCameraExiting()
    {
        if (IsInstanceValid(_submersion)) _submersion.CameraRelocated(DebugCamera);
        DebugCamera.TreeExiting -= OnDebugCameraExiting;
        DebugCamera = null;
        if (_debugInteraction != DebugInteraction.Closed) Callable.From(RestoreAfterCameraExit).CallDeferred();
    }

    private void RestoreAfterCameraExit()
    {
        if (!IsInsideTree() || DebugCamera != null || _debugInteraction == DebugInteraction.Closed) return;
        RestorePlayerLens();
        if (_debugInteraction != DebugInteraction.Flight) return;
        _debugInteraction = DebugInteraction.Panel;
        DebugConsole?.ShowPanel();
        ApplyMouseMode();
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (_debugInteraction == DebugInteraction.Closed || _mouseCaptureSuspended ||
            !IsInstanceValid(DebugCamera) || !DebugCamera.Current) return;
        if (DebugCamera.HandleInput(input)) GetViewport().SetInputAsHandled();
    }

    private DebugPatrolStatus ReadDebugStatus()
    {
        var camera = GetViewport().GetCamera3D() ?? Player.Lens;
        var position = camera.GlobalPosition;
        string playerState = Player.Piloting ? "驾驶" : $"{Player.CurrentMedium} / {Player.CurrentMovement}";
        string seaState = $"{Station.Ocean.Preset} · 潮位 {Station.Ocean.Sea.TideLevel:0.00} m";
        if (_voyage == null) return new(position, "场景坐标", playerState, "未启用航程", seaState);
        var chartPosition = _voyage.ChartPosition(position);
        position = new Vector3((float)chartPosition.X, (float)chartPosition.Y, (float)chartPosition.Z);
        string voyageState = _voyage.IsPlacing ? "正在恢复航程" :
            $"船速 {_voyage.Boat.VelocityXZ.Length():0.0} m/s · {_voyage.Boat.Mooring}";
        return new(position, "海图坐标", playerState, voyageState, seaState);
    }
}
