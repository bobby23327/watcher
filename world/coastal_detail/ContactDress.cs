using Godot;
using System;
using System.Collections.Generic;

internal sealed class ContactDress
{
    private const float SampleSpan = 0.24f, GroundProbe = 0.047f, SeatingGap = 0.17f;
    private const float SkinOffset = 0.0025f, MaxToeDrop = 0.19f;
    private readonly Func<Vector3, float> _ground;
    private readonly CoastGround _ownCap;
    private readonly DetailOutput _out;
    private readonly Random _random;
    private readonly bool _footing;
    private readonly Predicate<Vector3> _reserved;
    private const float ContactCell = 0.33f;
    private readonly Dictionary<Vector2I, List<(Vector3 Point, Vector3 Outward)>> _seats = new();
    private readonly record struct Foot(Vector3 Heel, Vector3 Ridge, Vector3 Toe, float Moss, float Salt);

    public ContactDress(Func<Vector3, float> ground, CoastGround own, DetailOutput output, Random random, CoastRole role,
        Predicate<Vector3> reserved)
    {
        _ground = ground; _ownCap = own; _out = output; _random = random; _footing = role == CoastRole.Foundation;
        _reserved = reserved;
    }

    public void Build(List<DetailFace> faces)
    {
        foreach (var face in faces) Wall(face);
        foreach (var face in faces)
        {
            var n = face.Normal;
            if (Mathf.Abs(n.Y) > 0.46f || n.IsZeroApprox()) continue;
            var outward = new Vector3(n.X, 0, n.Z).Normalized();
            if (HasContact(face.Centre, outward)) Stain(face, outward);
        }
    }

    private static Vector2I Cell(Vector3 p) => new(Mathf.FloorToInt(p.X / ContactCell), Mathf.FloorToInt(p.Z / ContactCell));

    private bool HasContact(Vector3 point, Vector3 outward)
    {
        var cell = Cell(point);
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!_seats.TryGetValue(cell + new Vector2I(dx, dz), out var seats)) continue;
                foreach (var s in seats)
                {
                    var delta = s.Point - point;
                    if (s.Outward.Dot(outward) > 0.6f && delta.X * delta.X + delta.Z * delta.Z < ContactCell * ContactCell) return true;
                }
            }
        return false;
    }

    private void Wall(DetailFace face)
    {
        var n = face.Normal;
        if (Mathf.Abs(n.Y) > 0.46f || n.IsZeroApprox()) return;
        var outward = new Vector3(n.X, 0, n.Z).Normalized();
        var tangent = Vector3.Up.Cross(outward);
        float a = face.A.Dot(tangent), b = face.B.Dot(tangent), c = face.C.Dot(tangent);
        float lo = Mathf.Min(a, Mathf.Min(b, c)), hi = Mathf.Max(a, Mathf.Max(b, c));
        if (hi - lo < 0.008f) return;
        int count = Mathf.CeilToInt((hi - lo) / SampleSpan);
        float start = Mathf.Lerp(lo, hi, 0.0001f);
        for (int i = 1; i <= count; i++)
        {
            float end = Mathf.Lerp(lo, hi, Mathf.Min((float)i / count, 0.9999f));
            SpanAt(face, tangent, outward, start, end);
            start = end;
        }
    }

    private void SpanAt(DetailFace face, Vector3 tangent, Vector3 outward, float a, float b)
    {
        Foot? At(float distance) => Sample(face, tangent, outward, distance);
        var left = At(a); var right = At(b);
        if (left.HasValue && right.HasValue) { Strip(left.Value, right.Value, outward); return; }
        if (!left.HasValue && !right.HasValue && !At((a + b) * 0.5f).HasValue) return;
        // Recover the clipped part at a diagonal, a chipped corner or the lip of a fissure.
        const int edgeSamples = 8;
        for (int i = 1; i <= edgeSamples; i++)
        {
            var next = At(Mathf.Lerp(a, b, (float)i / edgeSamples));
            if (left is Foot l && next is Foot r) Strip(l, r, outward);
            left = next;
        }
    }

    private void Stain(DetailFace f, Vector3 outward)
    {
        var datum = _ground(f.Centre + outward * GroundProbe);
        if (!float.IsFinite(datum) || Mathf.Min(f.A.Y, Mathf.Min(f.B.Y, f.C.Y)) > datum + 0.55f) return;
        Span<Vector3> original = stackalloc Vector3[] { f.A, f.B, f.C };
        Span<Vector3> above = stackalloc Vector3[5], band = stackalloc Vector3[6];
        float rise = 0.14f + 0.32f * Field(f.Centre);
        int count = ClipAtHeight(original, above, datum - 0.025f, true);
        count = ClipAtHeight(above[..count], band, datum + rise, false);
        var layer = _out.Surface(DetailLayer.Damp, f.Centre);
        Color Tone(Vector3 p)
        {
            float t = Mathf.Clamp((p.Y - datum) / rise, 0, 1);
            return new(0.98f, 0.025f, Field(p) * 0.36f, 1 - t);
        }
        var skin = f.Normal * SkinOffset;
        for (int i = 2; i < count; i++)
            layer.Triangle(band[0] + skin, band[i - 1] + skin, band[i] + skin, Tone(band[0]), Tone(band[i - 1]), Tone(band[i]), outward);
    }

    private static int ClipAtHeight(ReadOnlySpan<Vector3> input, Span<Vector3> output, float y, bool above)
    {
        int count = 0;
        for (int i = 0; i < input.Length; i++)
        {
            var a = input[i]; var b = input[(i + 1) % input.Length];
            bool inside = above ? a.Y >= y : a.Y <= y;
            bool next = above ? b.Y >= y : b.Y <= y;
            if (inside) output[count++] = a;
            if (inside != next) output[count++] = AtHeight(a, b, y);
        }
        return count;
    }

    private Foot? Sample(DetailFace f, Vector3 tangent, Vector3 outward, float plane)
    {
        if (!f.Section(tangent, plane, out var lo, out var hi)) return null;
        if (lo.Y > hi.Y) (lo, hi) = (hi, lo);
        if (hi.Y - lo.Y < 0.0001f) return null;
        var middle = lo.Lerp(hi, 0.5f);
        float terrain = _ground(middle + outward * GroundProbe);
        float bottom = Mathf.Min(f.A.Y, Mathf.Min(f.B.Y, f.C.Y));
        if (!float.IsFinite(terrain) || terrain > hi.Y || lo.Y - terrain > SeatingGap) return null;
        if (lo.Y > terrain + 0.015f && lo.Y > bottom + 0.016f) return null;
        var heel = AtHeight(lo, hi, Mathf.Clamp(terrain, lo.Y, hi.Y));
        float outside = _ownCap.Height(heel + outward * 0.105f);
        if (outside > terrain + 0.055f) return null;
        return Profile(heel, outward, terrain);
    }

    private Foot? Profile(Vector3 heel, Vector3 outward, float terrain)
    {
        float patch = Field(heel), salt = Mathf.SmoothStep(0.63f, 0.88f, patch);
        float moss = Mathf.SmoothStep(0.26f, 0.72f, 1 - patch);
        float width = (_footing ? 0.18f : 0.26f) * (0.54f + 0.85f * patch);
        var toe = heel + outward * width;
        if (IsReserved(heel) || IsReserved(heel.Lerp(toe, 0.5f)) || IsReserved(toe)) return null;
        float height = _ground(toe);
        if (!float.IsFinite(height) || Mathf.Abs(height - terrain) > MaxToeDrop) return null;
        toe.Y = height - 0.009f;
        var ridge = heel.Lerp(toe, 0.37f);
        ridge.Y = Mathf.Max(heel.Y, Mathf.Lerp(terrain, height, 0.37f)) + 0.017f + moss * 0.024f;
        return new(heel, ridge, toe, moss, salt);
    }

    private bool IsReserved(Vector3 point) => _reserved?.Invoke(point) == true;

    private void Strip(Foot a, Foot b, Vector3 outward)
    {
        if (Mathf.Abs(a.Toe.Y - b.Toe.Y) > MaxToeDrop) return;
        var seat = a.Heel.Lerp(b.Heel, 0.5f);
        if (IsReserved(seat) || IsReserved(a.Toe.Lerp(b.Toe, 0.5f))) return;
        var key = Cell(seat);
        if (!_seats.TryGetValue(key, out var list)) _seats[key] = list = new();
        list.Add((seat, outward));
        var s = _out.Surface(DetailLayer.Skirt, a.Heel);
        Color Pigment(Foot f, float wet, float mask) => new(wet, f.Moss * mask, f.Salt * mask, 1);
        var ca = Pigment(a, 0.86f, 1); var cb = Pigment(b, 0.86f, 1);
        s.Quad(a.Heel, b.Heel, b.Ridge, a.Ridge, ca, cb, cb, ca, Vector3.Up);
        s.Quad(a.Ridge, b.Ridge, b.Toe, a.Toe, ca, cb, Pigment(b, 0.46f, 0.15f), Pigment(a, 0.46f, 0.15f), Vector3.Up);
        Deposits(a, b, outward);
    }

    private void Deposits(Foot a, Foot b, Vector3 outward)
    {
        float span = a.Ridge.DistanceTo(b.Ridge);
        int count = Mathf.FloorToInt(span * 15 + _random.NextSingle());
        for (int i = 0; i < count; i++)
        {
            float t = _random.NextSingle();
            var root = a.Ridge.Lerp(b.Ridge, t).Lerp(a.Toe.Lerp(b.Toe, t), _random.NextSingle() * 0.67f);
            float roll = _random.NextSingle();
            var kind = roll < a.Salt * 0.70f ? Sculpture.Salt : roll > 1 - a.Moss * 0.85f ? Sculpture.Moss : Sculpture.Shale;
            float size = Mathf.Lerp(0.016f, kind == Sculpture.Moss ? 0.084f : 0.047f, _random.NextSingle());
            _out.Place(kind, root, Vector3.Up, new(size * 1.4f, size, size), _random.NextSingle() * Mathf.Tau);
        }
        if (_random.NextSingle() < span * 0.22f) Puddle(a.Toe.Lerp(b.Toe, 0.5f) + outward * 0.14f);
    }

    private void Puddle(Vector3 centre)
    {
        const int sides = 11;
        float floor = _ground(centre);
        if (!float.IsFinite(floor) || _ownCap.Height(centre) > floor + 0.01f) return;
        Span<Vector3> rim = stackalloc Vector3[sides];
        for (int i = 0; i < sides; i++)
        {
            var angle = Vector2.FromAngle(i * Mathf.Tau / sides);
            float size = 0.78f + 0.26f * _random.NextSingle();
            var edge = centre + new Vector3(angle.X * 0.19f, 0, angle.Y * 0.11f) * size;
            float ground = _ground(edge);
            if (!float.IsFinite(ground) || Mathf.Abs(ground - floor) > 0.004f || _ownCap.Height(edge) > floor + 0.018f || IsReserved(edge)) return;
            rim[i] = edge with { Y = ground };
        }
        Basin(centre with { Y = floor + 0.005f }, rim);
    }

    private void Basin(Vector3 water, Span<Vector3> rim)
    {
        var mud = _out.Surface(DetailLayer.Skirt, water);
        var pool = _out.Surface(DetailLayer.Puddle, water);
        var silt = new Color(0.94f, 0.12f, 0, 1); var sheen = new Color(1, 0, 0, 0.54f);
        for (int i = 0; i < rim.Length; i++)
        {
            var a = rim[i]; var b = rim[(i + 1) % rim.Length];
            var innerA = water.Lerp(a, 0.93f) with { Y = water.Y };
            var innerB = water.Lerp(b, 0.93f) with { Y = water.Y };
            var lipA = a with { Y = water.Y + 0.0015f }; var lipB = b with { Y = water.Y + 0.0015f };
            mud.Quad(innerA, innerB, lipB, lipA, silt, silt, silt, silt, Vector3.Up);
            mud.Quad(lipA, lipB, water.Lerp(b, 1.26f) with { Y = b.Y - 0.003f }, water.Lerp(a, 1.26f) with { Y = a.Y - 0.003f },
                silt, silt, silt, silt, Vector3.Up);
            pool.Triangle(water, innerA, innerB, sheen, sheen, sheen, Vector3.Up);
        }
    }

    private static float Field(Vector3 p) => 0.5f + 0.29f * Mathf.Sin(2.38f * p.X + 0.91f * p.Z)
        + 0.15f * Mathf.Sin(3.16f * p.Z - 1.87f * p.X) + 0.06f * Mathf.Sin(11.7f * p.X + 6.4f * p.Z);
    private static Vector3 AtHeight(Vector3 lo, Vector3 hi, float y) => lo.Lerp(hi, (y - lo.Y) / (hi.Y - lo.Y));
}
