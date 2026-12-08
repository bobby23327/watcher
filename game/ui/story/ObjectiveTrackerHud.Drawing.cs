#nullable enable
using Godot;
using System;

internal sealed partial class ObjectiveTrackerHud
{
    private readonly record struct StrikeLine(Vector2 Start, float Width);

    private sealed partial class ObjectiveInkMarks : Control
    {
        private const float RailX = 1f, RailWidth = 2f, RailFinial = 4f;
        private const float PrimaryRadius = 3.8f, SubItemRadius = 2.65f;
        private const float StrikeWidth = 1.55f, SubItemStrikeWidth = 1.2f;
        private const float StrikeShadowWidth = 2.7f, StrikeShadowOffset = 0.65f;
        private static readonly Color SeaLight = InkThemePalette.Abyssal.AccentBright;
        private static readonly Color Parchment = new(0.95f, 0.84f, 0.58f, 1f);

        private struct InkRow
        {
            internal Vector2 Marker;
            internal int FirstLine, EndLine;
            internal float Length, Progress;
        }

        private readonly InkRow[] _rows = new InkRow[MaxSubItems + 1];
        private readonly Vector2[] _diamond = new Vector2[4];
        private readonly Vector2[] _diamondOutline = new Vector2[5];
        private readonly Color[] _diamondFill = new Color[1];
        private StrikeLine[] _lines = Array.Empty<StrikeLine>();
        private int _rowCount;
        private float _height, _warmth, _enterGlow;
        private bool _dirty;

        internal int NextLine { get; private set; }
        internal float LineStartY(int lineIndex) => _lines[lineIndex].Start.Y;

        internal void BeginLayout(StrikeLine[] lines)
        {
            _dirty |= _lines != lines;
            _lines = lines;
            NextLine = 0;
        }

        internal void ClearLayout()
        {
            _lines = Array.Empty<StrikeLine>();
            _rowCount = 0;
            for (int i = 0; i < _rows.Length; i++) _rows[i] = default;
            _dirty = true;
        }

        internal void AddLine(StrikeLine line)
        {
            _dirty |= _lines[NextLine] != line;
            _lines[NextLine++] = line;
        }

        internal void SetRow(int rowIndex, Vector2 marker, int firstLine, float length)
        {
            ref var row = ref _rows[rowIndex];
            _dirty |= row.Marker != marker || row.FirstLine != firstLine || row.EndLine != NextLine || row.Length != length;
            row.Marker = marker;
            row.FirstLine = firstLine;
            row.EndLine = NextLine;
            row.Length = length;
        }

        internal void FinishLayout(int rowCount, float height)
        {
            _dirty |= _height != height || _rowCount != rowCount;
            _height = height;
            _rowCount = rowCount;
        }

        internal void SetAccent(float enterGlow, float warmth)
        {
            _dirty |= _enterGlow != enterGlow || _warmth != warmth;
            _enterGlow = enterGlow;
            _warmth = warmth;
        }

        internal bool SetStrikeProgress(int index, float progress)
        {
            if (_rows[index].Progress == progress) return false;
            _rows[index].Progress = progress;
            _dirty = true;
            return true;
        }

        internal void FlushRedraw()
        {
            if (!_dirty || !IsVisibleInTree()) return;
            _dirty = false;
            QueueRedraw();
        }

        public override void _Draw()
        {
            if (_rowCount == 0) return;
            var accent = SeaLight.Lerp(Parchment, _warmth * 0.86f).Lerp(InkUiTheme.EnamelWhite, _enterGlow * 0.35f);
            DrawRail(accent);
            DrawDiamond(_rows[0].Marker, PrimaryRadius, accent with { A = 0.94f }, accent);
            DrawStrike(_rows[0], primary: true);
            for (int i = 1; i < _rowCount; i++)
            {
                ref var row = ref _rows[i];
                var rim = SeaLight.Lerp(Parchment, row.Progress) with { A = Mathf.Lerp(0.65f, 0.54f, row.Progress) };
                DrawDiamond(row.Marker, SubItemRadius, Parchment with { A = row.Progress * 0.56f }, rim);
                DrawStrike(row, primary: false);
            }
        }

        private void DrawRail(Color accent)
        {
            float alpha = 0.56f + _enterGlow * 0.28f + _warmth * 0.34f;
            var start = new Vector2(RailX, 1f);
            var end = new Vector2(RailX, _height - 1f);
            var upper = start + Vector2.Down * RailFinial;
            var lower = end - Vector2.Down * RailFinial;
            DrawLine(upper, lower, OutlineInk with { A = 0.53f }, RailWidth + 1f, antialiased: true);
            DrawLine(upper, lower, accent with { A = alpha }, RailWidth, antialiased: true);
            DrawLine(start, upper, accent with { A = alpha * 0.48f }, 1f, antialiased: true);
            DrawLine(lower, end, accent with { A = alpha * 0.48f }, 1f, antialiased: true);
        }

        private void DrawDiamond(Vector2 center, float radius, Color fill, Color rim)
        {
            _diamond[0] = center + Vector2.Up * radius;
            _diamond[1] = center + Vector2.Right * radius;
            _diamond[2] = center + Vector2.Down * radius;
            _diamond[3] = center + Vector2.Left * radius;
            if (fill.A > 0f)
            {
                _diamondFill[0] = fill;
                DrawPolygon(_diamond.AsSpan(), _diamondFill.AsSpan(), ReadOnlySpan<Vector2>.Empty, null);
            }
            _diamond.AsSpan().CopyTo(_diamondOutline);
            _diamondOutline[4] = _diamond[0];
            DrawPolyline(_diamondOutline.AsSpan(), rim, 0.9f, antialiased: true);
        }

        private void DrawStrike(in InkRow row, bool primary)
        {
            float remaining = row.Progress == 1f ? float.PositiveInfinity : row.Length * row.Progress;
            for (int i = row.FirstLine; i < row.EndLine && remaining > 0f; i++)
            {
                StrikeLine line = _lines[i];
                var end = line.Start + Vector2.Right * Mathf.Min(line.Width, remaining);
                var shadow = Vector2.Down * StrikeShadowOffset;
                DrawLine(line.Start + shadow, end + shadow, OutlineInk, StrikeShadowWidth, antialiased: true);
                DrawLine(line.Start, end, Parchment with { A = primary ? 0.96f : 0.72f },
                    primary ? StrikeWidth : SubItemStrikeWidth, antialiased: true);
                remaining -= line.Width;
            }
        }
    }
}
