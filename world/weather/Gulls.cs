using Godot;

[Tool]
public partial class Gulls : MultiMeshInstance3D, IEnvironmentPlayback
{
    public float EnvironmentRate { private get; set; } = 1;
    public const int FlockSize = 32;
    public static readonly Color SeaIvory = new Color(0.79f, 0.82f, 0.8f);
    public static readonly Color WingGrey = new Color(0.52f, 0.59f, 0.63f);
    public static readonly Color Wingtip = new Color(0.09f, 0.12f, 0.15f);
    public static readonly Shader GullMaterial = GD.Load<Shader>("res://world/weather/gull.gdshader");
    public const float MigrationDistance = 90.0f;
    private float _flightTime = 0.0f;
    private float _departure = 0.0f;

    public override void _Ready()
    {
        var flock = new MultiMesh();
        flock.TransformFormat = MultiMesh.TransformFormatEnum.Transform3D;
        flock.UseCustomData = true;
        flock.Mesh = BuildGull();
        flock.InstanceCount = FlockSize;
        for (int index = 0; index < FlockSize; index++)
        {
            flock.SetInstanceCustomData(index, new Color(index * 0.618f % 1.0f, index * 0.347f % 1.0f, 0.0f));
        }
        Multimesh = flock;
        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        CustomAabb = new Aabb(new Vector3(-60, -5, -45), new Vector3(120, 78, 195));
        UpdateFlock();
    }

    public void SetDeparture(float weight)
    {
        _departure = weight;
        Visible = weight < 0.99f;
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds * EnvironmentRate;
        if (Visible)
        {
            _flightTime += delta;
            UpdateFlock();
        }
    }

    private void UpdateFlock()
    {
        for (int index = 0; index < FlockSize; index++)
        {
            var phase = index * 2.39996f + _flightTime * (0.09f + 0.045f * Mathf.Sin(index * 45.3f));
            var radius = 18.0f + 12.0f * Mathf.Sin(index * 8.96f);
            var orbit = new Vector3(radius * Mathf.Cos(phase) - 3.0f, 0.0f, radius * 0.73f * Mathf.Sin(phase) - 8.0f);
            orbit.Y = 26.0f + 8.0f * Mathf.Sin(index * 21.7f) + 2.2f * Mathf.Sin(phase * 2.0f);
            orbit.Z += _departure * MigrationDistance;
            var heading = new Basis(Vector3.Up, Mathf.Atan2(-Mathf.Sin(phase), 0.73f * Mathf.Cos(phase)));
            var bank = new Basis(Vector3.Forward, 0.22f + 0.16f * Mathf.Sin(phase));
            Multimesh.SetInstanceTransform(index, new Transform3D(heading * bank, orbit));
        }
    }

    private ArrayMesh BuildGull()
    {
        var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        foreach (float side in new Godot.Collections.Array<float> { -1.0f, 1.0f })
        {
            AddWing(surface, side);
            AddTriangle(surface, new Vector3(0, 0, 0.32f), new Vector3(0.11f * side, 0.035f, 0), new Vector3(0, 0.04f, -0.3f), SeaIvory);
            AddTriangle(surface, new Vector3(0, 0.04f, -0.3f), new Vector3(0.11f * side, 0.035f, 0), new Vector3(0.14f * side, 0.03f, -0.42f), WingGrey);
        }
        var material = new ShaderMaterial();
        material.Shader = GullMaterial;
        surface.SetMaterial(material);
        surface.GenerateNormals();
        return surface.Commit();
    }

    private void AddWing(SurfaceTool surface, float side)
    {
        var root = new Vector3(0, 0.04f, 0.13f);
        var back = new Vector3(0.05f * side, 0.015f, -0.11f);
        var wrist = new Vector3(0.52f * side, 0.14f, 0.08f);
        var elbow = new Vector3(0.48f * side, 0.115f, -0.2f);
        var tip = new Vector3(0.99f * side, 0.02f, -0.27f);
        AddTriangle(surface, root, back, wrist, SeaIvory);
        AddTriangle(surface, back, elbow, wrist, WingGrey);
        AddTriangle(surface, elbow, tip, wrist, Wingtip);
    }

    private void AddTriangle(SurfaceTool surface, Vector3 a, Vector3 b, Vector3 c, Color tint)
    {
        foreach (Vector3 point in new Godot.Collections.Array<Vector3> { a, b, c })
        {
            surface.SetColor(tint);
            surface.AddVertex(point);
        }
    }
}
