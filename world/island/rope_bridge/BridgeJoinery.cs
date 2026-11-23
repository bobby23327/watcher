using Godot;
using System;

[Tool]
public partial class BridgeJoinery : RefCounted
{
    public static readonly Shader WoodShader = GD.Load<Shader>("res://world/island/rope_bridge/plank.gdshader");
    public const int PlanksPerBay = 3;
    public const float PlankThickness = 0.115f;
    public const float DeckRopeOffset = 0.4f;
    public const int PlankSeed = 42053;
    public const int PitchedPlankBay = 8;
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

    private static MeshInstance3D MeshPart(StaticBody3D parent, string id, MeshBuilder surface, Material material, bool solid)
    {
        var part = new MeshInstance3D();
        part.Name = id;
        part.Mesh = surface.Commit();
        part.MaterialOverride = material;
        parent.AddChild(part);
        if (solid)
            parent.AddChild(new CollisionShape3D { Name = id + "Contact", Shape = part.Mesh.CreateTrimeshShape() });
        return part;
    }

    public AnimatableBody3D BuildBay(int index, float length, float width)
    {
        var bay = new AnimatableBody3D();
        bay.Name = string.Format("DeckBay{0:D2}", index);
        bay.SyncToPhysics = false;
        var timber = new MeshBuilder();
        var ties = new MeshBuilder();
        var rng = new RandomNumberGenerator();
        rng.Seed = (ulong)(PlankSeed + index);
        for (int plank = 0; plank < PlanksPerBay; plank++)
        {
            Plank(timber, ties, rng, index, plank, length, width);
        }
        MeshPart(bay, "SplitOak", timber, Wood, true).AddToGroup(RainSplashes.DeckGroup);
        MeshPart(bay, "Lashings", ties, Fittings, false);
        return bay;
    }

    private void Plank(MeshBuilder timber, MeshBuilder ties, RandomNumberGenerator rng, int bay, int plank, float length, float width)
    {
        var pitch = length / PlanksPerBay;
        var gap = rng.RandfRange(0.023f, 0.052f);
        var halfW = width * 0.5f + rng.RandfRange(-0.03f, 0.052f);
        var halfD = (pitch - gap) * 0.5f;
        var offset = new Vector3(rng.RandfRange(-0.055f, 0.055f), rng.RandfRange(-0.014f, 0.006f), (plank + 0.5f) * pitch - length * 0.5f);
        var roll = rng.RandfRange(-0.009f, 0.009f);
        if (bay == PitchedPlankBay && plank == 1)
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

    public Node3D BuildLanding(Vector3 origin, Vector3 travel, Vector3 across, float width, float bearingLength)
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
            ShoreGuy(metal, foot, head, travel, side);
            SecureCables(metal, origin, foot, head, travel, side, width);
            BearingSill(sills, metal, origin + side * width * 0.34f, travel, bearingLength);
        }
        MeshPart(landing, "PairedOakBollards", timber, Posts, true);
        MeshPart(landing, "IronShoesAndBackstays", metal, Fittings, true);
        MeshPart(landing, "ShoreBearingSills", sills, Wood, true);
        return landing;
    }

    private static void SecureCables(MeshBuilder fittings, Vector3 origin, Vector3 foot, Vector3 head, Vector3 travel, Vector3 side, float width)
    {
        var carrier = origin + side * (width * DeckRopeOffset) - Vector3.Up * BridgeRopes.CarrierDepth;
        var heel = foot - travel * 0.27f + Vector3.Up * 0.10f;
        fittings.Tube(carrier, heel, BridgeRopes.FootRope, LashingTint, 9);
        fittings.Tube(heel, foot + side * 0.10f + Vector3.Up * 0.13f, BridgeRopes.FootRope, LashingTint, 9);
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

    private void ShoreGuy(MeshBuilder surface, Vector3 foot, Vector3 head, Vector3 travel, Vector3 side)
    {
        var pin = foot - travel * 0.87f + side * 0.39f;
        surface.Tube(pin - Vector3.Up * 0.12f, pin + Vector3.Up * 0.18f, 0.07f, IronTint, 7);
        var start = head - Vector3.Up * 0.21f;
        var end = pin + Vector3.Up * 0.14f;
        var bend = start.Lerp(end, 0.54f) - Vector3.Up * 0.065f;
        surface.Tube(start, bend, 0.026f, LashingTint, 7);
        surface.Tube(bend, end, 0.026f, LashingTint, 7);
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
