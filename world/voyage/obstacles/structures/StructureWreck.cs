using Godot;
using System;
using static StructureFinishes;
using static StructureModules;

internal static class StructureWreck
{
    private const float HoldFloor = 2.3f;
    private const float MainDeck = 10.4f;
    private static readonly float[] Stations = [-1f, -0.91f, -0.77f, -0.54f, -0.29f, -0.01f, 0.29f, 0.55f, 0.76f, 0.91f, 1f];
    private static readonly float[] BeamRatios = [0.28f, 0.61f, 0.86f, 0.97f, 1f, 1f, 1f, 0.93f, 0.75f, 0.41f, 0.035f];
    private static readonly float[] ShortTears = [0f, 0f, 0f, 0f, 1.4f, 5.9f, 3.7f, 0.3f, 0f, 0f, 0f];
    private static readonly float[] LongTears = [0f, 0f, 0f, 3.5f, 0.6f, 2.7f, 6.8f, 1f, 0f, 0f, 0f];

    internal static void Build(StructureAssembly build, bool extended)
    {
        Basis list = new Basis(Vector3.Back, extended ? -0.072f : -0.057f)
            * new Basis(Vector3.Right, extended ? -1.03f : 0.91f);
        Vector3 settlement = new(0, extended ? -2.8f : -2.2f, 0);
        for (int i = 0; i < Stations.Length - 1; i++)
        {
            string group = i < 3 ? "Stern" : i < 7 ? "Cargo" : "Bow";
            HullBay(build.Part(group, settlement, list), build.Detailed, extended, i);
        }
        Superstructure(build.Part("Accommodation", settlement, list), build.Detailed, extended);
        Propeller(build.Part("ExposedScrew", settlement, list), build.Detailed, extended);
    }

    private static float HalfLength(bool extended) => extended ? 103.5f : 94.0f;
    private static float BeamHalf(bool extended, int station) => (extended ? 21.8f : 20.7f) * BeamRatios[station];
    private static float Sheer(int station) => station switch { 0 => 1.8f, 1 => 0.78f, 9 => 2.1f, 10 => 4.6f, _ => 0f };
    private static float Tear(bool extended, int station, int side)
        => side == (extended ? 1 : -1) ? (extended ? LongTears : ShortTears)[station] : 0f;

    private static Vector3[] LowerRing(bool extended, int station)
    {
        float x = HalfLength(extended) * Stations[station];
        float width = BeamHalf(extended, station);
        float rise = Sheer(station);
        float keel = -11.1f + ((station is 0 or 10) ? rise + 1.6f : rise * 0.75f);
        return [
            new(x, keel, -width * 0.23f), new(x, keel, width * 0.23f),
            new(x, -8.1f + rise, width * 0.72f), new(x, -3.7f + rise, width * 0.93f),
            new(x, HoldFloor + rise, width), new(x, HoldFloor + rise, -width),
            new(x, -3.7f + rise, -width * 0.93f), new(x, -8.1f + rise, -width * 0.72f),
        ];
    }

    private static void HullBay(StructurePart part, bool detailed, bool extended, int i)
    {
        Vector3[] aft = LowerRing(extended, i);
        Vector3[] fore = LowerRing(extended, i + 1);
        LowerHull(part, aft, fore, i);
        foreach (int side in new[] { -1, 1 })
            ShellSide(part, detailed, extended, i, side);
        if (i is < 3 or > 6)
        {
            part.Loft(DeckRing(extended, i), DeckRing(extended, i + 1), Steel, caps: false);
            if (detailed) DeckFixtures(part, extended, i);
        }
        else Bulkhead(part, detailed, extended, i);
    }

    private static void LowerHull(StructurePart part, Vector3[] aft, Vector3[] fore, int station)
    {
        var vertices = new Vector3[aft.Length + fore.Length];
        aft.CopyTo(vertices, 0);
        fore.CopyTo(vertices, aft.Length);
        part.Hull(vertices);
        if (station == 0) part.Face(aft, Vector3.Left, Primer);
        if (station == Stations.Length - 2) part.Face(fore, Vector3.Right, Primer);
        for (int i = 0; i < aft.Length; i++)
        {
            int j = (i + 1) % aft.Length;
            Vector3 normal = i == 4 ? Vector3.Up : i < 4 ? new(0, -0.28f, 1) : new(0, -0.28f, -1);
            if (i == 0) normal = Vector3.Down;
            StructureFinish finish = i switch { 0 => Rust, 4 => Iron, 2 or 6 => Primer, _ => Rust };
            if (station % 4 == 2 && i is 3 or 5) finish = Primer;
            part.Face([aft[i], aft[j], fore[j], fore[i]], normal, finish);
        }
    }

    private static Vector3[] SideRing(bool extended, int i, int side)
    {
        float x = HalfLength(extended) * Stations[i];
        float w = BeamHalf(extended, i);
        float bottom = HoldFloor + Sheer(i);
        float top = MainDeck + Sheer(i) - Tear(extended, i, side);
        float inner = Mathf.Min(w * 0.16f, 0.68f);
        float curl = Tear(extended, i, side) * 0.22f;
        float shoulder = w * 0.972f + curl;
        return [
            new(x, bottom, w * side), new(x, top, shoulder * side),
            new(x, top, (shoulder - inner) * side), new(x, bottom, (w - inner) * side),
        ];
    }

    private static void ShellSide(StructurePart part, bool detailed, bool extended, int i, int side)
    {
        Vector3[] a = SideRing(extended, i, side);
        Vector3[] b = SideRing(extended, i + 1, side);
        if (detailed)
        {
            part.Loft(a, b, i % 3 == 0 ? Beam : Steel, caps: false);
            Vector3 heel = a[0].Lerp(a[1], 0.18f);
            Vector3 toe = b[0].Lerp(b[1], 0.18f);
            var offset = new Vector3(0, 0, side * 0.04f);
            part.Beam(heel + offset, toe + offset, 0.19f, 0.22f, Primer, false);
            ShellFrames(part, a, b, side);
            if (Tear(extended, i, side) + Tear(extended, i + 1, side) > 0.4f) TornPlate(part, a, b, i);
            return;
        }
        part.Loft(a, b, i % 3 == 0 ? Beam : Steel, caps: i is 0 or 9);
    }

    private static void ShellFrames(StructurePart part, Vector3[] a, Vector3[] b, int side)
    {
        int frames = Mathf.Max(2, Mathf.FloorToInt(a[0].DistanceTo(b[0]) / 3.2f));
        for (int i = 0; i < frames; i++)
        {
            float t = (i + 0.5f) / frames;
            Vector3 innermost = a[3].Lerp(b[3], t);
            Vector3 top = a[2].Lerp(b[2], t);
            Vector3 lip = new(0, 0, -side * 0.21f);
            part.Beam(innermost + lip, top + lip, 0.25f, 0.41f, Beam, false);
            part.Beam(innermost + lip * 4.7f, innermost.Lerp(top, 0.33f) + lip, 0.21f, 0.29f, Iron, false);
        }
    }

    private static void TornPlate(StructurePart part, Vector3[] a, Vector3[] b, int plate)
    {
        int teeth = 6;
        float sign = Mathf.Sign(a[0].Z);
        for (int i = 0; i < teeth; i++)
        {
            float t = i / (float)teeth;
            Vector3 left = a[1].Lerp(b[1], t);
            Vector3 right = a[1].Lerp(b[1], t + 1f / teeth);
            Vector3 tip = left.Lerp(right, 0.38f) + new Vector3(0, 0.32f + (plate + i) % 3 * 0.52f, sign * 0.84f);
            Vector3 inside = new(0, -0.07f, -sign * 0.26f);
            part.Loft([left - Vector3.Up * 0.15f, right - Vector3.Up * 0.15f, tip],
                [left + inside, right + inside, tip + inside], i % 2 == 0 ? Primer : Iron, false);
            if (i % 2 == 1) Rebar(part, left, tip + new Vector3(0.3f, 0.38f, sign * 0.9f), 0.46f);
        }
    }

    private static Vector3[] DeckRing(bool extended, int i)
    {
        float x = HalfLength(extended) * Stations[i];
        float z = BeamHalf(extended, i) * 0.963f;
        float top = MainDeck + Sheer(i);
        return [new(x, top, -z), new(x, top, z), new(x, top - 0.83f, z), new(x, top - 0.83f, -z)];
    }

    private static void DeckFixtures(StructurePart part, bool extended, int i)
    {
        Vector3[] a = DeckRing(extended, i);
        Vector3[] b = DeckRing(extended, i + 1);
        foreach (int side in new[] { -1, 1 })
        {
            int index = side < 0 ? 0 : 1;
            Vector3 inset = new(0, 0, -side * 0.19f);
            if (Mathf.Abs(b[index].Z) > 0.9f) Guard(part, a[index] + inset, b[index] + inset, Zinc);
            Vector3 foot = a[index].Lerp(b[index], 0.48f) + inset * 9f;
            Mooring(part.At(foot, new Basis(Vector3.Up, -side * 0.22f)));
        }
        if (i is not 2 and not 8) return;
        Vector3 center = a[0].Lerp(b[1], 0.5f);
        part.Block(center + new Vector3(0, 0.6f, 0), new(5.2f, 1.2f, 3.4f), 0.46f, Beam, false);
        part.Tube(center + new Vector3(0, 0.93f, -2.1f), center + new Vector3(0, 0.93f, 2.1f),
            0.56f, 12, Iron, false);
    }

    private static void Bulkhead(StructurePart part, bool detailed, bool extended, int i)
    {
        float x = HalfLength(extended) * Stations[i];
        float w = BeamHalf(extended, i) * 0.92f;
        if (i is 3 or 5)
            part.Box(new(x, 5.65f, 0), new(1.33f, 6.7f, w * 2f), Iron);
        if (!detailed) return;
        for (int side = -1; side <= 1; side += 2)
        {
            float z = side * w;
            part.Beam(new(x, HoldFloor + 0.12f, z), new(x + 3.8f, HoldFloor + 0.12f, z * 0.54f),
                0.62f, 0.34f, Formwork, false);
            if (i is 3 or 5) Ladder(part.At(new(x + 0.71f, HoldFloor, z * 0.84f),
                new Basis(Vector3.Up, Mathf.Pi / 2f)), 6.35f, false);
        }
        if (i is 3 or 5) Guard(part, new(x, 9.01f, -w), new(x, 9.01f, w), Beam);
    }

    private static void Superstructure(StructurePart part, bool detailed, bool extended)
    {
        float stern = (extended ? -70f : -64f);
        var house = part.At(new(stern, MainDeck + 0.19f, 0));
        house.Block(new(0, 3.25f, 0), new(26f, 6.5f, 20f), 2f, Enamel);
        house.Block(new(-3, 8.18f, -1.15f), new(16.2f, 3.8f, 18.3f), 1.8f, Enamel);
        house.Block(new(-3, 10.12f, -1.15f), new(18.1f, 0.77f, 19.8f), 1.8f, Steel);
        house.Tube(new(-8.7f, 9.82f, 4.3f), extended ? new(-9.6f, 15.3f, 4.88f) : new(-9.3f, 19.8f, 4.65f),
            2.6f, detailed ? 18 : 8, Primer);
        Mast(house.At(new(-1.3f, 10.45f, -4.4f)), extended ? 17.0f : 18.4f, 3.13f, detailed);
        float bow = HalfLength(extended) * 0.69f;
        var fore = part.At(new(bow, MainDeck, 0));
        fore.Block(new(1.4f, 1.7f, 0), new(18f, 3.4f, 14.8f), 2.68f, Steel);
        if (extended) fore.Tube(new(4.3f, 3.4f, 0), new(6.8f, 11.8f, -1.2f), 0.62f, 8, Beam, false);
        else Mast(fore.At(new(3.1f, 3.4f, 0)), 14.1f, 2.6f, detailed);
        if (detailed) HouseFittings(house, fore);
    }

    private static void HouseFittings(StructurePart house, StructurePart fore)
    {
        foreach (int side in new[] { -1, 1 })
        {
            var outboard = house.At(Vector3.Zero, new Basis(Vector3.Up, side > 0 ? 0f : Mathf.Pi));
            WindowBank(outboard.At(new(0, 3.8f, 10.02f)), 18.6f, 9, 0.76f);
            WindowBank(outboard.At(new(-side * 2.9f, 8.09f, 9.2f - side * 1.15f)), 12.0f, 7, 1.1f);
            Walkway(outboard.At(new(-side * 1.1f, 6.52f, 10.89f)), 24.4f, 1.8f);
            Stair(outboard.At(new(-11.1f, 0, 10.91f), new Basis(Vector3.Up, Mathf.Pi / 2f)), 6.52f, 10.6f);
            Ladder(outboard.At(new(-side * 7.2f, 6.52f, 9.22f - side * 1.15f)), 3.9f, true);
        }
        Vent(fore.At(new(1.4f, 0.57f, 7.48f)), 3.2f, 1.85f);
        Walkway(fore.At(new(1.4f, 3.41f, 6.3f)), 13.4f, 1.65f);
        Gauge(fore.At(new(8.9f, 0.04f, 6.89f)), -2, 2);
    }

    private static void Propeller(StructurePart part, bool detailed, bool extended)
    {
        float x = -HalfLength(extended);
        var p = part.At(new(x - 3.57f, -4.68f, 0));
        p.Tube(new(-1.39f, 0, 0), new(7.3f, 0, 0), 1.23f, detailed ? 20 : 10, Iron);
        p.Tube(new(-1.9f, 0, 0), new(0.5f, 0, 0), 1.58f, detailed ? 20 : 10, Bronze);
        int blades = extended ? 5 : 4;
        for (int i = 0; i < blades; i++)
            ScrewBlade(p.At(Vector3.Zero, new Basis(Vector3.Right, i * Mathf.Tau / blades + 0.19f)), extended);
        if (!detailed) return;
        part.Beam(new(x - 1.95f, -12.7f, 0), new(x + 0.1f, -4.4f, 0), 0.85f, 2.45f, Iron);
        p.Tube(new(0.88f, 0, 0), new(1.05f, 0, 0), 1.48f, 18, Rust, false);
    }

    private static void ScrewBlade(StructurePart part, bool extended)
    {
        float tip = extended ? 6.85f : 6.3f;
        Vector3[] edge = [
            new(0, 1.1f, -0.38f), new(-0.53f, 2.12f, -1.1f), new(-0.89f, 4.53f, -1.32f),
            new(-0.43f, tip, -0.54f), new(0.07f, tip - 0.19f, 1.57f), new(0.57f, 3.8f, 2.35f),
            new(0.48f, 1.55f, 0.8f),
        ];
        var thickness = new Vector3[edge.Length];
        for (int i = 0; i < edge.Length; i++) thickness[i] = edge[i] + Vector3.Right * (0.43f - edge[i].Y * 0.039f);
        part.Loft(edge, thickness, Bronze);
    }
}
