using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class Main
{
    private const float IslandArrivalHeight = 24f;
    private bool _debugPanelOpen;
    private bool _debugCameraActive;
    private Control _debugMenuFocus;
    private IReadOnlyList<ObservationPoint> _debugViewpoints;
    private DebugCameraShortcuts _debugShortcuts;
    internal bool DebugToolsEnabled { get; set; } = true;
    internal string DebugCameraShortcutsPath { get; set; } = DebugCameraShortcuts.DefaultPath;
    internal RuntimeDebugConsole DebugConsole { get; private set; }
    internal DebugCamera DebugCamera { get; private set; }
    internal RuntimeDebugLog DebugLog { get; private set; }
    internal DebugLocationRegistry DebugLocations { get; private set; }
    private bool CanUseDebugTools => DebugToolsEnabled && OS.IsDebugBuild();
    private bool CanAdjustWorld => _voyage?.IsPlacing != true;
    private bool CanOpenDebugTools => CanUseDebugTools && !_confirmRecovery.Visible &&
        _session is Session.Patrol or Session.PauseMenu;
    private bool CanSelectDebugView => CanOpenDebugTools && CanAdjustWorld && !_mouseCaptureSuspended;
    private bool HasDebugControl => _debugPanelOpen || _debugCameraActive || DebugFlightActive;
    private bool DebugFlightActive => IsInstanceValid(Player) && Player.IsDebugFlying;
    private DebugCameraShortcuts CameraShortcuts => _debugShortcuts ??= new(DebugCameraShortcutsPath);

    private void BeginDebugTools()
    {
        if (!CanUseDebugTools) return;
        DebugLocations = new();
        DebugLog = new RuntimeDebugLog();
        OS.AddLogger(DebugLog);
    }

    private void ReleaseDebugTools()
    {
        if (HasDebugControl) Input.MouseMode = Input.MouseModeEnum.Visible;
        _debugPanelOpen = false;
        _debugCameraActive = false;
        if (IsInstanceValid(DebugConsole)) UnbindDebugConsole(DebugConsole);
        if (IsInstanceValid(DebugCamera)) DebugCamera.TreeExiting -= OnDebugCameraExiting;
        DebugConsole = null;
        DebugCamera = null;
        DebugLocations = null;
        _debugViewpoints = null;
        _debugMenuFocus = null;
        if (DebugLog == null) return;
        DebugLog.StopCapture();
        OS.RemoveLogger(DebugLog);
        DebugLog.Dispose();
        DebugLog = null;
    }

    private bool HandleDebugKey(Key key, InputEventKey keyboard)
    {
        if (DebugCameraShortcut.IsFunctionKey(key)) return HandleDebugFunctionKey(key, keyboard);
        switch (key)
        {
            case Key.K when keyboard is { CtrlPressed: true, AltPressed: false, MetaPressed: false }:
                OpenDebugConsole();
                if (_debugPanelOpen) DebugConsole.FocusSearch();
                return true;
            case Key.Quoteleft:
                if (_debugPanelOpen) CloseDebugConsole();
                else OpenDebugConsole();
                return true;
            case Key.Escape when HasDebugControl:
                DismissDebugControl();
                return true;
            default:
                return false;
        }
    }

    private bool HandleDebugFunctionKey(Key key, InputEventKey keyboard)
    {
        if (keyboard == null) return false;
        if (keyboard is not { AltPressed: false, MetaPressed: false, ShiftPressed: false, CtrlPressed: false })
            return DebugCameraShortcut.TryRead(key, keyboard, out var shortcut) && RecallDebugView(shortcut);
        switch (key)
        {
            case Key.F6:
                if (DebugFlightActive) ReturnToPlayerView();
                else StartDebugFlight();
                return true;
            case Key.F3:
                OpenDebugConsole(DebugRenderPanel.Id);
                if (_debugPanelOpen) DebugConsole.RevealControl(DebugRenderPanel.PaintParametersTarget);
                return true;
            case Key.F2:
            case Key.F4:
                ToggleDebugRender(key);
                return true;
            default:
                return false;
        }
    }

    private void DismissDebugControl()
    {
        if (!_debugPanelOpen) ReturnToPlayerView();
        else if (DebugConsole?.TryDismissOverlay() != true) CloseDebugConsole();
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
        if (!CanOpenDebugTools) return;
        EnsureDebugConsole();
        BeginDebugControl();
        _debugPanelOpen = true;
        SyncDebugInput();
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
            var viewpoints = ObservationPoint.AttachAll(points, Station, defer: true);
            BindConsolePanels(console, viewpoints);
            _debugViewpoints = viewpoints;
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
        var cameras = new DebugCameraPanel.Commands(ReturnToPlayerView, StartDebugFlight, InspectViewpoint,
            TeleportToDebugLocation, () => DebugFlightActive);
        console.Bind(state, DebugLog, actions =>
        [
            ..DebugEnvironmentPanels.Register(Station, actions),
            DebugRenderPanel.Register(this, actions),
            DebugCameraPanel.Register(points, DebugLocations, ReadDebugStatus, cameras, actions),
            DebugCameraShortcutsPanel.Register(points, () => CameraShortcuts, CaptureDebugView, actions),
            DebugDiagnosticsPanel.Register(DebugLog, ReadDebugStatus)
        ]);
    }

    private string DebugViewTitle()
    {
        if (DebugFlightActive) return _debugPanelOpen ? "飞行已暂停 · 收起继续" : "自由飞行";
        return IsInstanceValid(DebugCamera) && DebugCamera.Current ? DebugCamera.ViewTitle : "玩家镜头";
    }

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
        if (!CanSelectDebugView) return;
        if (!point.AttachWhenAvailable(Station))
        {
            DebugLog.RecordAction($"正在加载机位 {point.Title}，待区域就绪后可切换。");
            return;
        }
        EnsureDebugCamera();
        BeginDebugControl();
        if (DebugFlightActive) Player.EndDebugFlight();
        DebugCamera.Inspect(point);
        SelectDebugCamera();
        DebugLog.RecordAction($"已切到机位 {point.Title}");
    }

    private void StartDebugFlight()
    {
        if (!CanSelectDebugView) return;
        EnsureDebugConsole();
        if (!DebugFlightActive)
        {
            var source = RequireCurrentLens();
            EnterDebugFlight(source, source.GetCameraTransform());
        }
        _debugPanelOpen = false;
        FinishDebugTransition();
    }

    private void EnterDebugFlight(Camera3D source, Transform3D view)
    {
        if (source != Player.Lens) _submersion.CameraRelocated(source);
        BeginDebugControl();
        Player.BeginDebugFlight(source, view);
        _submersion.CameraRelocated(Player.Lens);
        _debugCameraActive = false;
    }

    private void RegisterChartDebugLocations()
    {
        if (DebugLocations == null) return;
        foreach (var island in _voyage.Chart.Coasts)
            DebugLocations.Register(new($"island:{island.Id}", island.IslandName, () => IslandArrivalView(island)));
    }

    private Transform3D IslandArrivalView(VoyageCoastDefinition island)
    {
        var landing = island.Landing;
        var facing = new Vector3(island.Center.X - landing.X, 0f, island.Center.Y - landing.Z);
        var aim = facing.IsZeroApprox() ? Basis.FromEuler(new(0f, island.Heading, 0f)) : Basis.LookingAt(facing);
        return new(aim, _voyage.LocalPosition(landing) + Vector3.Up * IslandArrivalHeight);
    }

    private void TeleportToDebugLocation(string id)
    {
        if (!CanSelectDebugView) return;
        if (!DebugLocations.TryGet(id, out var location))
        {
            DebugLog.RecordAction($"传送地点已卸载：{id}", failed: true);
            return;
        }
        var view = location.ResolveView();
        if (!view.IsFinite()) throw new InvalidOperationException($"Debug location '{id}' has an invalid transform.");
        if (DebugFlightActive)
        {
            Player.RelocateDebugFlight(view);
            _submersion.CameraRelocated(Player.Lens);
        }
        else EnterDebugFlight(RequireCurrentLens(), view);
        _debugPanelOpen = false;
        FinishDebugTransition();
        DebugLog.RecordAction($"已传送到 {location.Title}");
    }

    private bool RecallDebugView(DebugCameraShortcut shortcut)
    {
        if (!CanSelectDebugView || CameraShortcuts.Get(shortcut) is not { } target) return false;
        EnsureDebugConsole();
        switch (target)
        {
            case DebugCameraShortcuts.Preset preset:
                var point = _debugViewpoints.FirstOrDefault(viewpoint => viewpoint.Name.ToString() == preset.Id);
                if (point != null) InspectViewpoint(point);
                else DebugLog.RecordAction($"{shortcut.Label} 绑定的机位已移除：{preset.Id}", failed: true);
                return true;
            case DebugCameraShortcuts.Saved saved:
                EnsureDebugCamera();
                BeginDebugControl();
                if (DebugFlightActive) Player.EndDebugFlight();
                DebugCamera.InspectSaved(saved.Pose, $"{shortcut.Label} 自定义视角");
                SelectDebugCamera();
                DebugLog.RecordAction($"已切到 {shortcut.Label} 自定义视角");
                return true;
            default:
                throw new InvalidOperationException($"Unknown debug camera target for {shortcut.Label}.");
        }
    }

    private Camera3D RequireCurrentLens() => GetViewport().GetCamera3D()
        ?? throw new InvalidOperationException("The debug camera tools need an active view.");

    private DebugCameraPose CaptureDebugView() => DebugCameraPose.Capture(RequireCurrentLens(), Station);

    private void SelectDebugCamera()
    {
        _debugCameraActive = true;
        FinishDebugTransition();
    }

    private void PresentDebugConsole()
    {
        if (!IsInstanceValid(DebugConsole)) return;
        if (_debugPanelOpen) DebugConsole.ShowPanel();
        else if (DebugFlightActive) DebugConsole.ShowFlightHint();
        else DebugConsole.HideConsole();
    }

    private void SyncDebugInput()
    {
        if (IsInstanceValid(DebugCamera))
            DebugCamera.SetInputEnabled(_debugCameraActive && !_mouseCaptureSuspended);
        Player.SetDebugFlightInput(DebugFlightActive && !_mouseCaptureSuspended && !_debugPanelOpen);
        if (_session == Session.PauseMenu) ApplyPatrolActivity();
        SyncWorldPause();
        ApplyMouseMode();
    }

    private void BeginDebugControl()
    {
        if (HasDebugControl) return;
        _debugMenuFocus = _breakPanel.Visible ? GetViewport().GuiGetFocusOwner() : null;
        _voyage?.ClearPendingInteraction();
        Player.SetDebugInputCaptured(true);
        _breakPanel.Hide();
    }

    private void ReturnToPlayerView()
    {
        if (!_debugCameraActive && !DebugFlightActive) return;
        if (DebugFlightActive)
        {
            Player.EndDebugFlight();
            _submersion.CameraRelocated(Player.Lens);
        }
        _debugCameraActive = false;
        RestorePlayerLens();
        FinishDebugTransition();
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
        if (!_debugPanelOpen) return;
        _debugPanelOpen = false;
        FinishDebugTransition();
    }

    private void FinishDebugTransition()
    {
        PresentDebugConsole();
        if (HasDebugControl) SyncDebugInput();
        else EndDebugControl();
    }

    private void EndDebugControl()
    {
        _voyage?.ClearPendingInteraction();
        Player.SetDebugInputCaptured(false);
        _breakPanel.Visible = _session == Session.PauseMenu;
        SyncDebugInput();
        if (_breakPanel.Visible) RestoreDebugMenuFocus();
        _debugMenuFocus = null;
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
        _debugViewpoints = null;
        if (HasDebugControl) Callable.From(RestoreAfterConsoleExit).CallDeferred();
    }

    private void RestoreAfterConsoleExit()
    {
        if (!IsInsideTree() || DebugConsole != null || !HasDebugControl) return;
        _debugPanelOpen = false;
        if (_debugCameraActive || DebugFlightActive) ReturnToPlayerView();
        else EndDebugControl();
    }

    private void OnDebugCameraExiting()
    {
        if (IsInstanceValid(_submersion)) _submersion.CameraRelocated(DebugCamera);
        DebugCamera.TreeExiting -= OnDebugCameraExiting;
        DebugCamera = null;
        if (_debugCameraActive) Callable.From(RestoreAfterCameraExit).CallDeferred();
    }

    private void RestoreAfterCameraExit()
    {
        if (IsInsideTree() && DebugCamera == null && _debugCameraActive) ReturnToPlayerView();
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (_mouseCaptureSuspended) return;
        bool handled = DebugFlightActive ? Player.HandleDebugFlightInput(input) :
            _debugCameraActive && IsInstanceValid(DebugCamera) && DebugCamera.HandleInput(input);
        if (handled) GetViewport().SetInputAsHandled();
    }

    private DebugPatrolStatus ReadDebugStatus()
    {
        var camera = GetViewport().GetCamera3D() ?? Player.Lens;
        var position = camera.GlobalPosition;
        string playerState = DebugFlightActive ? "自由飞行" :
            Player.Piloting ? "驾驶" : $"{Player.CurrentMedium} / {Player.CurrentMovement}";
        string seaState = $"{Station.Ocean.Preset} · 潮位 {Station.Ocean.Sea.TideLevel:0.00} m";
        if (_voyage == null) return new(position, "场景坐标", playerState, "未启用航程", seaState);
        var chartPosition = _voyage.ChartPosition(position);
        position = new Vector3((float)chartPosition.X, (float)chartPosition.Y, (float)chartPosition.Z);
        string voyageState = _voyage.IsPlacing ? "正在恢复航程" :
            $"船速 {_voyage.Boat.VelocityXZ.Length():0.0} m/s · {_voyage.Boat.Mooring}";
        return new(position, "海图坐标", playerState, voyageState, seaState);
    }
}
