using Godot;
using static StructureFinishes;
using static StructureModules;

internal static class StructureDam
{
    private const float BreachHalfWidth = 13.4f;
    private const float Foundation = -18f;

    internal static void Build(StructureAssembly build, bool extended)
    {
        int bays = extended ? 9 : 7;
        foreach (int side in new[] { -1, 1 })
        {
            for (int i = 0; i < bays; i++)
                Bay(build, Station(extended, i, bays) * side, Station(extended, i + 1, bays) * side, extended, side, i);
            Breach(build.Part(side < 0 ? "WestBreach" : "EastBreach"), extended, side, build.Detailed);
        }
        ControlHouses(build, extended);
    }

    internal static bool TryRoof(bool extended, Vector2 point, out float height)
    {
        height = Crest(extended);
        if (Mathf.Abs(point.X) < BreachHalfWidth || Mathf.Abs(point.X) > HalfLength(extended)) return false;
        int bays = extended ? 9 : 7;
        float x = Mathf.Abs(point.X);
        float bay = (x - BreachHalfWidth) / (HalfLength(extended) - BreachHalfWidth) * bays;
        int i = Mathf.Min((int)bay, bays - 1);
        float z = Mathf.Lerp(Centre(extended, Station(extended, i, bays)),
            Centre(extended, Station(extended, i + 1, bays)), bay - i);
        return Mathf.Abs(point.Y - z + 0.57f) <= 4.76f;
    }

    private static float HalfLength(bool extended) => extended ? 225f : 150f;
    private static float Crest(bool extended) => extended ? 33f : 25f;
    private static float Station(bool extended, int bay, int bays)
        => Mathf.Lerp(BreachHalfWidth, HalfLength(extended), bay / (float)bays);

    private static float Centre(bool extended, float x)
    {
        float t = Mathf.Abs(x) / HalfLength(extended);
        return t * t * (extended ? 47f : 38f);
    }

    private static Vector3[] Profile(bool extended, float x)
    {
        float z = Centre(extended, x);
        float top = Crest(extended);
        return [
            new(x, Foundation, z - 10.2f), new(x, Foundation, z + 13.2f),
            new(x, 3f, z + 9.9f), new(x, top, z + 4.15f),
            new(x, top, z - 5.31f), new(x, 8, z - 8.2f),
        ];
    }

    private static void Bay(StructureAssembly build, float a, float b, bool extended, int side, int index)
    {
        string name = (side < 0 ? "West" : "East") + $"Wall{index / 3 + 1}";
        var section = build.Part(name);
        Vector3[] first = Profile(extended, a);
        Vector3[] last = Profile(extended, b);
        section.Loft(first, last, index % 3 == 1 ? Formwork : Concrete, caps: false);
        if (index == (extended ? 8 : 6)) section.Face(last, Vector3.Right * side, Formwork);
        float left = Mathf.Min(a, b);
        float right = Mathf.Max(a, b);
        Vector3 from = new(left, 0, Centre(extended, left));
        Vector3 to = new(right, 0, Centre(extended, right));
        Vector3 direction = to - from;
        var bay = section.At((from + to) / 2f, new Basis(Vector3.Up, -Mathf.Atan2(direction.Z, direction.X)));
        float length = direction.Length();
        Buttress(bay, extended, index, build.Proxy);
        if (build.Detailed) BayService(bay, length, extended, index);
        else bay.Box(new(0, Crest(extended) + 0.08f, -4.09f), new(length, 0.68f, 0.71f), Aggregate, false);
    }

    private static void Buttress(StructurePart bay, bool extended, int index, bool proxy)
    {
        float x = (index % 2 == 0 ? 1f : -1f) * 1.2f;
        float width = extended ? 2.65f : 3.55f;
        float top = Crest(extended);
        bay.Loft(StructurePart.Rectangle(new(x, -12, 7.5f), width, 8.5f, proxy ? 0f : 0.72f),
            StructurePart.Rectangle(new(x, top - 3.4f, 4.1f), width * 0.69f, 3.02f, proxy ? 0f : 0.59f), Formwork);
        if (extended && index % 3 == 1)
        {
            var center = new Vector3(x, top - 3.7f, 7.55f);
            var size = new Vector3(8.7f, 4.7f, 4.2f);
            if (proxy) bay.Box(center, size, Concrete);
            else bay.Block(center, size, 0.72f, Concrete);
        }
    }

    private static void BayService(StructurePart bay, float length, bool extended, int index)
    {
        float top = Crest(extended);
        float end = length * 0.5f - 1.2f;
        Guard(bay, new(-end, top, 3.36f), new(end, top, 3.36f), Zinc);
        bay.Box(new(0, top + 0.08f, -4.09f), new(length, 0.68f, 0.71f), Aggregate, false);
        bay.Box(new(-end, top - 0.43f, 4.1f), new(0.29f, 1.28f, 1.34f), Formwork, false);
        bay.Box(new(end, top - 0.43f, 4.1f), new(0.29f, 1.28f, 1.34f), Formwork, false);
        float platform = extended ? 14.6f : 10.0f;
        float face = Mathf.Lerp(9.9f, 4.15f, (platform - 3f) / (top - 3f));
        Walkway(bay.At(new(0, platform, face + 0.58f)), length - 3.6f, 1.6f);
        float x = -length * 0.22f;
        Vent(bay.At(new(0, platform + 0.35f, face - 0.13f)), extended ? 5.5f : 3.8f, 2.6f);
        if (index % 3 != 0) return;
        Ladder(bay.At(new(x, platform, face + 0.21f), new Basis(Vector3.Right, -0.17f)), top - platform, true);
        BayWaterline(bay, x, platform, face);
    }

    private static void BayWaterline(StructurePart bay, float x, float platform, float platformZ)
    {
        Gauge(bay.At(new(x, 0f, 10.45f), new Basis(Vector3.Right, -0.155f)), -3, 6);
        Ladder(bay.At(new(x + 1.4f, -2.0f, 10.96f), new Basis(Vector3.Right, -0.2f)), platform + 2.1f, false);
        Pipe(bay, new(x - 2.4f, platform + 5, platformZ - 0.83f), new(x - 2.4f, platform + 5, platformZ + 1.12f),
            new(x - 2.4f, platform + 2.2f, platformZ + 1.12f), 0.28f);
    }

    private static void Breach(StructurePart part, bool extended, int side, bool detailed)
    {
        float x = side * BreachHalfWidth;
        float top = Crest(extended);
        Vector3[] profile = Profile(extended, x);
        part.Face(profile, -Vector3.Right * side, Aggregate);
        for (int i = 0; i < (detailed ? 11 : 3); i++)
        {
            float z = -4.9f + i * (detailed ? 0.85f : 4.1f);
            Vector3 root = new(x + side * 1.2f, top - 0.9f - i % 3 * 1.7f, z);
            Vector3 tip = new(x - side * (0.3f + i % 4 * 0.22f), root.Y - 0.8f - i % 3 * 0.34f, z + 0.18f);
            part.Beam(root, tip, 0.36f, 0.55f, Aggregate, false);
            if (detailed) Rebar(part, root, tip + Vector3.Down * 1.1f, 0.12f);
        }
        if (detailed) GateEdge(part, extended, x, side);
    }

    private static void GateEdge(StructurePart part, bool extended, float x, int side)
    {
        float z = Centre(extended, x);
        float top = Crest(extended);
        part.Beam(new(x + side * 0.38f, top - 4.1f, z + 5f), new(x + side * 0.38f, 4f, z + 9.7f),
            0.23f, 0.53f, Iron, false);
        part.Box(new(x + side * 0.64f, top - 7.7f, z + 5.9f), new(1.0f, 2.33f, 0.54f), Primer, false);
        Guard(part, new(x + side * 1.2f, top, z - 4.1f), new(x + side * 1.2f, top, z + 3.5f), Zinc);
    }

    private static void ControlHouses(StructureAssembly build, bool extended)
    {
        foreach (int side in new[] { -1, 1 })
        {
            float x = HalfLength(extended) * (side > 0 ? 0.81f : -0.74f);
            var p = build.Part(side > 0 ? "EastControl" : "WestControl", new(x, Crest(extended), Centre(extended, x) - 0.65f));
            float height = extended && side > 0 ? 12.6f : 6.9f;
            p.Block(new(0, height / 2f, 0), new(12.4f, height, 9.15f), 1.0f, Formwork);
            p.Block(new(0, height - 0.16f, 0), new(13.7f, 1.12f, 10.3f), 1.15f, Concrete);
            if (extended && side > 0) Mast(p.At(new(1.2f, height + 0.4f, -1.7f)), 8.3f, 2.22f, build.Detailed);
            if (!build.Detailed) continue;
            WindowBank(p.At(new(0, height - 3.0f, 4.6f)), 9.0f, 7, 1.05f);
            Vent(p.At(new(0, 1.1f, 4.61f)), 3.2f, 2.35f);
            Ladder(p.At(new(-4.7f, 0, 4.61f)), height + 0.55f, true);
            Walkway(p.At(new(0, height - 3.5f, 5.38f)), 11.6f, 1.65f);
        }
    }
}
