using Godot;

internal static partial class FlotsamGeometry
{
    private static readonly Color FadedEnamel = new(0.57f, 0.69f, 0.65f, 0.67f);
    private static readonly Color SteelEdge = new(0.37f, 0.44f, 0.41f, 0.88f);
    private static readonly Color SteelShadow = new(0.16f, 0.22f, 0.20f, 0.95f);
    private static readonly Color Oxide = new(0.40f, 0.255f, 0.16f, 0.92f);

    private static ArrayMesh SteelCorner()
    {
        var mesh = new MeshBuilder();
        Box(mesh, Vector3.Zero, ContainerHalfSize * 2f, FadedEnamel);
        for (int side = -1; side <= 1; side += 2)
        {
            SideRibs(mesh, side);
            EndPanel(mesh, side);
            SteelFrame(mesh, side);
        }
        Box(mesh, SteelEyeCenter - Vector3.Up * 0.055f, new(0.26f, 0.042f, 0.095f),
            new Color(0.58f, 0.43f, 0.26f, 0.76f));
        Bail(mesh, SteelEyeCenter, SteelEyeBend, SteelEyeWire, SteelEdge.Lightened(0.23f));
        return mesh.Commit();
    }

    private static void SideRibs(MeshBuilder mesh, int side)
    {
        var h = ContainerHalfSize;
        var sideFace = Vector3.Right * side;
        for (int rib = -3; rib <= 3; rib++)
        {
            var wall = new Vector3(side * (h.X + 0.002f), 0f, rib * 0.13f);
            Corrugation(mesh, wall, Vector3.Up * (h.Y - 0.052f), Vector3.Back, sideFace, 0.11f, 0.039f);
            if (side > 0)
            {
                var roof = new Vector3(0f, h.Y + 0.002f, rib * 0.13f);
                Corrugation(mesh, roof, Vector3.Right * (h.X - 0.044f), Vector3.Back, Vector3.Up, 0.11f, 0.024f);
            }
        }
    }

    private static void Corrugation(MeshBuilder mesh, Vector3 center, Vector3 run, Vector3 across, Vector3 face, float width, float depth)
    {
        var inboard = center - across * (width * 0.5f);
        var crestStart = center - across * (width * 0.21f) + face * depth;
        var crestEnd = center + across * (width * 0.22f) + face * depth;
        var outboard = center + across * (width * 0.5f);
        Fold(mesh, inboard, crestStart, run, face, FadedEnamel.Darkened(0.11f));
        Fold(mesh, crestStart, crestEnd, run, face, FadedEnamel.Lightened(0.04f));
        Fold(mesh, crestEnd, outboard, run, face, FadedEnamel.Darkened(0.05f));
    }

    private static void Fold(MeshBuilder mesh, Vector3 a, Vector3 b, Vector3 run, Vector3 face, Color tint)
    {
        if (run.Cross(b - a).Dot(face) > 0f) mesh.Quad(a - run, a + run, b + run, b - run, tint);
        else mesh.Quad(a - run, b - run, b + run, a + run, tint);
    }

    private static void EndPanel(MeshBuilder mesh, int side)
    {
        float z = side * ContainerHalfSize.Z;
        float rail = z + side * 0.028f;
        Box(mesh, new(0f, 0f, rail), new(0.028f, 1.12f, 0.022f), SteelShadow);
        for (int door = -1; door <= 1; door += 2)
        {
            float x = door * 0.37f;
            Box(mesh, new(x, 0f, rail), new(0.66f, 1.10f, 0.032f), FadedEnamel.Darkened(0.09f));
            float latch = door * 0.19f;
            Box(mesh, new(latch, 0f, rail + side * 0.026f), new(0.031f, 1.13f, 0.047f), SteelShadow);
            Box(mesh, new(latch + door * 0.084f, -0.18f, rail + side * 0.038f), new(0.19f, 0.027f, 0.034f), Oxide);
            Box(mesh, new(x + door * 0.21f, 0.28f, rail + side * 0.02f), new(0.12f, 0.064f, 0.021f),
                new Color(0.66f, 0.60f, 0.40f, 0.52f));
        }
    }

    private static void SteelFrame(MeshBuilder mesh, int side)
    {
        var h = ContainerHalfSize;
        float x = side * h.X;
        for (int face = -1; face <= 1; face += 2)
            Box(mesh, new(x, face * h.Y, 0f), new(0.066f, 0.062f, 1.07f), SteelEdge);
        for (int end = -1; end <= 1; end += 2)
        {
            float z = end * h.Z;
            Box(mesh, new(x, 0f, z), new(0.074f, 1.24f, 0.077f), SteelEdge);
            for (int face = -1; face <= 1; face += 2)
            {
                float y = face * h.Y;
                if (side > 0) Box(mesh, new(0f, y, z), new(1.49f, 0.062f, 0.072f), SteelEdge);
                Box(mesh, new(x, y, z), new(0.105f, 0.109f, 0.11f), Oxide);
                Box(mesh, new(x, y + face * 0.005f, z + end * 0.058f), new(0.063f, 0.043f, 0.009f), SteelShadow);
            }
        }
    }
}
