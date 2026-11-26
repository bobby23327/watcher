using Godot;
using System;

public partial class RunoffCurtain : MeshInstance3D
{
    [Export] public Node3D Anchor { get; set; }
    [Export] public Weather WeatherSource { get; set; }
    [Export] public Vector3[] Lip { get; set; } = [];
    [Export] public float FallMeters { get; set; } = 2;
    private const int VerticalSegments = 6;
    private ShaderMaterial _sheet;
    private Vector3 _collectionPoint;
    private double _nextSample;
    private float _rainRate = -1;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Anchor);
        ArgumentNullException.ThrowIfNull(WeatherSource);
        if (Lip.Length < 2 || !float.IsFinite(FallMeters) || FallMeters <= 0)
            throw new InvalidOperationException($"{GetPath()} requires a lip and positive fall height.");
        _sheet = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/rain_surfaces/runoff_curtain.gdshader") };
        Mesh = BuildSheet();
        MaterialOverride = _sheet;
        _sheet.SetShaderParameter("fall_metres", FallMeters);
        ExtraCullMargin = FallMeters * 2;
        foreach (var point in Lip) _collectionPoint += point;
        _collectionPoint /= Lip.Length;
        WeatherSource.Wind.BindAirflowMaterial(_sheet);
        SetRain();
    }

    private ArrayMesh BuildSheet()
    {
        using var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        float span = 0;
        for (int segment = 1; segment < Lip.Length; segment++)
        {
            float width = Lip[segment].DistanceTo(Lip[segment - 1]);
            if (!float.IsFinite(width) || width <= 0) throw new InvalidOperationException("Degenerate runoff edge.");
            AddStrip(tool, Lip[segment - 1], Lip[segment], span, width);
            span += width;
        }
        return tool.Commit();
    }

    private void AddStrip(SurfaceTool tool, Vector3 start, Vector3 end, float offset, float width)
    {
        for (int row = 0; row < VerticalSegments; row++)
        {
            float top = (float)row / VerticalSegments, bottom = (float)(row + 1) / VerticalSegments;
            Vertex(tool, start, offset, top);
            Vertex(tool, end, offset + width, top);
            Vertex(tool, start, offset, bottom);
            Vertex(tool, start, offset, bottom);
            Vertex(tool, end, offset + width, top);
            Vertex(tool, end, offset + width, bottom);
        }
    }

    private void Vertex(SurfaceTool tool, Vector3 lip, float along, float drop)
    {
        tool.SetNormal(Vector3.Forward);
        tool.SetUV(new Vector2(along, drop));
        tool.AddVertex(lip + Vector3.Down * FallMeters * drop);
    }

    private void SetRain()
    {
        if (GlobalTransform != Anchor.GlobalTransform) GlobalTransform = Anchor.GlobalTransform;
        float rain = WeatherSource.RainRateAt(Anchor.ToGlobal(_collectionPoint));
        if (_rainRate == rain) return;
        _rainRate = rain;
        Visible = rain > 4;
        if (Visible) _sheet.SetShaderParameter("runoff_volume", Mathf.SmoothStep(4, 55, rain));
    }

    public override void _Process(double delta)
    {
        _nextSample -= delta;
        if (_nextSample > 0) return;
        _nextSample = 0.12;
        SetRain();
    }

    public override void _ExitTree()
    {
        WeatherSource.Wind.UnbindAirflowMaterial(_sheet);
        _collectionPoint = Vector3.Zero;
        _rainRate = -1;
        RequestReady();
    }
}
