using Godot;
using Watcher.Domain.Weather;

internal enum RainCellProfile { Shower = 1, Supercell }

internal readonly record struct RainFieldCell(int SourceId, RainCellProfile Profile, Vector2 Centre, float Peak,
    Vector2 Axis, Vector2 Tilt, Vector4 Forward, Vector4 Rear, Vector4 Hook)
{
    internal float RateAt(Vector3 point)
    {
        Vector2 offset = new Vector2(point.X, point.Z) - Centre;
        if (Profile == RainCellProfile.Shower)
            return RainFieldMath.Shower(offset.X, offset.Y, point.Y, Tilt.X, Tilt.Y, Peak);
        if (point.Y >= RainFieldMath.HpTop()) return 0f;
        var crossSection = CrossSection(offset, point.Y);
        float coverage = Mathf.Max(Lobe(crossSection, Forward), Mathf.Max(Lobe(crossSection, Rear), Lobe(crossSection, Hook)));
        return RainFieldMath.HpRate(point.Y, coverage, Peak);
    }

    internal bool CanReach(Vector3 point, float radius)
    {
        float top = Profile == RainCellProfile.Shower ? RainFieldMath.ShowerBase() : RainFieldMath.HpTop();
        if (Peak <= 0f || point.Y - radius >= top) return false;
        Vector2 offset = new Vector2(point.X, point.Z) - Centre;
        if (Profile == RainCellProfile.Shower)
        {
            float height = Mathf.Clamp(point.Y, 0f, top);
            Vector2 radial = offset - Tilt * (top - height);
            float columnReach = RainFieldMath.ShowerEdge() + radius * (1f + Tilt.Length());
            return radial.LengthSquared() <= columnReach * columnReach;
        }
        var q = CrossSection(offset, Mathf.Clamp(point.Y, 0f, top));
        float reach = radius * (1f + Tilt.Length() + HpTiltBias.Length());
        return LobeCanReach(q, Forward, reach) || LobeCanReach(q, Rear, reach) || LobeCanReach(q, Hook, reach);
    }

    private static readonly Vector2 HpTiltBias = new(0.55f, -0.16f);

    private Vector2 CrossSection(Vector2 offset, float height)
    {
        float drop = RainFieldMath.HpDrop(height);
        return new(RainFieldMath.HpAlong(offset.X, offset.Y, Axis.X, Axis.Y, Tilt.X, Tilt.Y, drop),
            RainFieldMath.HpCross(offset.X, offset.Y, Axis.X, Axis.Y, Tilt.X, Tilt.Y, drop));
    }

    private static float Lobe(Vector2 point, Vector4 lobe) =>
        RainFieldMath.HpLobe(point.X, point.Y, lobe.X, lobe.Y, lobe.Z, lobe.W);

    private static bool LobeCanReach(Vector2 point, Vector4 lobe, float reach) =>
        Mathf.Abs(point.X - lobe.X) <= lobe.Z + reach && Mathf.Abs(point.Y - lobe.Y) <= lobe.W + reach;
}
