using Godot;
using System;

[GlobalClass]
public partial class LiquidModalController : Control
{
    private const string Resources = "res://game/ui/liquid_modal/";
    private const float FeatherPadding = 48f;
    private const float GuardPixels = 18f;
    private const float WindDrift = 0.024f;

    private static readonly StringName Atlas = "ink_atlas";
    private static readonly StringName Origin = "u_origin_uv";
    private static readonly StringName Aspect = "u_panel_aspect";
    private static readonly StringName Radius = "u_active_radius";
    private static readonly StringName Motion = "reduce_motion";
    private static readonly StringName Retreat = "u_content_retreat";
    private static readonly StringName MapX = "u_panel_map_x";
    private static readonly StringName MapY = "u_panel_map_y";
    private static readonly StringName Dynamics = "u_dynamics";
    private static readonly StringName Wind = "u_wind_dir";
    private static readonly StringName Weather = "u_weather";
    private static readonly StringName ScreenHeight = "u_panel_screen_height";
    private static readonly StringName Cursor = "u_cursor_uv";
    private static readonly StringName Voltage = "u_voltage_sag";
    private static readonly StringName Rule = "u_rule_y";
    private static readonly StringName Integrity = "signal_integrity";
    private static readonly StringName SignalPhase = "u_signal_phase";
    private static readonly StringName Opacity = "u_ink_opacity";

    [Export] public Control Panel { get; set; }
    [Export] public CanvasItem[] TextLayers { get; set; } = Array.Empty<CanvasItem>();
    [Export] public LiquidModalChoice[] Choices { get; set; } = Array.Empty<LiquidModalChoice>();
    [Export] public Vector2 OriginUv { get; set; } = new(0.5f, 0.5f);
    [Export] public Vector2 WindDir { get; set; } = new(0.85f, -0.35f);
    [Export(PropertyHint.Range, "0,4,0.01")] public float WindSpeed { get; set; } = 0.4f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float VoltageSag { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float SignalIntegrity { get; set; } = 1f;
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float TimeScale { get; set; } = 1f;
    [Export(PropertyHint.Range, "0.18,0.82,0.01")] public float RuleY { get; set; } = 0.39f;
    [Export] public bool ReduceMotion { get; set; }
    [Export] public bool MeasureManagedAllocations { get; set; }

    public LiquidRevealState State => _state;
    public long LastProcessAllocatedBytes { get; private set; }

    private LiquidRevealState _state;
    private ShaderMaterial _ink, _brass, _text;
    private ColorRect _inkQuad, _brassQuad;
    private NodePath[,] _choicePaths;
    private Control _priorFocus;
    private Transform2D _panelTransform;
    private Vector2 _panelSize, _screenScale, _windPhase, _windBearing;
    private float _motion, _visualFlow, _signalPhase;
    private float _opacity = 1f;
    private bool _interactive;
    internal LiquidModalChoice PreferredChoice { get; set; }
    internal LiquidModalInteraction Interaction { get; set; }
    internal bool IsInteractive => _interactive;

    internal void SetInkOpacity(float opacity)
    {
        _opacity = opacity;
        _ink?.SetShaderParameter(Opacity, opacity);
    }

    public override void _Ready()
    {
        ValidateBindings();
        MouseFilter = MouseFilterEnum.Ignore;
        Panel.FocusMode = FocusModeEnum.None;
        ClipContents = Panel.ClipContents = false;
        CreateLayers();
        BindChoices();
        Sleep();
    }

    private void ValidateBindings()
    {
        if (Panel == null || !IsAncestorOf(Panel) || !Panel.Size.IsFinite() || Panel.Size.X <= 0f || Panel.Size.Y <= 0f)
            throw new InvalidOperationException("Liquid modal needs a sized Panel under the controller.");
        foreach (var choice in Choices)
            if (choice == null || !Panel.IsAncestorOf(choice))
                throw new InvalidOperationException("Liquid modal choices must belong to its panel.");
        foreach (var text in TextLayers)
            if (text is not (Label or RichTextLabel) || !Panel.IsAncestorOf(text))
                throw new InvalidOperationException("Liquid modal text layers must be Label or RichTextLabel descendants.");
    }

    private void CreateLayers()
    {
        var atlas = SeaInkAssets.Load<Texture2D>(Resources + "ui_ink_atlas.png");
        _ink = CreateMaterial("ui_liquid_ink");
        _brass = CreateMaterial("ui_etched_brass");
        _text = CreateMaterial("ui_ink_msdf_text");
        _ink.SetShaderParameter(Atlas, atlas);
        _ink.SetShaderParameter(Opacity, _opacity);
        _text.SetShaderParameter(Atlas, atlas);
        _inkQuad = AddSurface(_ink, 0);
        _brassQuad = AddSurface(_brass, 1);
        foreach (Control text in TextLayers)
        {
            text.Material = _text;
            text.MouseFilter = MouseFilterEnum.Ignore;
            text.FocusMode = FocusModeEnum.None;
        }
    }

    private static ShaderMaterial CreateMaterial(string fileName) =>
        new() { Shader = SeaInkAssets.Load<Shader>(Resources + fileName + ".gdshader") };

    private ColorRect AddSurface(ShaderMaterial material, int index)
    {
        var surface = SeaInkAssets.Surface(material);
        Panel.AddChild(surface);
        Panel.MoveChild(surface, index);
        return surface;
    }

    private void BindChoices()
    {
        _choicePaths = new NodePath[Choices.Length, Choices.Length];
        for (int from = 0; from < Choices.Length; from++)
        {
            Choices[from].Material = _text;
            for (int to = 0; to < Choices.Length; to++)
                _choicePaths[from, to] = Choices[from].GetPathTo(Choices[to]);
        }
        RefreshChoices();
    }

    public void Open() => Open(OriginUv);

    public void OpenAtViewportPoint(Vector2 point)
    {
        var local = Panel.GetGlobalTransformWithCanvas().AffineInverse() * point;
        Open((local / Panel.Size).Clamp(Vector2.Zero, Vector2.One));
    }

    public void Open(Vector2 originUv)
    {
        if (_ink == null) throw new InvalidOperationException("Open the liquid modal after it is ready.");
        if (!originUv.IsFinite() || originUv != originUv.Clamp(Vector2.Zero, Vector2.One))
            throw new ArgumentOutOfRangeException(nameof(originUv));
        if (_state.Phase == LiquidRevealPhase.Dormant)
        {
            SetShared(Origin, originUv);
            _motion = ReduceMotion ? 0f : 1f;
            _panelSize = Vector2.Zero;
        }
        if (_state.Phase is LiquidRevealPhase.Dormant or LiquidRevealPhase.Closing) CaptureFocus();
        _state.Open();
        SyncGeometry();
        SyncFrame();
        Show();
        SetProcess(true);
    }

    public void Close()
    {
        _state.Close();
        if (_interactive) SetInteraction(false);
        RestoreFocus();
    }

    internal void OpenStill(Vector2 originUv)
    {
        Open(originUv);
        Tick(LiquidRevealState.OpeningSeconds);
        foreach (var choice in Choices) choice.SetStillFeedback(true);
        SetProcess(false);
    }

    internal void Reset()
    {
        _state = default;
        if (_interactive) SetInteraction(false);
        RestoreFocus();
        Sleep();
    }

    internal void RefreshLayout()
    {
        if (!Visible) return;
        SyncGeometry();
        SyncFrame();
    }

    public void Toggle()
    {
        if (_state.Phase is LiquidRevealPhase.Open or LiquidRevealPhase.Opening) Close();
        else Open();
    }

    public override void _Process(double delta)
    {
        long start = MeasureManagedAllocations ? GC.GetAllocatedBytesForCurrentThread() : 0;
        Tick((float)delta);
        if (MeasureManagedAllocations) LastProcessAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - start;
    }

    private void Tick(float delta)
    {
        float seconds = delta * TimeScale;
        float priorFlow = _state.FlowAccum;
        _state.Advance(seconds);
        if (_state.Phase == LiquidRevealPhase.Dormant)
        {
            Sleep();
            return;
        }
        bool interactive = Interaction == LiquidModalInteraction.RevealedPanel
            ? _state.Phase == LiquidRevealPhase.Open : _state.IsInteractive;
        if (_interactive != interactive) SetInteraction(interactive);
        AdvanceEnvironment(seconds, priorFlow);
        SyncGeometry();
        SyncFrame();
        foreach (var choice in Choices) choice.AdvanceFeedback(seconds, _interactive, _motion);
    }

    private void AdvanceEnvironment(float seconds, float priorFlow)
    {
        _motion = Mathf.MoveToward(_motion, ReduceMotion ? 0f : 1f, seconds * 12f);
        _visualFlow += (_state.FlowAccum - priorFlow) * _motion;
        var bearing = _windBearing.MoveToward(WindDir.Normalized(), seconds * 4f * _motion);
        if (bearing != _windBearing)
        {
            _windBearing = bearing;
            _ink.SetShaderParameter(Wind, _windBearing);
        }
        _windPhase += bearing * (seconds * WindSpeed * WindDrift * _motion);
        _signalPhase = Mathf.PosMod(_signalPhase + seconds * 8f * _motion, Mathf.Tau);
    }

    private void SyncGeometry()
    {
        Vector2 size = Panel.Size;
        Transform2D transform = Panel.GetGlobalTransform();
        Vector2 screenScale = Panel.GetScreenTransform().Scale.Abs();
        if (size == _panelSize && transform == _panelTransform && screenScale == _screenScale) return;
        if (size.X <= 0f || size.Y <= 0f || screenScale.X <= 0f || screenScale.Y <= 0f)
            throw new InvalidOperationException("Liquid modal requires nonzero panel dimensions and canvas scale.");
        _panelSize = size;
        _panelTransform = transform;
        _screenScale = screenScale;
        var inverse = transform.AffineInverse();
        float aspect = size.X / size.Y * screenScale.X / screenScale.Y;
        SetShared(MapX, MapRow(inverse.X.X, inverse.Y.X, inverse.Origin.X, size.X, aspect));
        SetShared(MapY, MapRow(inverse.X.Y, inverse.Y.Y, inverse.Origin.Y, size.Y, 1f));
        SetShared(Aspect, aspect);
        _brass.SetShaderParameter(ScreenHeight, size.Y * screenScale.Y);
        PlaceSurfaces(size, screenScale);
    }

    private static Vector3 MapRow(float x, float y, float offset, float size, float axis) =>
        new(x * axis / size, y * axis / size, (offset / size - 0.5f) * axis);

    private void PlaceSurfaces(Vector2 size, Vector2 scale)
    {
        Vector2 padding = (new Vector2(FeatherPadding, FeatherPadding) / scale).Max(FeatherPadding);
        _inkQuad.Position = -padding;
        _inkQuad.Size = size + padding * 2f;
        _brassQuad.Position = Vector2.Zero;
        _brassQuad.Size = size;
    }

    private void SyncFrame()
    {
        SetShared(Radius, _state.Progress);
        SetShared(Motion, 1f - _motion);
        _ink.SetShaderParameter(Dynamics, new Vector4(_state.Velocity, _visualFlow, _state.WetTrail, _state.WetOpacity));
        _ink.SetShaderParameter(Weather, new Vector4(_windPhase.X, _windPhase.Y, _state.ImpactPulse, GuardPixels));
        _brass.SetShaderParameter(Retreat, _state.ContentRetreat);
        _brass.SetShaderParameter(Cursor, CursorUv());
        _brass.SetShaderParameter(Voltage, Mathf.Clamp(VoltageSag, 0f, 1f));
        _brass.SetShaderParameter(Rule, RuleY);
        _text.SetShaderParameter(Retreat, _state.ContentRetreat);
        _text.SetShaderParameter(Integrity, Mathf.Clamp(SignalIntegrity, 0f, 1f));
        _text.SetShaderParameter(SignalPhase, _signalPhase);
    }

    private Vector2 CursorUv()
    {
        if (!_interactive) return new Vector2(-2f, -2f);
        Vector2 pointer = Panel.GetLocalMousePosition() / _panelSize;
        if (pointer == pointer.Clamp(Vector2.Zero, Vector2.One)) return pointer;
        foreach (var choice in Choices)
            if (choice.HasFocus()) return (_panelTransform.AffineInverse() * choice.GetGlobalRect().GetCenter()) / _panelSize;
        return new Vector2(-2f, -2f);
    }

    private void SetShared(StringName parameter, Variant value)
    {
        _ink.SetShaderParameter(parameter, value);
        _brass.SetShaderParameter(parameter, value);
        _text.SetShaderParameter(parameter, value);
    }

    private void SetInteraction(bool enabled)
    {
        _interactive = enabled;
        RefreshChoices();
        Panel.MouseFilter = enabled ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
    }

    internal void RefreshChoices()
    {
        if (_interactive) BindFocusLoop();
        foreach (var choice in Choices)
        {
            bool enabled = _interactive && choice.CanSelect;
            if (!enabled && choice.HasFocus()) choice.ReleaseFocus();
            choice.Disabled = !enabled;
            choice.FocusMode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
        }
        var focus = GetViewport().GuiGetFocusOwner();
        if (_interactive && (focus == null || !IsAncestorOf(focus))) FocusFirstChoice();
    }

    private void FocusFirstChoice()
    {
        if (PreferredChoice?.CanSelect == true)
        {
            PreferredChoice.GrabFocus();
            return;
        }
        foreach (var choice in Choices)
        {
            if (!choice.CanSelect) continue;
            choice.GrabFocus();
            return;
        }
    }

    private void BindFocusLoop()
    {
        int first = -1, previous = -1;
        for (int index = 0; index < Choices.Length; index++)
        {
            if (!Choices[index].CanSelect) continue;
            if (first < 0) first = index;
            if (previous >= 0) LinkFocus(previous, index);
            previous = index;
        }
        if (previous >= 0) LinkFocus(previous, first);
    }

    private void LinkFocus(int from, int to)
    {
        var previous = Choices[from];
        var next = Choices[to];
        previous.FocusNext = previous.FocusNeighborRight = previous.FocusNeighborBottom = _choicePaths[from, to];
        next.FocusPrevious = next.FocusNeighborLeft = next.FocusNeighborTop = _choicePaths[to, from];
    }

    private void CaptureFocus()
    {
        _priorFocus = GetViewport().GuiGetFocusOwner();
        _priorFocus?.ReleaseFocus();
    }

    private void RestoreFocus()
    {
        var prior = _priorFocus;
        _priorFocus = null;
        if (IsInstanceValid(prior) && prior.IsVisibleInTree()) prior.GrabFocus();
    }

    private void Sleep()
    {
        Panel.MouseFilter = MouseFilterEnum.Ignore;
        foreach (var choice in Choices)
        {
            choice.SetStillFeedback(false);
            choice.ResetFeedback();
        }
        _windPhase = Vector2.Zero;
        _visualFlow = _signalPhase = 0f;
        Hide();
        SetProcess(false);
    }
}

internal enum LiquidModalInteraction { Wavefront, RevealedPanel }
