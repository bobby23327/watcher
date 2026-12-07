using Godot;
using System;
using static StructureFinishes;
using static StructureModules;

internal static class StructureFortress
{
    private static readonly Vector2[] TwinCentres = [new(-23, 0), new(23, 0)];
    private static readonly Vector2[] QuadCentres = [new(-26, -19), new(26, -19), new(-26, 19), new(26, 19)];
    private const float TwinRoof = 36f;
    private const float QuadRoof = 39f;
    private static readonly CitadelShape TwinCitadel = new(TwinRoof, 15f, 46f, 30f, 5f);
    private static readonly CitadelShape QuadCitadel = new(QuadRoof, 17f, 43f, 36f, 8f);
    private static readonly StructureRoof.Cover TwinCover = RainCover(false);
    private static readonly StructureRoof.Cover QuadCover = RainCover(true);

    private readonly record struct CitadelShape(float Top, float Belly, float HalfWidth, float HalfDepth, float Bevel);

    internal static ReadOnlySpan<Vector2> Centres(bool square) => square ? QuadCentres : TwinCentres;
    internal static float Radius(bool square) => square ? 9.5f : 10f;

    internal static void Build(StructureAssembly build, bool square)
    {
        ReadOnlySpan<Vector2> centres = Centres(square);
        for (int i = 0; i < centres.Length; i++)
            Column(build, centres[i], i, Radius(square), square);
        Citadel(build, square);
        if (square) SquareRoof(build.Part("BatteryRoof", new(0, QuadRoof, 0)), build.Detailed);
        else TwinRoofHouses(build.Part("ObservationRoof", new(0, TwinRoof, 0)), build.Detailed);
    }

    internal static bool TryRoof(bool square, Vector2 point, out float height)
    {
        var shape = square ? QuadCitadel : TwinCitadel;
        height = shape.Top;
        return StructureRoof.Contains(point, Vector2.Zero, new(shape.HalfWidth, shape.HalfDepth), shape.Bevel);
    }

    internal static bool BlocksRain(bool square, Vector3 origin, Vector3 rainward) =>
        (square ? QuadCover : TwinCover).Blocks(origin, rainward);

    private static StructureRoof.Cover RainCover(bool square) => StructureRoof.From(part =>
    {
        Cantilever(part, square ? QuadCitadel : TwinCitadel);
        if (square) SquareRoof(part.At(new(0, QuadRoof, 0)), false);
        else TwinRoofHouses(part.At(new(0, TwinRoof, 0)), false);
    });

    private static void Column(StructureAssembly build, Vector2 center, int index, float radius, bool square)
    {
        var pile = build.Part($"Column{index + 1}", new(center.X, 0, center.Y));
        int sides = build.Proxy ? 12 : 26;
        float top = square ? 20.6f : 18.6f;
        pile.Tube(new(0, -16, 0), new(0, top, 0), radius, sides, Concrete);
        pile.Loft(StructurePart.Ring(new(0, -19, 0), radius + 2.2f, sides),
            StructurePart.Ring(new(0, -12, 0), radius - 0.04f, sides), Formwork);
        pile.Loft(StructurePart.Ring(new(0, top - 6, 0), radius - 0.1f, sides),
            StructurePart.Ring(new(0, top, 0), radius + 1.7f, sides), Formwork);
        if (!build.Detailed) return;
        ColumnService(pile, center, index, radius, top);
    }

    private static void ColumnService(StructurePart pile, Vector2 center, int index, float radius, float top)
    {
        float yaw = center.Y < 0 ? Mathf.Pi : 0f;
        var side = pile.At(Vector3.Zero, new Basis(Vector3.Up, yaw));
        Gauge(side.At(new(0, 0, radius + 0.009f)), -3, 8);
        Ladder(side.At(new(-1.85f, -1.8f, radius + 0.025f)), 8.1f, false);
        Ladder(side.At(new(0.6f, 6.2f, radius + 0.08f)), top - 4.9f, true);
        Walkway(side.At(new(0, 6.2f, radius + 0.84f)), 6.2f, 1.65f);
        Mooring(side.At(new(1.7f, 6.2f, radius + 1.12f)));
        side.Box(new(0, 8.65f, radius + 0.065f), new(2.6f, 1.15f, 0.07f), Black, false);
        Numeral(side.At(new(0.02f, 8.65f, radius + 0.113f)), 10 + index + 1, 0.67f);
        side.Box(new(-1.95f, 0.1f, radius + 0.11f), new(0.2f, 3.3f, 0.39f), Iron, false);
        for (float y = 3.7f; y < top - 4; y += 3.7f)
            pile.Tube(Vector3.Up * y, Vector3.Up * (y + 0.12f), radius + 0.025f, 26, Formwork, false);
    }

    private static void Citadel(StructureAssembly build, bool square)
    {
        var shape = square ? QuadCitadel : TwinCitadel;
        var (height, belly, x, z, _) = shape;
        var shell = build.Part("Cantilever");
        Cantilever(shell, shape);
        if (!build.Detailed) return;
        foreach (int sign in new[] { -1, 1 })
            Facade(shell.At(Vector3.Zero, new Basis(Vector3.Up, sign < 0 ? Mathf.Pi : 0f)), x, z, height, square);
        for (float rib = -32; rib <= 32; rib += 8f)
            Girder(shell, new(rib, belly - 0.16f, -z + 5.6f), new(rib, belly - 0.16f, z - 5.6f), 0.52f, 0.72f);
    }

    private static void Cantilever(StructurePart shell, CitadelShape shape)
    {
        var (height, belly, x, z, n) = shape;
        shell.Loft(StructurePart.Rectangle(new(0, belly, 0), x - 5.8f, z - 5f, n),
            StructurePart.Rectangle(new(0, belly + 5f, 0), x, z, n), Formwork);
        shell.Block(new(0, (height + belly + 5f) / 2, 0), new(x * 2, height - belly - 5f, z * 2),
            n, Concrete);
        shell.Block(new(0, height - 1.0f, 0), new(x * 2 + 0.42f, 1.4f, z * 2 + 0.42f),
            n, Aggregate, false);
    }

    private static void Facade(StructurePart wall, float x, float z, float top, bool square)
    {
        int sections = square ? 10 : 11;
        float spacing = (x - 8f) * 2 / sections;
        for (int i = 0; i < sections; i++)
        {
            float a = (i + 0.5f) * spacing - (x - 8f);
            var bay = wall.At(new(a, top - 5.4f, z + 0.01f));
            if (i % 3 != 1 || square) WindowBank(bay, 3.7f, 3, 0.53f);
            else Vent(bay, 1.9f, 3.1f);
            wall.Box(new(a + 3.0f, top - 8.1f, z + 0.025f), new(0.049f, 13.5f, 0.06f), Formwork, false);
        }
        wall.Box(new(0, top - 6.0f, z), new(x * 2 - 16, 0.43f, 0.74f), Formwork, false);
        Walkway(wall.At(new(x * 0.43f, top - 6.1f, z + 1.02f)), 19f, 1.9f);
        Ladder(wall.At(new(x * 0.5f, top - 6.0f, z + 0.05f)), 6f, false);
        Guard(wall, new(-x + 9, top, z - 0.18f), new(x - 9, top, z - 0.18f), Zinc);
    }

    private static void TwinRoofHouses(StructurePart roof, bool detailed)
    {
        roof.Block(new(-16, 4.2f, -1.5f), new(28, 8.4f, 23), 2.7f, Formwork);
        roof.Block(new(-17, 8.25f, -1), new(29, 1.9f, 24.5f), 2.9f, Concrete);
        roof.Block(new(20.5f, 2.9f, 12), new(26, 5.8f, 20), 2.3f, Formwork);
        Mast(roof.At(new(-17, 9.2f, -1.5f)), 12.0f, 3.4f, detailed);
        roof.Tube(new(27, 0, -14), new(27, 6.7f, -14), 4.4f, 12, Beam);
        if (!detailed) return;
        WindowBank(roof.At(new(-16, 5.5f, 10.03f)), 20.5f, 9, 1.27f);
        for (int x = 11; x <= 29; x += 6) Vent(roof.At(new(x, 1.25f, 22.02f)), 2.5f, 2.25f);
        Walkway(roof.At(new(-16, 5.35f, 11f)), 22.8f, 1.85f);
        Stair(roof.At(new(-31, 0, 25)), 5.35f, -13.95f);
    }

    private static void SquareRoof(StructurePart roof, bool detailed)
    {
        roof.Block(new(-22, 4.8f, 15.5f), new(27.5f, 9.6f, 21), 4.8f, Concrete);
        roof.Block(new(19, 4.6f, -13), new(31, 9.2f, 24.5f), 4.2f, Formwork);
        roof.Block(new(18.4f, 9.2f, -12.5f), new(34.4f, 1.45f, 26), 4.3f, Concrete);
        roof.Block(new(-4.6f, 2.2f, 24), new(48, 4.4f, 10), 1.4f, Formwork);
        Mast(roof.At(new(22, 10, -13)), 14.5f, 3.6f, detailed);
        if (!detailed) return;
        WindowBank(roof.At(new(18.7f, 5.6f, -0.72f)), 25f, 13, 1.02f);
        WindowBank(roof.At(new(-22, 6.25f, 26.03f)), 17.7f, 7, 0.67f);
        Walkway(roof.At(new(18.4f, 4.9f, 0.23f)), 27.75f, 1.8f);
        Stair(roof.At(new(5, 0, 14)), 4.9f, -13.6f);
        Guard(roof, new(-27, 4.4f, 28.7f), new(18, 4.4f, 28.7f), Zinc);
    }
}
