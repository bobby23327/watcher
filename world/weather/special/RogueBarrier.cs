using Godot;
using System;

// Along-wave trailing edge, cross-wave silhouette and charted crest above local mean water.
internal readonly record struct RogueBarrier(Vector4 Section, Vector2 Heading)
{
    private const int SectionColumn = 12, HeadingColumn = 13;
    private const float ShadowRecovery = 42, EdgeMeters = 2, CrestBand = 1.2f, BlockedFraction = 0.92f;

    internal bool WriteTo(Span<Vector4> row)
    {
        var axis = new Vector4(Heading.X, Heading.Y, 0, 0);
        if (row[SectionColumn] == Section && row[HeadingColumn] == axis) return false;
        row[SectionColumn] = Section;
        row[HeadingColumn] = axis;
        return true;
    }

    internal static SeaWaveMotion Transmit(ReadOnlySpan<Vector4> row, Vector2 point, SeaWaveMotion wave)
    {
        Vector4 section = row[SectionColumn], axis = row[HeadingColumn];
        if (axis == Vector4.Zero) return wave;
        var heading = new Vector2(axis.X, axis.Y);
        float lee = heading.Dot(point) - section.X, side = heading.Cross(point);
        float edge = Mathf.Min(side - section.Y, section.Z - side);
        if (lee <= 0 || lee >= ShadowRecovery || edge <= -EdgeMeters) return wave;
        float shadow = BlockedFraction * Mathf.SmoothStep(0, EdgeMeters, lee)
            * (1 - Mathf.SmoothStep(0, ShadowRecovery, lee)) * Mathf.SmoothStep(-EdgeMeters, EdgeMeters, edge);
        float crest = Mathf.Clamp((wave.Offset.Y - section.W) / CrestBand, 0, 1);
        float transmission = 1 - shadow * (1 - crest * crest * (3 - 2 * crest));
        float rate = shadow * 6 * crest * (1 - crest) * wave.Velocity.Y / CrestBand;
        return new(1 + (wave.Gain - 1) * transmission, wave.GainRate * transmission + (wave.Gain - 1) * rate,
            wave.Offset * transmission, wave.Velocity * transmission + wave.Offset * rate);
    }
}
