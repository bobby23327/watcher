using Godot;
using Watcher.Domain.Bridges;
using System;
using System.Collections.Generic;

[Tool]
public partial class BridgeJoinery : RefCounted
{
    public static readonly Shader WoodShader = GD.Load<Shader>("res://world/island/rope_bridge/plank.gdshader");
    public const int PlanksPerBay = 3;
    public const float PlankThickness = 0.115f;
    public const float DeckRopeOffset = 0.4f;
    public const int PlankSeed = 42053;
    public static readonly Color LashingTint = new Color("#94826a");
    public static readonly Color IronTint = new Color("#475054");
    public static readonly Color BronzeTint = new Color("#797052");
    public ShaderMaterial Wood = new ShaderMaterial();
    public ShaderMaterial Posts = new ShaderMaterial();
    public StandardMaterial3D Fittings = new StandardMaterial3D();

    public BridgeJoinery()
    {
        Wood.Shader = WoodShader;
        Posts.Shader = WoodShader;
        Posts.SetShaderParameter("vertical_grain", true);
        Fittings.VertexColorUseAsAlbedo = true;
        Fittings.VertexColorIsSrgb = true;
        Fittings.Roughness = 0.79f;
    }

    private static MeshInstance3D MeshPart(Node3D parent, string id, MeshBuilder surface, Material material)
    {
        var part = new MeshInstance3D();
        part.Name = id;
        part.Mesh = surface.Commit();
        part.MaterialOverride = material;
        parent.AddChild(part);
        return part;
    }

    private static void SolidPart(StaticBody3D parent, string id, MeshBuilder surface, Material material)
    {
        var part = MeshPart(parent, id, surface, material);
        parent.AddChild(new CollisionShape3D { Name = id + "Contact", Shape = part.Mesh.CreateTrimeshShape() });
    }

    internal BridgeDeckBay BuildBay(CoastalRopeBridge bridge, int index, float length, float width, bool suspended,
        BridgeCondition condition, BridgeDeckVisuals visuals)
    {
        var bay = new BridgeDeckBay { Name = $"DeckBay{index:D2}" };
        bay.Configure(bridge, length, width, suspended);
        using var rng = new RandomNumberGenerator { Seed = (ulong)(PlankSeed + index) };
        float pitch = length / PlanksPerBay;
        for (int i = 0; i < PlanksPerBay; i++)
            AddBoard(bay, rng, index, i, pitch, width, condition.IsWorn(new(index, i)), visuals);
        return bay;
    }

    private void AddBoard(BridgeDeckBay bay, RandomNumberGenerator rng, int index, int plank, float pitch, float width,
        bool worn, BridgeDeckVisuals visuals)
    {
        var rest = Vector3.Back * ((plank + 0.5f - PlanksPerBay * 0.5f) * pitch);
        using var timber = new MeshBuilder();
        using var ties = new MeshBuilder();
        Plank(timber, ties, rng, pitch, width, worn);
        float compliance = rng.RandfRange(0.48f, 0.90f);
        float lean = rng.RandfRange(-1f, 1f);
        if (visuals != null)
        {
            bay.AddBoard(plank, rest, compliance, lean, null);
            // The section owns the final renderer mesh for both materials.
            using var wood = timber.CommitToArrays();
            using var fittings = ties.CommitToArrays();
            visuals.AddBoard(index, plank, rest, wood, fittings);
            return;
        }
        var pivot = BuildBoardParts(plank, rest, width, timber, ties);
        bay.AddBoard(plank, rest, compliance, lean, pivot);
    }

    private Node3D BuildBoardParts(int plank, Vector3 rest, float width, MeshBuilder timber, MeshBuilder ties)
    {
        var pivot = new Node3D { Name = $"Plank{plank:D2}", Position = rest };
        var deck = MeshPart(pivot, "SplitOak", timber, Wood);
        deck.AddToGroup(RainSplashes.DeckGroup);
        deck.SetInstanceShaderParameter("deck_half_width", width * 0.5f);
        MeshPart(pivot, "Lashings", ties, Fittings);
        return pivot;
    }

    private void Plank(MeshBuilder timber, MeshBuilder ties, RandomNumberGenerator rng, float pitch, float width, bool pitched)
    {
        var gap = rng.RandfRange(0.023f, 0.052f);
        var halfW = width * 0.5f + rng.RandfRange(-0.03f, 0.052f);
        var halfD = (pitch - gap) * 0.5f;
        var offset = new Vector3(rng.RandfRange(-0.055f, 0.055f), rng.RandfRange(-0.014f, 0.006f), 0f);
        var roll = rng.RandfRange(-0.009f, 0.009f);
        if (pitched)
        {
            roll = 0.067f;
            halfD *= 0.84f;
        }
        var pose = new Transform3D(new Basis(Vector3.Back, roll), offset);
        var tint = new Color(rng.Randf(), rng.RandfRange(0.08f, 0.99f), 1);
        var outline = CleftOutline(halfW, halfD, rng);
        CarveTimber(timber, outline, pose, tint);
        for (int side = -1; side <= 1; side += 2)
            Binding(ties, pose, side * width * DeckRopeOffset, halfD);
    }

    private Vector2[] CleftOutline(float w, float d, RandomNumberGenerator rng)
    {
        var nickL = rng.RandfRange(0.04f, 0.24f);
        var nickR = rng.RandfRange(0.03f, 0.16f);
        return new Vector2[]
        {
            new Vector2(-w + 0.032f, -d),
            new Vector2(w - 0.078f, -d),
            new Vector2(w, -d + 0.018f),
            new Vector2(w - 0.008f, d * 0.03f),
            new Vector2(w - nickR, d * 0.24f),
            new Vector2(w + 0.006f, d * 0.26f),
            new Vector2(w - 0.018f, d - 0.026f),
            new Vector2(w - 0.055f, d),
            new Vector2(-w + 0.066f, d),
            new Vector2(-w + 0.007f, d - 0.025f),
            new Vector2(-w - 0.023f, -d * 0.12f),
            new Vector2(-w + nickL, -d * 0.31f),
            new Vector2(-w + 0.004f, -d * 0.37f),
            new Vector2(-w, -d + 0.024f)
        };
    }

    private void CarveTimber(MeshBuilder surface, Vector2[] outline, Transform3D pose, Color color)
    {
        var triangles = Geometry2D.TriangulatePolygon(outline);
        if (triangles.Length < 3)
            throw new InvalidOperationException("Splintered plank must be a simple closed polygon.");
        for (int i = 0; i < triangles.Length; i += 3)
        {
            var a = outline[triangles[i]];
            var b = outline[triangles[i + 1]];
            var c = outline[triangles[i + 2]];
            surface.Triangle(Point(pose, a), Point(pose, c), Point(pose, b), color);
            surface.Triangle(Point(pose, a, -PlankThickness), Point(pose, b, -PlankThickness), Point(pose, c, -PlankThickness), color);
        }
        for (int i = 0; i < outline.Length; i++)
        {
            BevelEdge(surface, pose, outline[i], outline[(i + 1) % outline.Length], color);
        }
    }

    private Vector3 Point(Transform3D pose, Vector2 xy, float height = 0.0f)
    {
        return pose * new Vector3(xy.X, height, xy.Y);
    }

    private void BevelEdge(MeshBuilder surface, Transform3D pose, Vector2 a, Vector2 b, Color color)
    {
        var edgeA = new Vector2(a.X * 1.006f, a.Y * 1.035f);
        var edgeB = new Vector2(b.X * 1.006f, b.Y * 1.035f);
        surface.Quad(Point(pose, a), Point(pose, b), Point(pose, edgeB, -0.011f), Point(pose, edgeA, -0.011f), color);
        surface.Quad(Point(pose, edgeA, -0.011f), Point(pose, edgeB, -0.011f), Point(pose, b, -PlankThickness), Point(pose, a, -PlankThickness), color);
    }

    private static void Binding(MeshBuilder surface, Transform3D pose, float cableX, float halfDepth)
    {
        const float turnSpacing = 0.022f;
        const float cordRadius = 0.01f;
        for (int turn = -1; turn <= 1; turn += 2)
        {
            float x = cableX + turn * turnSpacing;
            float boardX = x - pose.Origin.X;
            var front = pose * new Vector3(boardX - 0.031f, 0.009f, -halfDepth);
            var back = pose * new Vector3(boardX + 0.031f, 0.009f, halfDepth);
            var lowerFront = new Vector3(x - 0.020f, BridgeRopes.CarrierBottom, front.Z - cordRadius);
            var lowerBack = new Vector3(x + 0.020f, BridgeRopes.CarrierBottom, back.Z + cordRadius);
            surface.Tube(front, back, cordRadius, LashingTint, 6);
            surface.Tube(back, lowerBack, cordRadius, LashingTint, 6);
            surface.Tube(lowerBack, lowerFront, cordRadius, LashingTint, 6);
            surface.Tube(lowerFront, front, cordRadius, LashingTint, 6);
        }
    }

    internal Node3D BuildLanding(Vector3 origin, Vector3 travel, Vector3 across, float width, float bearingLength,
        List<BridgeRigVisuals.ShoreCord> cords)
    {
        var landing = new StaticBody3D();
        var timber = new MeshBuilder();
        var metal = new MeshBuilder();
        var sills = new MeshBuilder();
        for (int sign = -1; sign <= 1; sign += 2)
        {
            var side = across * sign;
            var foot = origin + side * (width * 0.5f + 0.08f);
            var head = foot + Vector3.Up * 1.43f + side * 0.11f;
            timber.Tube(foot - Vector3.Up * 0.33f, head, 0.12f, new Color(0.2f, 0.66f, 1), 7);
            Chocks(metal, foot, head, travel, side);
            AddShoreGuy(metal, foot, head, travel, side, cords);
            AddCarrierLead(cords, origin, foot, travel, side, width);
            WrapHandrope(metal, foot, head, travel, side);
            BearingSill(sills, metal, origin + side * width * 0.34f, travel, bearingLength);
        }
        SolidPart(landing, "PairedOakBollards", timber, Posts);
        SolidPart(landing, "IronShoesAndBackstays", metal, Fittings);
        SolidPart(landing, "ShoreBearingSills", sills, Wood);
        return landing;
    }

    private static void AddCarrierLead(List<BridgeRigVisuals.ShoreCord> cords, Vector3 origin, Vector3 foot,
        Vector3 travel, Vector3 side, float width)
    {
        var start = origin + side * (width * DeckRopeOffset) - Vector3.Up * BridgeRopes.CarrierDepth;
        var end = foot + side * 0.10f + Vector3.Up * 0.13f;
        var heel = foot - travel * 0.27f + Vector3.Up * 0.10f;
        cords.Add(new BridgeRigVisuals.ShoreCord(start, end, heel - (start + end) * 0.5f, BridgeRopes.FootRope));
    }

    private static void WrapHandrope(MeshBuilder fittings, Vector3 foot, Vector3 head, Vector3 travel, Vector3 side)
    {
        var belay = foot.Lerp(head, BridgeRopes.HandHeight / (head.Y - foot.Y));
        const int segments = 25;
        Vector3 turn = belay + travel * 0.12f;
        for (int i = 1; i <= segments; i++)
        {
            float fraction = (float)i / segments;
            float angle = Mathf.Tau * 2.25f * fraction;
            Vector3 next = belay + 0.12f * (travel * Mathf.Cos(angle) + side * Mathf.Sin(angle)) - Vector3.Up * (0.14f * fraction);
            fittings.Tube(turn, next, 0.026f, LashingTint, 7);
            turn = next;
        }
    }

    private void BearingSill(MeshBuilder sills, MeshBuilder metal, Vector3 foot, Vector3 travel, float length)
    {
        var start = foot - travel * 0.26f - Vector3.Up * 0.19f;
        var end = foot + travel * length - Vector3.Up * 0.19f;
        sills.Tube(start, end, 0.1f, new Color(0.7f, 0.21f, 1), 5);
        var pin = foot + travel * 0.12f;
        metal.Tube(pin + Vector3.Up * 0.009f, pin + Vector3.Up * 0.024f, 0.038f, IronTint, 6);
    }

    private void Chocks(MeshBuilder surface, Vector3 foot, Vector3 head, Vector3 travel, Vector3 side)
    {
        foreach (float ringHeight in new[] { 0.1f, 0.75f, 0.86f, 0.92f })
        {
            var at = foot.Lerp(head, ringHeight);
            surface.Tube(at - Vector3.Up * 0.033f, at + Vector3.Up * 0.033f, 0.129f, IronTint, 8);
        }
        var bolt = foot.Lerp(head, 0.78f);
        surface.Tube(bolt - travel * 0.152f, bolt + travel * 0.15f, 0.032f, BronzeTint, 6);
        surface.Tube(foot - side * 0.065f, foot + side * 0.066f, 0.149f, IronTint, 6);
    }

    private static void AddShoreGuy(MeshBuilder surface, Vector3 foot, Vector3 head, Vector3 travel, Vector3 side,
        List<BridgeRigVisuals.ShoreCord> cords)
    {
        var pin = foot - travel * 0.87f + side * 0.39f;
        surface.Tube(pin - Vector3.Up * 0.12f, pin + Vector3.Up * 0.18f, 0.07f, IronTint, 7);
        var start = head - Vector3.Up * 0.21f;
        var end = pin + Vector3.Up * 0.14f;
        cords.Add(new BridgeRigVisuals.ShoreCord(start, end, Vector3.Down * 0.065f, 0.026f));
    }

    public ArrayMesh MakeHitch()
    {
        var hemp = new MeshBuilder();
        const int turnCount = 3;
        const int arcsPerTurn = 9;
        for (int i = 0; i < turnCount * arcsPerTurn; i++)
        {
            var run = (float)i / arcsPerTurn;
            hemp.Tube(Coil(run), Coil(run + 1.0f / arcsPerTurn), 0.01f, LashingTint, 5);
        }
        var crossing = new Vector3(0.041f, 0.009f, 0.034f);
        hemp.Tube(Coil(turnCount), crossing, 0.013f, LashingTint, 6);
        hemp.Tube(crossing, new Vector3(0.044f, -0.076f, -0.035f), 0.01f, LashingTint, 5);
        return hemp.Commit();
    }

    private Vector3 Coil(float run)
    {
        var angle = Mathf.Tau * run;
        return new Vector3(Mathf.Cos(angle) * 0.04f, Mathf.Sin(angle) * 0.04f, (run - 1.5f) * 0.019f);
    }
}
