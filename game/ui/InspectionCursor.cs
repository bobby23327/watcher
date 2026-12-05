using Godot;
using System;

internal enum InspectionCursorState { Idle, Hover, Pressed, Busy }

internal readonly record struct InspectionCursorPresentation(
    Vector2 Position,
    InspectionCursorState State,
    float Progress = 0f);

internal partial class InspectionCursor : CanvasLayer
{
    private const int CursorLayer = 8;
    private const float SpringFrequency = 30f;
    private const float SpringDamping = 0.86f;
    private const float SpringDecay = SpringFrequency * SpringDamping;
    // By this time the spring's worst-case blend and velocity errors are below 0.001 and 0.01.
    private const float SpringSettleSeconds = 0.34f;
    private const float SweepSpeed = Mathf.Tau * 0.8f;
    private const float QuarterTurn = Mathf.Pi / 2f;
    private const float LockAngle = Mathf.Pi / 4f;
    private static readonly float SpringRate = SpringFrequency * Mathf.Sqrt(1f - SpringDamping * SpringDamping);
    private static readonly Color SeaCyan = InkThemePalette.Abyssal.AccentBright;
    private static readonly Color HelmLight = new(1f, 0.95f, 0.80f);
    private static readonly GlyphPose IdlePose = new(
        Radius: 13f, Angle: 0f, HalfArc: 31f * Mathf.Pi / 180f, DotRadius: 2.1f,
        Rim: new(0.84f, 0.69f, 0.46f), Glint: new(0.99f, 0.87f, 0.63f),
        Tick: new(0.93f, 0.77f, 0.52f), Dot: new(0.96f, 0.86f, 0.66f));
    private static readonly GlyphPose HoverPose = new(
        Radius: 10f, Angle: LockAngle, HalfArc: 21f * Mathf.Pi / 180f, DotRadius: 2.15f,
        Rim: new(0.97f, 0.85f, 0.61f), Glint: HelmLight, Tick: SeaCyan, Dot: HelmLight);
    private static readonly GlyphPose PressedPose = new(
        Radius: 7.5f, Angle: LockAngle, HalfArc: 24f * Mathf.Pi / 180f, DotRadius: 1.3f,
        Rim: new(0.96f, 0.75f, 0.46f), Glint: HelmLight, Tick: Colors.Transparent,
        Dot: Colors.White, Detent: 1f);
    private static readonly GlyphPose BusyPose = new(
        Radius: 11f, Angle: 0f, HalfArc: 26f * Mathf.Pi / 180f, DotRadius: 1.85f,
        Rim: new(0.78f, 0.48f, 0.23f), Glint: new(0.97f, 0.68f, 0.35f), Tick: Colors.Transparent,
        Dot: new(1f, 0.82f, 0.53f), Sweep: 1f);

    private CursorGlyph _glyph;
    private GlyphPose _from = IdlePose;
    private GlyphPose _target = IdlePose;
    private float _springTime = SpringSettleSeconds;
    private bool _animate = true;

    internal bool Showing => _glyph != null && Visible;
    internal Vector2 CursorPosition { get; private set; }
    internal InspectionCursorState CurrentState { get; private set; }
    internal float CurrentProgress { get; private set; }

    public override void _Ready()
    {
        _glyph = new CursorGlyph { MouseFilter = Control.MouseFilterEnum.Ignore };
        Layer = CursorLayer;
        Conceal();
        AddChild(_glyph);
    }

    internal void SetMotion(bool animate)
    {
        if (_animate == animate) return;
        _animate = animate;
        if (!Showing) return;
        if (!animate)
        {
            _glyph.SweepAngle = 0f;
            SnapPose();
            _glyph.QueueRedraw();
        }
        SetProcess(animate && CurrentState == InspectionCursorState.Busy);
    }

    internal void Present(in InspectionCursorPresentation presentation)
    {
        Validate(presentation);
        if (_glyph == null || !IsInsideTree())
            throw new InvalidOperationException("The inspection cursor must be in the scene tree before presenting.");

        var viewport = _glyph.GetViewportRect();
        var position = presentation.Position.Clamp(viewport.Position, viewport.End);
        if (position != CursorPosition) _glyph.Position = CursorPosition = position;

        bool appearing = !Showing;
        bool stateChanged = appearing || CurrentState != presentation.State;
        if (stateChanged) SetState(presentation.State, appearing);
        float progress = Mathf.Clamp(presentation.Progress, 0f, 1f);
        if (stateChanged || CurrentProgress != progress)
        {
            _glyph.Progress = CurrentProgress = progress;
            _glyph.QueueRedraw();
        }
        if (appearing) Show();
    }

    internal void Conceal()
    {
        Hide();
        SetProcess(false);
        CursorPosition = Vector2.Zero;
        CurrentState = InspectionCursorState.Idle;
        CurrentProgress = 0f;
        _target = IdlePose;
        if (_glyph == null) return;
        _glyph.Position = Vector2.Zero;
        _glyph.Progress = 0f;
        _glyph.SweepAngle = 0f;
        SnapPose();
    }

    public override void _Process(double delta)
    {
        if (!Showing)
        {
            SetProcess(false);
            return;
        }

        float elapsed = (float)delta;
        if (_springTime < SpringSettleSeconds) AdvanceSpring(elapsed);
        _glyph.SweepAngle = _glyph.Pose.Sweep > 0f
            ? Mathf.PosMod(_glyph.SweepAngle + elapsed * SweepSpeed, Mathf.Tau)
            : 0f;
        _glyph.QueueRedraw();
        if (_springTime >= SpringSettleSeconds && CurrentState != InspectionCursorState.Busy)
            SetProcess(false);
    }

    private static void Validate(in InspectionCursorPresentation presentation)
    {
        if (!presentation.Position.IsFinite())
            throw new ArgumentOutOfRangeException(nameof(presentation.Position), "Cursor position must be finite.");
        if (!Enum.IsDefined(presentation.State))
            throw new ArgumentOutOfRangeException(nameof(presentation.State), presentation.State, "Unknown cursor state.");
        if (!float.IsFinite(presentation.Progress))
            throw new ArgumentOutOfRangeException(nameof(presentation.Progress), "Cursor progress must be finite.");
    }

    private void SetState(InspectionCursorState state, bool appearing)
    {
        CurrentState = state;
        _target = state switch
        {
            InspectionCursorState.Idle => IdlePose,
            InspectionCursorState.Hover => HoverPose,
            InspectionCursorState.Pressed => PressedPose,
            InspectionCursorState.Busy => BusyPose,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown cursor state."),
        };
        if (appearing || !_animate)
            SnapPose();
        else
        {
            _from = _glyph.Pose;
            _springTime = 0f;
        }
        SetProcess(_animate && (_springTime < SpringSettleSeconds || state == InspectionCursorState.Busy));
    }

    private void SnapPose()
    {
        _from = _glyph.Pose = _target;
        _springTime = SpringSettleSeconds;
    }

    private void AdvanceSpring(float elapsed)
    {
        _springTime += elapsed;
        if (_springTime >= SpringSettleSeconds)
        {
            SnapPose();
            return;
        }

        var (sine, cosine) = MathF.SinCos(SpringRate * _springTime);
        float blend = 1f - MathF.Exp(-SpringDecay * _springTime) * (cosine + SpringDecay / SpringRate * sine);
        _glyph.Pose = GlyphPose.Blend(_from, _target, blend);
    }

    private readonly record struct GlyphPose(
        float Radius, float Angle, float HalfArc, float DotRadius,
        Color Rim, Color Glint, Color Tick, Color Dot, float Detent = 0f, float Sweep = 0f)
    {
        internal static GlyphPose Blend(in GlyphPose from, in GlyphPose to, float blend)
        {
            float tint = Mathf.Clamp(blend, 0f, 1f);
            return new GlyphPose(
                Mathf.Lerp(from.Radius, to.Radius, blend), Mathf.Lerp(from.Angle, to.Angle, blend),
                Mathf.Lerp(from.HalfArc, to.HalfArc, blend), Mathf.Lerp(from.DotRadius, to.DotRadius, blend),
                from.Rim.Lerp(to.Rim, tint), from.Glint.Lerp(to.Glint, tint), from.Tick.Lerp(to.Tick, tint),
                from.Dot.Lerp(to.Dot, tint), Mathf.Lerp(from.Detent, to.Detent, tint), Mathf.Lerp(from.Sweep, to.Sweep, tint));
        }
    }

    private sealed partial class CursorGlyph : Control
    {
        private const int Quadrants = 4, RimPoints = 12, RingPoints = 64;
        private const float RimWidth = 1.5f, TickWidth = 1.2f, OutlineWidth = 2.2f;
        private const float DotBorder = 1.05f, DetentRadiusRatio = 0.58f;
        private const float SweepInset = 3.1f, SweepHeadArc = 1.83f, SweepTailArc = 0.74f;
        private const float ProgressRadius = 18.5f, ProgressThreshold = 0.001f;
        private static readonly Color OutlineInk = new(0.02f, 0.055f, 0.085f, 0.90f);
        private static readonly Color SweepHeadInk = new(1f, 0.76f, 0.38f);
        private static readonly Color SweepTailInk = new(0.89f, 0.57f, 0.28f);

        internal GlyphPose Pose { get; set; }
        internal float Progress { get; set; }
        internal float SweepAngle { get; set; }

        public override void _Draw()
        {
            var pose = Pose;
            DrawCompass(pose);
            if (pose.Detent > 0f)
                DrawOutlinedArc(pose.Radius * DetentRadiusRatio, 0f, Mathf.Tau, RingPoints / 2,
                    HelmLight with { A = pose.Detent }, TickWidth);
            if (pose.Sweep > 0f) DrawSweep(pose.Radius - SweepInset, pose.Sweep);
            DrawCircle(Vector2.Zero, pose.DotRadius + DotBorder, OutlineInk, antialiased: true);
            DrawCircle(Vector2.Zero, pose.DotRadius, pose.Dot, antialiased: true);
            if (Progress > ProgressThreshold) DrawProgress();
        }

        private void DrawCompass(in GlyphPose pose)
        {
            for (int quadrant = 0; quadrant < Quadrants; quadrant++)
            {
                float center = pose.Angle + quadrant * QuarterTurn;
                float start = center - pose.HalfArc, end = center + pose.HalfArc;
                DrawOutlinedArc(pose.Radius, start, end, RimPoints, pose.Rim, RimWidth);
                DrawArc(Vector2.Zero, pose.Radius, start, start + pose.HalfArc * 0.72f,
                    RimPoints / 3, pose.Glint, RimWidth, antialiased: true);
                if (pose.Tick.A > 0f) DrawTick(center, pose.Radius, pose.Tick);
            }
        }

        private void DrawTick(float angle, float radius, Color ink)
        {
            var axis = Vector2.FromAngle(angle);
            var inner = axis * (radius * 0.56f);
            var outer = axis * (radius * 0.76f);
            DrawLine(inner, outer, OutlineFor(ink), TickWidth + OutlineWidth, antialiased: true);
            DrawLine(inner, outer, ink, TickWidth, antialiased: true);
        }

        private void DrawSweep(float radius, float opacity)
        {
            float head = SweepAngle - QuarterTurn, tail = head + Mathf.Pi;
            DrawOutlinedArc(radius, head, head + SweepHeadArc, RimPoints, SweepHeadInk with { A = opacity }, RimWidth);
            DrawOutlinedArc(radius, tail, tail + SweepTailArc, RimPoints / 2, SweepTailInk with { A = opacity }, TickWidth);
        }

        private void DrawProgress()
        {
            // Positive canvas angles advance clockwise from the twelve o'clock mark.
            int points = Mathf.CeilToInt(Progress * (RingPoints - 1)) + 1;
            DrawOutlinedArc(ProgressRadius, -QuarterTurn, -QuarterTurn + Progress * Mathf.Tau, points, SeaCyan, 2.1f);
        }

        private void DrawOutlinedArc(float radius, float start, float end, int points, Color ink, float width)
        {
            DrawArc(Vector2.Zero, radius, start, end, points, OutlineFor(ink), width + OutlineWidth, antialiased: true);
            DrawArc(Vector2.Zero, radius, start, end, points, ink, width, antialiased: true);
        }

        private static Color OutlineFor(Color ink) => OutlineInk with { A = OutlineInk.A * ink.A };
    }
}
