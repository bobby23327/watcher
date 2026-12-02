using Godot;
using System;
using System.Globalization;

internal readonly record struct TelescopeMarks(Vector2 Center, float PixelsPerMil, float FieldRadius, float Raise,
    TelescopeFilter Filter, TelescopeTide? Tide, string RingControls);

// Etched graticule of the draw telescope: a milliradian cross and a tide staff, drawn in screen pixels.
public partial class TelescopeReticle : Control
{
    // One milliradian subtends 1 m at 1000 m; the eyepiece reads ranges and heights from it.
    internal const float MilTangent = .001f;
    private const int MinorMils = 5, MajorMils = 10, CrossMils = 100;
    private const int LabelSize = 13;
    private const float StaffStepMeters = .1f;
    private const int StepsPerLabel = 5, MaximumStaffSteps = 45;
    private static readonly Vector2[] CrossAxes = [Vector2.Left, Vector2.Right, Vector2.Down];
    private static readonly Color Etching = new(.06f, .07f, .06f, .82f), Rim = new(.86f, .84f, .74f, .30f);
    private static readonly Color Amber = new(.70f, .52f, .18f, .86f);
    private TelescopeMarks _marks;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    internal void Present(TelescopeMarks marks)
    {
        if (!float.IsFinite(marks.PixelsPerMil) || marks.PixelsPerMil <= 0)
            throw new ArgumentOutOfRangeException(nameof(marks), marks.PixelsPerMil, "The graticule needs a positive mil scale.");
        _marks = marks;
        Modulate = new Color(1, 1, 1, Mathf.SmoothStep(.55f, 1, marks.Raise));
        QueueRedraw();
    }

    public override void _Draw()
    {
        // Godot may draw the control before the first raise has measured the lens.
        if (_marks.PixelsPerMil <= 0) return;
        DrawCross();
        if (_marks.Tide is { } tide) DrawStaff(tide);
        var font = GetThemeDefaultFont();
        string glass = _marks.Filter == TelescopeFilter.Polarized ? ControlText.Local("偏振镜", "Polarized")
            : ControlText.Local("清镜", "Clear");
        string caption = _marks.RingControls.Length > 0 ? $"{glass}  ·  {_marks.RingControls}" : glass;
        var at = _marks.Center + new Vector2(-_marks.FieldRadius * .5f, _marks.FieldRadius * .82f);
        DrawString(font, at, caption, HorizontalAlignment.Center, _marks.FieldRadius, LabelSize, Etching);
    }

    private void DrawCross()
    {
        float reach = Mathf.Min(CrossMils * _marks.PixelsPerMil, _marks.FieldRadius * .92f);
        Etch(Vector2.Left * reach, Vector2.Left * 3);
        Etch(Vector2.Right * 3, Vector2.Right * reach);
        Etch(Vector2.Down * 3, Vector2.Down * reach);
        for (int mil = MinorMils; mil * _marks.PixelsPerMil <= reach; mil += MinorMils)
        {
            float offset = mil * _marks.PixelsPerMil, tick = mil % MajorMils == 0 ? 7 : 4;
            foreach (var axis in CrossAxes)
                Etch(axis * offset - axis.Orthogonal() * tick, axis * offset + axis.Orthogonal() * tick);
            if (mil % MajorMils == 0) Label(Vector2.Right * offset + new Vector2(-6, 18), (mil / MajorMils).ToString(CultureInfo.InvariantCulture));
        }
    }

    // Tide staff on the right of the field; the amber pointer marks the current level against mean sea level.
    private void DrawStaff(TelescopeTide tide)
    {
        float extent = Mathf.Max(tide.Excursion, Mathf.Abs(tide.Level));
        if (extent == 0f) return;
        double step = Math.Max(1d, Math.Ceiling(extent / (MaximumStaffSteps * (double)StaffStepMeters))) * StaffStepMeters;
        int steps = (int)Math.Ceiling(extent / step);
        float x = _marks.FieldRadius * .72f, half = _marks.FieldRadius * .55f;
        double perMeter = half / (steps * step);
        Etch(new Vector2(x, -half), new Vector2(x, half));
        for (int i = -steps; i <= steps; i++)
        {
            double meters = i * step;
            bool label = i % StepsPerLabel == 0;
            float y = (float)(-meters * perMeter), tick = label ? 10 : 5;
            Etch(new Vector2(x - tick, y), new Vector2(x, y));
            if (label) Label(new Vector2(x + 5, y + 4), meters.ToString("+0.0;-0.0;0", CultureInfo.InvariantCulture));
        }
        var tip = _marks.Center + new Vector2(x - 2, (float)(-tide.Level * perMeter));
        DrawColoredPolygon([tip, tip + new Vector2(-9, -4), tip + new Vector2(-9, 4)], Amber);
        Label(new Vector2(x - 6, -half - 8), "潮高");
    }

    private void Etch(Vector2 from, Vector2 to)
    {
        var c = _marks.Center;
        DrawLine(c + from + Vector2.Down, c + to + Vector2.Down, Rim, 1, true);
        DrawLine(c + from, c + to, Etching, 1, true);
    }

    private void Label(Vector2 at, string text) =>
        DrawString(GetThemeDefaultFont(), _marks.Center + at, text, fontSize: LabelSize - 2, modulate: Etching);
}
