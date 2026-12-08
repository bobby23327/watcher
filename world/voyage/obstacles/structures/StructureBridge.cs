using Godot;
using static StructureFinishes;
using static StructureModules;

internal static class StructureBridge
{
    private const float PierSpacing = 92f;
    private const float DeckHalfWidth = 13.2f;
    private readonly record struct Span(float Start, float End, bool BrokenStart = false, bool BrokenEnd = false);
    private static readonly Span[] ShortSpans = [
        new(-140, -92, true), new(-92, -34, false, true),
        new(-13, 0, true), new(0, 92), new(92, 139, false, true),
    ];
    private static readonly Span[] LongSpans = [
        new(-210, -184, true), new(-184, -92), new(-92, -36, false, true), new(-17, 0, true),
        new(0, 46, false, true), new(69, 92, true), new(92, 184), new(184, 210, false, true),
    ];
    private static readonly StructureRoof.Cover[] ShortRoofs = BuildRoofs(ShortSpans, false);
    private static readonly StructureRoof.Cover[] LongRoofs = BuildRoofs(LongSpans, true);

    internal static void Build(StructureAssembly build, bool extended)
    {
        int outer = extended ? 2 : 1;
        for (int i = -outer; i <= outer; i++)
            Pier(build, i * PierSpacing, Top(extended, i * PierSpacing), i + outer + 1);
        Span[] spans = extended ? LongSpans : ShortSpans;
        for (int i = 0; i < spans.Length; i++)
            Deck(build, spans[i], extended, i);
    }

    internal static bool TryRoof(bool extended, Vector2 point, out float height)
    {
        height = Top(extended, point.X);
        if (Mathf.Abs(point.Y) > DeckHalfWidth) return false;
        foreach (Span piece in extended ? LongSpans : ShortSpans)
        {
            float start = piece.Start + (piece.BrokenStart ? 1.3f : 0f);
            float end = piece.End - (piece.BrokenEnd ? 1.3f : 0f);
            if (point.X >= start && point.X <= end) return true;
        }
        return false;
    }

    internal static bool BlocksRain(bool extended, Vector3 origin, Vector3 rainward)
    {
        foreach (var roof in extended ? LongRoofs : ShortRoofs)
            if (roof.Blocks(origin, rainward)) return true;
        return false;
    }

    private static StructureRoof.Cover[] BuildRoofs(Span[] spans, bool extended) =>
        System.Array.ConvertAll(spans, span => StructureRoof.From(part => DeckSlab(part, span, extended)));

    private static float Top(bool extended, float x) => extended ? 29.4f + x * 0.006f : 34.0f + x * 0.015f;

    private static void Pier(StructureAssembly build, float x, float deck, int index)
    {
        var p = build.Part($"Pier{index}", new(x, 0, 0));
        foreach (int side in new[] { -1, 1 })
        {
            var foot = p.At(new(0, 0, side * 11.6f));
            foot.Loft(StructurePart.Rectangle(new(0, -17f, 0), 7.0f, 5.6f, 1.4f),
                StructurePart.Rectangle(new(0, -6f, 0), 5.05f, 4.15f, 0.8f), Formwork);
            foot.Loft(StructurePart.Rectangle(new(0, -6f, 0), 5.05f, 4.15f, 0.8f),
                StructurePart.Rectangle(new(0, deck - 6.6f, 0), 3.65f, 3.4f, 0.79f), Concrete);
            if (build.Detailed) PierFittings(foot, side, deck, index);
        }
        p.Block(new(0, 14.1f, 0), new(7.2f, 4.1f, 24.7f), 0.54f, Formwork);
        p.Block(new(0, deck - 6.5f, 0), new(13.8f, 3.75f, 31.0f), 1.05f, Concrete);
        if (!build.Detailed) return;
        p.Box(new(0, deck - 4.45f, 10.2f), new(7.2f, 0.59f, 6.1f), Iron, false);
        p.Box(new(0, deck - 4.45f, -10.2f), new(7.2f, 0.59f, 6.1f), Iron, false);
        Walkway(p.At(new(7.34f, deck - 5.5f, 0), new Basis(Vector3.Up, -Mathf.Pi / 2f)), 25.2f, 1.5f);
    }

    private static void PierFittings(StructurePart p, int side, float deck, int index)
    {
        var sea = p.At(Vector3.Zero, new Basis(Vector3.Up, side > 0 ? 0f : Mathf.Pi));
        Gauge(sea.At(new(0.2f, 0, 4.1f)), -3, 7);
        Ladder(sea.At(new(-1.22f, -1.9f, 4.12f)), 9.2f, false);
        Walkway(sea.At(new(-0.12f, 7.3f, 4.94f)), 7.2f, 1.65f);
        Ladder(sea.At(new(1.2f, 7.3f, 3.91f)), deck - 13.9f, true);
        Mooring(sea.At(new(2.0f, 7.3f, 5.15f)));
        sea.Box(new(0.8f, 10.1f, 3.81f), new(1.42f, 1.12f, 0.17f), Black, false);
        Numeral(sea.At(new(0.83f, 10.1f, 3.906f)), index, 0.66f);
        for (int i = 0; i < 4; i++)
            sea.Box(new(-2.57f + i * 1.71f, 19.64f, 3.76f), new(0.041f, 10.3f, 0.12f), Formwork, false);
    }

    private static void Deck(StructureAssembly build, Span span, bool extended, int index)
    {
        var p = build.Part($"Span{index + 1}");
        float start = Top(extended, span.Start);
        float end = Top(extended, span.End);
        DeckSlab(p, span, extended);
        foreach (int side in new[] { -1, 1 })
        {
            float z = side * 9.9f;
            Vector3 first = new(span.Start + (span.BrokenStart ? 1.7f : 0), start - 3.4f, z);
            Vector3 last = new(span.End - (span.BrokenEnd ? 1.7f : 0), end - 3.4f, z);
            if (build.Detailed) Girder(p, first, last, 2.7f, 2.1f);
            else if (!build.Proxy) p.Beam(first, last, 2.7f, 2.2f, Formwork);
            if (!build.Detailed) continue;
            Guard(p, first with { Y = start, Z = side * 12.8f }, last with { Y = end, Z = side * 12.8f }, Zinc);
            for (float x = first.X + 4; x < last.X - 1; x += 5.2f)
                p.Box(new(x, Top(extended, x) - 2.43f, side * 12.12f), new(0.2f, 1.55f, 1.72f), Beam, false);
        }
        if (span.BrokenStart) Break(p, span.Start, start, -1, build.Detailed);
        if (span.BrokenEnd) Break(p, span.End, end, 1, build.Detailed);
    }

    private static void DeckSlab(StructurePart p, Span span, bool extended) =>
        p.Loft(DeckEnd(span.Start, Top(extended, span.Start), span.BrokenStart ? 1 : 0),
            DeckEnd(span.End, Top(extended, span.End), span.BrokenEnd ? -1 : 0), Concrete);

    private static Vector3[] DeckEnd(float x, float top, int broken)
    {
        return [
            new(x + broken * 1.10f, top, -DeckHalfWidth),
            new(x, top, DeckHalfWidth),
            new(x + broken * 0.7f, top - 1.4f, DeckHalfWidth),
            new(x + broken * 1.4f, top - 4.1f, 10.6f),
            new(x + broken * 0.3f, top - 4.1f, -10.6f),
            new(x + broken * 0.6f, top - 1.4f, -DeckHalfWidth),
        ];
    }

    private static void Break(StructurePart p, float x, float top, int direction, bool detailed)
    {
        Vector3 a = new(x - direction * 4.0f, top - 3.25f, 6.8f);
        Vector3 b = new(x + direction * 6.7f, top - 7.8f, 7.54f);
        p.Beam(a, b, 1.24f, 1.52f, Formwork);
        if (!detailed) return;
        for (int i = 0; i < 13; i++)
        {
            float z = (i - 6) * 1.82f;
            Vector3 root = new(x - direction * 1.8f, top - 0.63f - i % 4 * 0.14f, z);
            Vector3 end = new(x + direction * (1.1f + i % 4 * 0.72f), top - 1.6f - i % 3 * 1.18f, z + (i % 2) * 0.27f);
            Rebar(p, root, end, 0.32f - i % 3 * 0.27f);
            p.Beam(root - Vector3.Up * 0.6f, root.Lerp(end, 0.55f), 0.52f, 0.65f, Aggregate, false);
        }
        p.Beam(b, b + new Vector3(direction * 0.9f, -0.9f, 0.36f), 0.16f, 0.24f, Rust, false);
    }
}
