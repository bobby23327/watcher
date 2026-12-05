using Godot;
using System.Collections.Generic;
using System.IO;

internal sealed class IslandHlodProxy
{
    private static readonly StringName ProgressUniform = "hlod_progress";
    private readonly Node3D _geometry;
    private readonly Node3D _dither;
    private readonly Node3D _marker;
    private readonly GeometryInstance3D[] _fadingGeometry;
    private bool _steady = true;
    private bool _fading;
    private bool _showMarker;
    private float? _coverage;

    internal IslandHlodProxy(Node3D root, IslandVisualTier tier)
    {
        _geometry = RequireBranch(root, "Geometry");
        _dither = RequireBranch(root, "Dither");
        _marker = root.GetNodeOrNull<Node3D>("Marker");
        if (tier == IslandVisualTier.Far) RequireBranch(root, "ReflectionHull");
        using var bodies = (Godot.Collections.Array)root.FindChildren("*", "CollisionObject3D", true, false);
        if (bodies.Count != 0)
            throw new InvalidDataException($"Visual proxy {root.SceneFilePath} contains collision bodies.");
        _fadingGeometry = FindDraws(_dither);
        if (_fadingGeometry.Length == 0 || FindDraws(_geometry).Length != _fadingGeometry.Length)
            throw new InvalidDataException($"Visual proxy {root.SceneFilePath} requires matching steady and dither geometry.");
        _geometry.Show();
        _dither.Hide();
        _showMarker = _marker?.Visible == true;
    }

    internal void Present(bool steady, bool fading, bool marker, float middleCoverage)
    {
        if (_steady != steady) _geometry.Visible = _steady = steady;
        if (_marker != null && _showMarker != marker) _marker.Visible = _showMarker = marker;
        if (fading && _coverage != middleCoverage)
        {
            _coverage = middleCoverage;
            foreach (var mesh in _fadingGeometry) mesh.SetInstanceShaderParameter(ProgressUniform, middleCoverage);
        }
        if (_fading != fading) _dither.Visible = _fading = fading;
    }

    private static Node3D RequireBranch(Node3D root, string name) =>
        root.GetNodeOrNull<Node3D>(name)
        ?? throw new InvalidDataException($"Visual proxy {root.SceneFilePath} needs a {name} branch.");

    private static GeometryInstance3D[] FindDraws(Node3D branch)
    {
        var meshes = new List<GeometryInstance3D>();
        using var matches = (Godot.Collections.Array)branch.FindChildren("*", "GeometryInstance3D", true, false);
        foreach (var mesh in matches) meshes.Add((GeometryInstance3D)mesh.AsGodotObject());
        return [.. meshes];
    }
}
