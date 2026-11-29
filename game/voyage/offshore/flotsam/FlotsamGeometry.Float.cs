using Godot;

internal static partial class FlotsamGeometry
{
    private static readonly Color FloatPaint = new(0.85f, 0.53f, 0.31f, 0.11f);
    private static readonly Color FloatEdge = new(0.67f, 0.40f, 0.28f, 0.11f);
    private static readonly Color Rubber = new(0.24f, 0.24f, 0.19f, 0.07f);
    private static readonly Color FloatRope = new(0.56f, 0.44f, 0.29f, 0.34f);
    private static readonly Color Galvanized = new(0.51f, 0.53f, 0.46f, 0.76f);
    private static readonly Color ReflectiveTape = new(0.77f, 0.73f, 0.57f, 1f);
    private static readonly Color BrassBody = new(0.86f, 0.74f, 0.44f, 0.84f);
    private static readonly Color BrassLid = new(0.98f, 0.83f, 0.58f, 0.92f);
    private static readonly Color BronzeSeam = new(0.39f, 0.34f, 0.20f, 0.58f);

    private static ArrayMesh RetrievalFloat()
    {
        var mesh = new MeshBuilder();
        Profile(mesh, Vector3.Zero, Vector3.Right, [
            new(-1.00f, 0.17f, Rubber), new(-0.94f, 0.27f, Rubber), new(-0.81f, 0.37f, FloatEdge),
            new(-0.58f, 0.44f, FloatPaint), new(-0.51f, 0.45f, FloatPaint), new(-0.37f, 0.46f, ReflectiveTape),
            new(-0.30f, 0.47f, FloatPaint), new(0.34f, 0.47f, FloatPaint), new(0.69f, 0.40f, FloatEdge),
            new(0.88f, 0.34f, FloatPaint), new(0.96f, 0.23f, FloatEdge), new(1.00f, 0.14f, Rubber),
        ], 10);
        Profile(mesh, new(0.13f, 0.43f, 0), Vector3.Up,
            [new(-0.016f, 0.15f, Rubber), new(0.029f, 0.13f, Galvanized)], 8);
        Profile(mesh, new(-0.94f, -0.02f, 0.05f), new(-1f, -0.3f, 0.36f),
            [new(0f, 0.11f, FloatRope), new(0.21f, 0.075f, FloatRope), new(0.37f, 0.054f, FloatRope)], 6);
        Bail(mesh, EyeCenter, EyeBendRadius, EyeWireRadius, Galvanized);
        return mesh.Commit();
    }

    internal static ArrayMesh Canister()
    {
        var mesh = new MeshBuilder();
        Profile(mesh, Vector3.Zero, Vector3.Up, [
            new(-0.106f, 0.045f, BronzeSeam), new(-0.100f, 0.052f, BrassLid),
            new(-0.087f, 0.052f, BrassLid), new(-0.077f, 0.049f, BronzeSeam),
            new(0.069f, 0.049f, BrassBody), new(0.077f, 0.050f, BronzeSeam),
            new(0.083f, 0.055f, BrassLid), new(0.103f, 0.055f, BrassLid), new(0.111f, 0.049f, BrassLid),
        ], 16);
        Box(mesh, new(0f, 0.115f, 0f), new(0.042f, 0.010f, 0.024f), BronzeSeam);
        Bail(mesh, new(0f, 0.128f, 0f), 0.021f, 0.005f, BrassLid);
        for (int rib = 0; rib < 16; rib++) CanisterGripRib(mesh, rib);
        var result = mesh.Commit();
        var finish = new ShaderMaterial { Shader = Load<Shader>(Shaders + "wet_canister.gdshader") };
        finish.SetShaderParameter("brass_map", Load<Texture2D>(Materials + "brass.png"));
        result.SurfaceSetMaterial(0, finish);
        return result;
    }

    private static void CanisterGripRib(MeshBuilder mesh, int rib)
    {
        var u = Around(Vector3.Right, Vector3.Back, rib, 16);
        var v = Around(Vector3.Right, Vector3.Back, rib + 1, 16);
        var mark = (u + v).Normalized();
        var center = mark * 0.0548f + Vector3.Up * 0.092f;
        var side = new Vector3(-mark.Z, 0f, mark.X) * 0.0012f;
        mesh.Quad(center + side - Vector3.Up * 0.008f, center - side - Vector3.Up * 0.008f,
            center - side + Vector3.Up * 0.008f, center + side + Vector3.Up * 0.008f, BronzeSeam);
    }
}
