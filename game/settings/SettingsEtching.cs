using Godot;
using System;

public partial class SettingsEtching : ColorRect
{
    private enum Mark { Slider = 5, Toggle = 6, Option = 7 }
    private const float ToggleWidth = 36f, ToggleHeight = 26f;
    private const float SegmentHeight = 6f;
    private const float ToggleWarmupSeconds = .15f, Response = 28f;
    private const float TrailLagSeconds = .045f;
    private static readonly Vector2 NoPointer = new(-1f, -1f);
    private static readonly StringName MarkParameter = "mark", SizeParameter = "size_pixels",
        PositionParameter = "position", ActiveParameter = "active", FocusParameter = "focus", SagParameter = "voltage_sag",
        CursorParameter = "cursor_uv", TrailParameter = "trail_position";

    private Control _source;
    private ShaderMaterial _etching;
    private Mark _mark;
    private Vector2 _displayed, _target, _velocity;
    private Vector2 _pointer = NoPointer;
    private float _warmupRemaining;
    private bool _motion;

    internal static SettingsEtching Attach(Control source, Shader shader, bool motion)
    {
        var mark = MarkFor(source);
        var host = mark == Mark.Option ? SegmentLayer((SettingsChoice)source) : (Node)source;
        if (host.GetNodeOrNull<SettingsEtching>("Etching") is { } existing)
        {
            existing._etching.Shader = shader;
            existing.SetMotion(motion);
            return existing;
        }
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter(MarkParameter, (int)mark);
        material.SetShaderParameter(ActiveParameter, mark == Mark.Option);
        var overlay = new SettingsEtching { Name = "Etching", Material = material, _etching = material, _mark = mark,
            _source = source, _motion = motion, MouseFilter = MouseFilterEnum.Ignore };
        host.AddChild(overlay);
        overlay.FitNativeMark();
        return overlay;
    }

    private static Mark MarkFor(Control source)
    {
        switch (source)
        {
            case HSlider: source.ThemeTypeVariation = "SeaInkEtchedSlider"; return Mark.Slider;
            case CheckButton: source.ThemeTypeVariation = "SeaInkEtchedToggle"; return Mark.Toggle;
            case SettingsChoice { UseStepper: false } choice: choice.UseEtchedSelection(); return Mark.Option;
            default: throw new ArgumentException("The etching needs a slider, toggle or segmented choice.", nameof(source));
        }
    }

    private static Node2D SegmentLayer(SettingsChoice choice)
    {
        if (choice.GetNodeOrNull<Node2D>("SelectionLayer") is { } existing) return existing;
        // A Node2D shares the control's transform and clipping without taking up a slot in the row.
        var layer = new Node2D { Name = "SelectionLayer" };
        choice.AddChild(layer);
        return layer;
    }

    public override void _Ready()
    {
        Resized += Measure;
        VisibilityChanged += StopWhenHidden;
        _source.FocusEntered += RefreshFocus;
        _source.FocusExited += RefreshFocus;
        _source.GuiInput += TrackPointer;
        _source.MouseExited += ClearPointer;
        if (_source is HSlider slider) slider.ValueChanged += MoveSlider;
        if (_source is CheckButton toggle) toggle.Toggled += WarmContact;
        if (_source is SettingsChoice choice)
        {
            choice.ValueChanged += MoveSegment;
            choice.SortChildren += FitSegment;
        }
        Refresh();
    }

    public override void _ExitTree()
    {
        _source.FocusEntered -= RefreshFocus;
        _source.FocusExited -= RefreshFocus;
        _source.GuiInput -= TrackPointer;
        _source.MouseExited -= ClearPointer;
        if (_source is HSlider slider) slider.ValueChanged -= MoveSlider;
        if (_source is CheckButton toggle) toggle.Toggled -= WarmContact;
        if (_source is SettingsChoice choice)
        {
            choice.ValueChanged -= MoveSegment;
            choice.SortChildren -= FitSegment;
        }
    }

    internal void SetMotion(bool enabled)
    {
        if (_motion == enabled) return;
        _motion = enabled;
        if (enabled) return;
        ClearPointer();
        FinishMotion();
    }

    internal void Refresh()
    {
        if (_source is HSlider slider) _target = new((float)slider.Ratio, 0);
        if (_source is CheckButton toggle) _etching.SetShaderParameter(ActiveParameter, toggle.ButtonPressed);
        if (_source is SettingsChoice) _target = SegmentTarget();
        FinishMotion();
        RefreshFocus();
        Measure();
    }

    internal void Measure()
    {
        var pixels = Size * GetGlobalTransformWithCanvas().Scale * GetWindow().GetFinalTransform().Scale;
        _etching.SetShaderParameter(SizeParameter, pixels.Max(Vector2.One));
    }

    private void FitNativeMark()
    {
        if (_mark == Mark.Option) return;
        bool toggle = _mark == Mark.Toggle;
        SetAnchorsAndOffsetsPreset(toggle ? LayoutPreset.CenterRight : LayoutPreset.FullRect);
        if (!toggle) return;
        OffsetLeft = -ToggleWidth;
        OffsetTop = -ToggleHeight * .5f;
        OffsetBottom = ToggleHeight * .5f;
    }

    private bool CanAnimate => _motion && IsVisibleInTree();

    private void RefreshFocus()
    {
        _etching.SetShaderParameter(FocusParameter, _source.HasFocus() ? 1f : 0f);
        PresentPointer();
    }

    private void TrackPointer(InputEvent input)
    {
        if (!_motion || input is not InputEventMouseMotion motion || Size.X <= 0f || Size.Y <= 0f) return;
        var local = GetGlobalTransform().AffineInverse() * (_source.GetGlobalTransform() * motion.Position);
        var uv = local / Size;
        _pointer = new Rect2(Vector2.Zero, Vector2.One).HasPoint(uv) ? uv : NoPointer;
        PresentPointer();
    }

    private void ClearPointer()
    {
        _pointer = NoPointer;
        PresentPointer();
    }

    private void PresentPointer()
    {
        var cursor = _pointer;
        if (cursor == NoPointer && _source.HasFocus())
            cursor = new(_mark == Mark.Slider ? Mathf.Clamp(_displayed.X, 0f, 1f) : .5f, .5f);
        _etching.SetShaderParameter(CursorParameter, cursor);
    }

    private void MoveSlider(double _) => MoveTo(new((float)((HSlider)_source).Ratio, 0));

    private void MoveSegment() => MoveTo(SegmentTarget());

    private Vector2 SegmentTarget()
    {
        var bounds = ((SettingsChoice)_source).SegmentBounds;
        return new Vector2(bounds.Position.X, bounds.Size.X) / Mathf.Max(1f, _source.Size.X);
    }

    private void FitSegment()
    {
        var target = SegmentTarget();
        if (target == _target) PresentPosition();
        else
        {
            _target = target;
            FinishMotion();
        }
    }

    private void MoveTo(Vector2 target)
    {
        if (_target == target) return;
        _target = target;
        if (CanAnimate) SetProcess(true);
        else FinishMotion();
    }

    private void WarmContact(bool pressed)
    {
        _etching.SetShaderParameter(ActiveParameter, pressed);
        _warmupRemaining = pressed && CanAnimate ? ToggleWarmupSeconds : 0f;
        PresentWarmth();
        SetProcess(_warmupRemaining > 0f);
    }

    private void PresentWarmth() => _etching.SetShaderParameter(SagParameter, _warmupRemaining / ToggleWarmupSeconds);

    private void StopWhenHidden()
    {
        if (IsVisibleInTree()) return;
        ClearPointer();
        FinishMotion();
    }

    private void FinishMotion()
    {
        _displayed = _target;
        _velocity = Vector2.Zero;
        _warmupRemaining = 0f;
        SetProcess(false);
        if (_mark == Mark.Toggle) PresentWarmth();
        else PresentPosition();
    }

    public override void _Process(double elapsed)
    {
        float dt = (float)elapsed;
        if (_mark == Mark.Toggle)
        {
            _warmupRemaining = Mathf.Max(0f, _warmupRemaining - dt);
            PresentWarmth();
            if (_warmupRemaining == 0f) SetProcess(false);
            return;
        }
        AdvanceSpring(dt);
    }

    private void AdvanceSpring(float dt)
    {
        // The closed-form critical response keeps the cursor continuous when input reverses.
        var error = _displayed - _target;
        var slope = _velocity + Response * error;
        float decay = Mathf.Exp(-Response * dt);
        _displayed = _target + (error + slope * dt) * decay;
        _velocity = (_velocity - Response * slope * dt) * decay;
        if (_displayed.DistanceSquaredTo(_target) < .0005f * .0005f && _velocity.LengthSquared() < .003f * .003f)
            FinishMotion();
        else PresentPosition();
    }

    private void PresentPosition()
    {
        if (_mark == Mark.Slider)
        {
            _etching.SetShaderParameter(PositionParameter, Mathf.Clamp(_displayed.X, 0f, 1f));
            _etching.SetShaderParameter(TrailParameter, Mathf.Clamp(_displayed.X - _velocity.X * TrailLagSeconds, 0f, 1f));
            if (_pointer == NoPointer && _source.HasFocus()) PresentPointer();
            return;
        }
        float fraction = Mathf.Clamp(_displayed.Y, 0f, 1f);
        float left = Mathf.Clamp(_displayed.X, 0f, 1f - fraction);
        Position = new(left * _source.Size.X, _source.Size.Y - SegmentHeight);
        Size = new(fraction * _source.Size.X, SegmentHeight);
    }
}
