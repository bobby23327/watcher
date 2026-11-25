using Godot;
using System;
using System.Threading.Tasks;

public partial class WindObstacleSurveyTest : AsyncSceneTest
{
    private const int Side = 48;
    private const float CellMeters = 0.5f;
    private const float HeightTolerance = 0.01f;

    protected override Task RunTest()
    {
        var obstacles = new Node3D { Position = new Vector3(37, 4, -17), RotationDegrees = new Vector3(0, 23, 0) };
        Root.AddChild(obstacles);
        try
        {
            Populate(obstacles);
            using var atlas = WindObstacleSurvey.Bake(obstacles, Side, CellMeters);
            VerifyAtlas(atlas);
            VerifyBoundaryRejection(obstacles);
        }
        finally
        {
            obstacles.Free();
        }
        GD.Print("Wind obstacle atlas passed footprint, roof, courtyard, slope, thin-wall and boundary checks.");
        Quit();
        return Task.CompletedTask;
    }

    private static void Populate(Node3D obstacles)
    {
        var rotated = new Node3D { Position = new Vector3(-7, 0, -5), RotationDegrees = new Vector3(0, 45, 0) };
        obstacles.AddChild(rotated);
        AddBox(rotated, new Vector3(0, 2.5f, 0), new Vector3(6, 5, 2));
        AddBox(obstacles, new Vector3(-1, 5.5f, 6), new Vector3(6, 1, 3));
        AddBox(obstacles, new Vector3(-3.5f, 2.5f, 6), new Vector3(1, 5, 3));
        AddBox(obstacles, new Vector3(1.5f, 2.5f, 6), new Vector3(1, 5, 3));
        AddBox(obstacles, new Vector3(-8, 2.5f, 7), new Vector3(1, 5, 5));
        AddBox(obstacles, new Vector3(-4, 2.5f, 7), new Vector3(1, 5, 5));
        AddBox(obstacles, new Vector3(-6, 2.5f, 9), new Vector3(4, 5, 1));
        AddTriangle(obstacles, new Vector3(3, 2, -10), new Vector3(7, 6, -10), new Vector3(3, 2, -6));
        AddTriangle(obstacles, new Vector3(8.125f, 0, -1.5f), new Vector3(8.125f, 6, -1.5f), new Vector3(8.125f, 6, 3.5f));
    }

    private static void VerifyAtlas(Image atlas)
    {
        if (atlas.GetFormat() != Image.Format.Rh || atlas.GetSize() != new Vector2I(Side, Side))
            throw new InvalidOperationException("The obstacle atlas must be a square Rh texture.");
        VerifyHeight(atlas, new Vector2(-7, -5), 5, "nested rotated beam");
        VerifyHeight(atlas, new Vector2(-4.75f, -2.75f), 0, "outside the beam but inside its bounding box");
        VerifyHeight(atlas, new Vector2(-1, 6), 6, "roof above the open passage");
        VerifyHeight(atlas, new Vector2(-1, 8), 0, "outside the passage roof");
        VerifyHeight(atlas, new Vector2(-6, 7), 0, "open courtyard");
        VerifyHeight(atlas, new Vector2(-8, 7), 5, "courtyard wall");
        VerifyHeight(atlas, new Vector2(4.2f, -9.2f), 3.5f, "maximum slope height inside one cell");
        VerifyHeight(atlas, new Vector2(6.2f, -7.2f), 0, "outside the sloped triangle");
        VerifyHeight(atlas, new Vector2(8.125f, 0.25f), 6, "vertical triangle inside the column");
        VerifyHeight(atlas, new Vector2(7.625f, 0.25f), 0, "left of the thin wall");
        VerifyHeight(atlas, new Vector2(8.625f, 0.25f), 0, "right of the thin wall");
    }

    private static void VerifyBoundaryRejection(Node3D obstacles)
    {
        AddBox(obstacles, new Vector3(12, 1, 0), Vector3.One);
        try
        {
            using var atlas = WindObstacleSurvey.Bake(obstacles, Side, CellMeters);
        }
        catch (InvalidOperationException error) when (error.Message.Contains("crosses the survey boundary", StringComparison.Ordinal))
        {
            return;
        }
        throw new InvalidOperationException("The survey accepted an out-of-bounds obstacle.");
    }

    private static void VerifyHeight(Image atlas, Vector2 position, float expected, string feature)
    {
        var cell = (Vector2I)(position / CellMeters + Vector2.One * (Side * 0.5f)).Floor();
        float height = atlas.GetPixelv(cell).R;
        if (Mathf.Abs(height - expected) > HeightTolerance)
            throw new InvalidOperationException($"Expected {expected} m for {feature}, measured {height} m in {cell}.");
    }

    private static void AddBox(Node3D parent, Vector3 position, Vector3 size) =>
        parent.AddChild(new MeshInstance3D { Position = position, Mesh = new BoxMesh { Size = size } });

    private static void AddTriangle(Node3D parent, Vector3 a, Vector3 b, Vector3 c)
    {
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        surface.AddVertex(a);
        surface.AddVertex(b);
        surface.AddVertex(c);
        parent.AddChild(new MeshInstance3D { Mesh = surface.Commit() });
    }
}
