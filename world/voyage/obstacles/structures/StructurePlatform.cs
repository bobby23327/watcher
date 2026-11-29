using Godot;
using static StructureFinishes;
using static StructureModules;

internal static class StructurePlatform
{
    private const float LegX = 32f;
    private const float LegZ = 24f;
    private const float LegRadius = 4.1f;
    private const float DeckTop = 35f;
    private static readonly Vector3 TiltedTopside = new(10f, DeckTop, -4f);
    private static readonly Basis TopsideTilt = new(Vector3.Back, -0.20f);

    internal static void Build(StructureAssembly build, bool damaged)
    {
        foreach (int x in new[] { -1, 1 })
        {
            for (int z = -1; z <= 1; z += 2) Leg(build, x, z);
            JacketSide(build.Part(x < 0 ? "WestJacket" : "EastJacket"), x);
        }
        Deck(build, damaged);
        if (damaged) BrokenTopside(build);
        else StandingTopside(build);
    }

    internal static bool TryRoof(bool damaged, Vector2 point, out float height)
    {
        height = DeckTop;
        if (!damaged) return StructureRoof.Contains(point, Vector2.Zero, new(54, 37), 5f);
        if (StructureRoof.TryTilted(point, TiltedTopside, TopsideTilt, 15f, new(24, 15), out float upper))
        {
            height = upper;
            return true;
        }
        return StructureRoof.Contains(point, new(-17, 0), new(37, 37), 3f)
            || StructureRoof.Contains(point, new(35, -10), new(15, 24), 3f);
    }

    private static void Leg(StructureAssembly build, int x, int z)
    {
        string name = (x < 0 ? "West" : "East") + (z < 0 ? "NorthLeg" : "SouthLeg");
        var leg = build.Part(name, new(x * LegX, 0f, z * LegZ), new Basis(Vector3.Up, z < 0 ? Mathf.Pi : 0f));
        int sides = build.Proxy ? 8 : 20;
        leg.Tube(new(0, -18.5f, 0), new(0, -4f, 0), 5.35f, sides, Formwork);
        leg.Tube(new(0, -4.1f, 0), new(0, 31.5f, 0), LegRadius, sides, Steel);
        leg.Tube(new(0, -1.6f, 0), new(0, 0.7f, 0), 4.28f, sides, Primer, false);
        if (!build.Detailed) return;
        foreach (float y in new[] { -3.8f, 5f, 13f, 23.2f, 28.4f })
            leg.Tube(new(0, y, 0), new(0, y + 0.32f, 0), LegRadius + 0.23f, sides, Beam, false);
        Ladder(leg.At(new(0, -2.8f, LegRadius + 0.04f)), 12f, false);
        Ladder(leg.At(new(-1.3f, 9.2f, LegRadius + 0.04f)), 24.4f, true);
        Walkway(leg.At(new(0, 9.15f, LegRadius + 0.86f)), 5.5f, 1.55f);
        Gauge(leg.At(new(1.1f, 0, LegRadius - 0.1f)), -3, 5);
        Pipe(leg, new(2.05f, 28, 3.85f), new(2.05f, 8, 3.85f), new(3.6f, 8, 3.85f), 0.32f);
    }

    private static void JacketSide(StructurePart side, int x)
    {
        float line = x * LegX;
        side.Beam(new(line, 1.5f, -LegZ), new(line, 24.5f, LegZ), 1.8f, 1.8f, Beam);
        side.Beam(new(line, 24.5f, -LegZ), new(line, 1.5f, LegZ), 1.8f, 1.8f, Beam);
        side.Beam(new(line, 24.4f, -LegZ), new(line, 24.4f, LegZ), 1.5f, 2.2f, Steel);
    }

    private static void Deck(StructureAssembly build, bool damaged)
    {
        var deck = build.Part("CellarDeck");
        if (damaged)
        {
            deck.Block(new(-17, DeckTop - 2.5f, 0), new(74, 5, 74), 3f, Beam);
            deck.Block(new(35, DeckTop - 2.5f, -10), new(30, 5, 48), 3f, Steel);
        }
        else deck.Block(new(0, DeckTop - 2.5f, 0), new(108, 5, 74), 5f, Beam);
        foreach (int sign in new[] { -1, 1 })
            deck.Box(new(0, 28, sign * LegZ), new(99, 4.1f, 3.1f), Steel);
        if (!build.Detailed) return;
        for (int x = -46; x <= 46; x += 9)
            Girder(deck, new(x, 30, -35), new(x, 30, damaged && x > 19 ? 13 : 35), 0.84f, 4.1f);
        foreach (int sign in new[] { -1, 1 })
        {
            float z = sign * 35.9f;
            float length = damaged && sign > 0 ? 69f : 100f;
            Truss(deck.At(new(-50, 32.4f, z)), length, 2.6f, Mathf.CeilToInt(length / 8f), 0.39f, false);
            Guard(deck, new(-50, DeckTop, z), new(length - 50, DeckTop, z), Zinc);
        }
        Walkway(deck.At(new(-41, 29.2f, 37.6f)), 15f, 1.65f);
        for (int i = -2; i <= 2; i++)
            Pipe(deck, new(-42, 29 + i * 0.36f, -27), new(-42, 29 + i * 0.36f, 25),
                new(-27, 29 + i * 0.36f, 25), 0.14f);
    }

    private static void StandingTopside(StructureAssembly build)
    {
        var top = build.Part("StandingTopside", new(0, DeckTop, 0));
        top.Block(new(-28, 5, -10), new(25, 10, 34), 1.5f, Enamel);
        top.Block(new(-27, 10.7f, -10), new(28, 1.4f, 37), 1.8f, Steel);
        top.Box(new(14, 4, -11), new(33, 8, 27), Steel);
        top.Box(new(34, 2.3f, 21), new(24, 4.6f, 17), Beam);
        top.Tube(new(8, 0, 22), new(8, 10.7f, 22), 5.8f, build.Proxy ? 8 : 18, Enamel);
        top.Tube(new(-8, 0, 22), new(-8, 7.4f, 22), 4.3f, build.Proxy ? 8 : 18, Zinc);
        Mast(top.At(new(-12, 8.2f, -11.5f)), 24f, 5.1f, build.Detailed);
        Crane(top.At(new(34, 4.6f, 21), new Basis(Vector3.Up, -0.93f)), false, build.Detailed);
        if (build.Detailed) TopsideService(top);
    }

    private static void TopsideService(StructurePart top)
    {
        for (int floor = 0; floor < 2; floor++)
            WindowBank(top.At(new(-28, 3.4f + 4.1f * floor, 7.05f)), 21.5f, 11, 0.85f);
        Walkway(top.At(new(-28, 6.2f, 8.06f)), 24.2f, 1.8f);
        Ladder(top.At(new(-18, 0, 7.25f)), 6.2f, false);
        for (int x = -1; x <= 3; x++)
            Vent(top.At(new(x * 5f, 2.1f, 2.51f)), 2.0f, 1.65f);
        for (int i = 0; i < 6; i++)
            top.Box(new(-3f + i * 5.1f, 8.14f, -11f), new(3.7f, 0.27f, 23.5f), Beam, false);
        Pipe(top, new(-8, 7.4f, 22), new(-8, 9.1f, 22), new(8, 9.1f, 22), 0.28f);
        Pipe(top, new(8, 10.7f, 22), new(8, 12.3f, 22), new(8, 12.3f, 28), 0.33f);
        for (int x = 28; x < 43; x += 4) Mooring(top.At(new(x, 0, 32)));
    }

    private static void BrokenTopside(StructureAssembly build)
    {
        var top = build.Part("ListingTopside", TiltedTopside, TopsideTilt);
        top.Block(new(0, 2.4f, 0), new(48, 4.8f, 30), 2f, Steel);
        top.Block(new(-3, 9.4f, 0), new(45, 10.6f, 29), 2.5f, Enamel);
        top.Box(new(-17.8f, 16.2f, -6), new(16, 2.9f, 15), Beam);
        Mast(top.At(new(-14, 17.6f, -6)), 13.1f, 3.1f, build.Detailed);
        var deck = build.Part("ShearedServiceDeck", new(0, DeckTop, 0));
        deck.Block(new(-34, 4.5f, 16), new(25, 9f, 22), 1.5f, Steel);
        deck.Tube(new(36, 0, -21), new(36, 11.8f, -21), 5.6f, build.Proxy ? 8 : 18, Primer);
        deck.Beam(new(-19, -0.06f, -15), new(-10.8f, 4.26f, -15), 2.43f, 1.92f, Beam);
        deck.Beam(new(-18, 0, 6.3f), new(-10.81f, 4.24f, 6.75f), 2.12f, 1.92f, Iron);
        Crane(deck.At(new(-33, 9f, 17f), new Basis(Vector3.Up, 0.47f)), true, build.Detailed);
        ShearedEdge(deck, build.Detailed);
        if (!build.Detailed) return;
        WindowBank(top.At(new(-4, 8.5f, 14.52f)), 34, 14, 1.25f);
        Walkway(top.At(new(-5, 7.86f, 15.5f)), 39f, 1.7f);
        Guard(top, new(-20, 15.03f, 13.3f), new(16, 15.03f, 13.3f), Zinc);
        for (int x = -44; x <= -24; x += 4) Vent(deck.At(new(x, 1.8f, 27.01f)), 2.0f, 1.6f);
    }

    private static void ShearedEdge(StructurePart deck, bool detailed)
    {
        for (int i = 0; i < (detailed ? 7 : 3); i++)
        {
            float z = 14 + i * (detailed ? 3.25f : 7.5f);
            Vector3 start = new(17f, -1.8f, z);
            Vector3 tip = new(29f - (i % 3) * 5.3f, -4.5f - i % 3, z + i % 2 * 1.31f);
            deck.Beam(start, tip, 0.64f, 1.3f, Iron, false);
            if (detailed) Rebar(deck, tip, tip + new Vector3(3.2f, -2.6f, z % 3f), 0.47f);
        }
    }

    private static void Crane(StructurePart crane, bool broken, bool detailed)
    {
        crane.Tube(Vector3.Zero, Vector3.Up * 3.4f, 2.7f, 10, Beam);
        crane.Block(new(0, 5, 0), new(8.8f, 3.5f, 4.45f), 0.72f, Insignia);
        crane.Beam(new(-1.2f, 5.8f, 0), new(-2.6f, 13, 0), 0.61f, 0.77f, Iron, false);
        float length = broken ? 14f : 27f;
        var jib = crane.At(new(2, 5.5f, 0), new Basis(Vector3.Back, broken ? -0.39f : 0.24f));
        Truss(jib, length, 2.25f, detailed ? 7 : 2, 0.42f, false);
        if (!detailed) return;
        WindowBank(crane.At(new(1.7f, 4.4f, 2.26f)), 3.6f, 3, 1.2f);
        Vector3 tip = broken ? new(14.9f, 0.1f, 0) : new(28.2f, 11.9f, 0);
        crane.Beam(new(-2.6f, 13, 0), tip, 0.08f, 0.08f, Steel, false);
        crane.Beam(tip, tip + Vector3.Down * (broken ? 2f : 7f), 0.055f, 0.055f, Iron, false);
    }
}
