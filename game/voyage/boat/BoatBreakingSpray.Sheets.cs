using Godot;
using System;

public partial class BoatBreakingSpray
{
    private const int AtlasFramePixels = 128;
    private const int AtlasFrameColumns = 8;
    private const int AtlasFrameRows = 4;
    private const float ImpactLateralOffset = 0.68f;
    private const float ImpactForwardOffset = 0.70f;
    private const float ImpactSheetLifetime = 0.64f;
    private static readonly Vector2[] SheetOutline =
    [
        new(0.17f, 0f), new(0.83f, 0f), new(1f, 0.23f), new(1f, 0.89f),
        new(0.94f, 1f), new(0.06f, 1f), new(0f, 0.89f), new(0f, 0.23f),
    ];

    private readonly record struct BowImpact(Vector3 Point, float Strength);
    private BowImpact _pendingImpact;

    [Export] public Texture2D SheetFlow { get; set; }
    [Export] public Texture2D SheetPositiveLight { get; set; }
    [Export] public Texture2D SheetNegativeLight { get; set; }

    private ShaderMaterial CreateSheetMaterial(Shader shader)
    {
        var material = new ShaderMaterial { Shader = shader, RenderPriority = SprayPriority };
        material.SetShaderParameter("sheet_spray", true);
        SetSheetAtlas(material, "launch_flow", SheetFlow);
        SetSheetAtlas(material, "launch_positive", SheetPositiveLight);
        SetSheetAtlas(material, "launch_negative", SheetNegativeLight);
        return material;
    }

    private static void SetSheetAtlas(ShaderMaterial material, StringName parameter, Texture2D atlas)
    {
        if (atlas == null || atlas.GetWidth() != AtlasFrameColumns * AtlasFramePixels
                          || atlas.GetHeight() != AtlasFrameRows * AtlasFramePixels)
            throw new InvalidOperationException($"The launch sheet atlas '{parameter}' must contain 8 by 4 frames.");
        material.SetShaderParameter(parameter, atlas);
    }

    private static ArrayMesh CreateSheetMesh() => CreateSheetMesh(SheetOutline, 0.5f);

    private static ArrayMesh CreateSheetMesh(ReadOnlySpan<Vector2> outline, float centerV)
    {
        var uv = new Vector2[outline.Length + 1];
        var indices = new int[outline.Length * 3];
        uv[0] = new(0.5f, centerV);
        for (int i = 0; i < outline.Length; i++)
        {
            uv[i + 1] = outline[i];
            indices[i * 3 + 1] = i + 1;
            indices[i * 3 + 2] = (i + 1) % outline.Length + 1;
        }
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = Array.ConvertAll(uv, p => new Vector3(p.X - 0.5f, 0.5f - p.Y, 0f));
        arrays[(int)Mesh.ArrayType.Normal] = Array.ConvertAll(uv, _ => Vector3.Back);
        arrays[(int)Mesh.ArrayType.TexUV] = uv;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    internal void EmitBowImpact(Vector3 worldContact, float strength)
    {
        if (!worldContact.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldContact));
        if (!(strength >= 0f && strength <= 1f)) throw new ArgumentOutOfRangeException(nameof(strength));
        if (strength > _pendingImpact.Strength) _pendingImpact = new(worldContact, strength);
    }

    private void EmitPendingImpact(Transform3D pose, Vector2 flow, Vector2 wind, float time)
    {
        var impact = _pendingImpact;
        _pendingImpact = default;
        if (impact.Strength <= 0f) return;
        var side = (pose.Basis.X with { Y = 0f }).Normalized();
        var aft = side.Cross(Vector3.Up);
        var drift = Horizontal(flow) + WindDrift(wind);
        EmitImpactSide(pose.Origin, impact, side, aft, drift, time, port: false);
        EmitImpactSide(pose.Origin, impact, -side, aft, drift, time, port: true);
    }

    private void EmitImpactSide(Vector3 anchor, BowImpact impact, Vector3 side, Vector3 aft, Vector3 drift,
        float time, bool port)
    {
        float strength = impact.Strength;
        var point = impact.Point + side * ImpactLateralOffset - aft * ImpactForwardOffset + Vector3.Up * WaterClearance;
        var contact = new Contact(point, side, 0f, strength, port);
        var flight = Flight(contact, aft, drift, 1.3f + strength * 1.5f, 0.8f);
        var size = new Vector2(1.1f + strength, 0.9f + 1.2f * strength);
        // Both sheets share a texture axis from port to starboard. The seed mirrors the port curl.
        var across = port ? -side : side;
        var basis = new Basis(across * size.X, Vector3.Up * size.Y, flight);
        _sheets.Emit(anchor, point, basis, time, ImpactSheetLifetime, Seed(Tile.BowImpactCurl, port), Mathf.Sqrt(strength));
        EmitBeads(anchor, contact, aft, drift, time);
    }

    private void ExpireBatches(float time)
    {
        _foam.Expire(time);
        _air.Expire(time);
        _sheets.Expire(time);
    }

    private void UploadBatches()
    {
        _foam.Upload();
        _air.Upload();
        _sheets.Upload();
    }
}
