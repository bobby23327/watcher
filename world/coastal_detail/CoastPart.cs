using Godot;
using System;
using System.Collections.Generic;

internal sealed class CoastPart
{
    private const float FractureReach = 0.19f, MinLip = 0.048f, MaxLip = 0.58f;
    public DetailInput Input { get; private set; }
    public Aabb Bounds { get; private set; }
    public readonly bool MeshModified;
    public List<DetailFace> Faces => _faces ??= ReadFaces(joints: Input.Role == CoastRole.Steel);
    public List<DetailFace> Coating => _coating ??= Input.Role == CoastRole.Steel ? ReadFaces(joints: false) : new();
    public CoastGround Caps => Input.Role is CoastRole.Piles or CoastRole.Steel ? null : _caps ??= new(Faces);
    public ulong ShapeStamp => _shapeStamp ??= Stamp(Faces, Stamp(Coating, DetailStamp.Offset));
    private List<DetailFace> _faces, _coating;
    private CoastGround _caps;
    private ulong? _shapeStamp;
    public Node3D Output;
    public ulong OutputStamp;

    public CoastPart(DetailInput input, bool meshModified)
    {
        Input = input;
        Bounds = input.Bounds;
        MeshModified = meshModified;
    }

    private List<DetailFace> ReadFaces(bool joints)
    {
        var geometry = Input.Role == CoastRole.Steel ? Input with { Pose = Transform3D.Identity } : Input;
        return geometry.Faces(joints ? Input.JointFinishes : Input.Finish);
    }

    public bool MoveSteel(DetailInput input)
    {
        if (Input.Role != CoastRole.Steel || Input with { Pose = input.Pose } != input) return false;
        Input = input;
        Bounds = input.Bounds;
        if (Output != null) Output.Transform = input.Pose;
        return true;
    }

    private static ulong Stamp(List<DetailFace> faces, ulong stamp)
    {
        foreach (var f in faces)
        {
            stamp = DetailStamp.Point(stamp, f.A);
            stamp = DetailStamp.Point(stamp, f.B);
            stamp = DetailStamp.Point(stamp, f.C);
        }
        return stamp;
    }

    public Node3D Generate(List<CoastPart> grounds, CoastPalette palette, int seed, float tide, Predicate<Vector3> reserved)
    {
        var output = new DetailOutput();
        var random = new Random(seed);
        switch (Input.Role)
        {
            case CoastRole.Basalt: Fractures(output, random, reserved); break;
            case CoastRole.Steel: SteelJoints.Build(Faces, Coating, output, random); break;
            case CoastRole.Piles: PileGrowth.Build(Faces, output, random, tide); break;
            default:
                var dress = new ContactDress(p => GroundAt(grounds, p), Caps, output, random, Input.Role, reserved);
                dress.Build(Faces);
                break;
        }
        return output.Build(palette);
    }

    private static float GroundAt(List<CoastPart> supports, Vector3 p)
    {
        float height = float.NegativeInfinity;
        foreach (var ground in supports) height = Mathf.Max(height, ground.Caps.Height(p));
        return height;
    }

    private void Fractures(DetailOutput output, Random random, Predicate<Vector3> reserved)
    {
        foreach (var face in Faces)
        {
            if (face.Normal.Y < 0.91f || random.NextSingle() > 0.34f) continue;
            Edge(face.A, face.B, face.C, output, random, reserved);
            Edge(face.B, face.C, face.A, output, random, reserved);
            Edge(face.C, face.A, face.B, output, random, reserved);
        }
    }

    private void Edge(Vector3 a, Vector3 b, Vector3 opposite, DetailOutput output, Random random, Predicate<Vector3> reserved)
    {
        var edge = a.Lerp(b, 0.25f + 0.5f * random.NextSingle());
        var inward = (b - a).Cross(Vector3.Up).Normalized();
        if (inward.Dot(opposite - edge) < 0) inward = -inward;
        float rise = Caps.Height(edge - inward * FractureReach) - edge.Y;
        if (rise < MinLip || rise > MaxLip) return;
        int pieces = random.Next(3, 8);
        for (int i = 0; i < pieces; i++)
        {
            var p = edge + (b - a) * (random.NextSingle() - 0.5f) * 0.33f + inward * (0.025f + 0.07f * random.NextSingle());
            float y = Caps.Height(p);
            if (!float.IsFinite(y) || Mathf.Abs(y - edge.Y) > 0.07f) continue;
            float size = 0.022f + 0.047f * random.NextSingle();
            var kind = i % 2 == 0 ? Sculpture.Gravel : Sculpture.Shale;
            if (y > 2.2f && rise > 0.17f && i == 0) kind = Sculpture.Moss;
            float turn = random.NextSingle() * Mathf.Tau;
            p.Y = y;
            if (reserved?.Invoke(p) != true)
                output.Place(kind, p, Vector3.Up, new(size * 1.43f, size, size), turn);
        }
    }
}

internal static class DetailStamp
{
    public const ulong Offset = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;
    public static ulong Mix(ulong stamp, ulong value) => unchecked((stamp ^ value) * Prime);
    public static ulong Point(ulong h, Vector3 p) => Mix(Mix(Mix(h, BitConverter.SingleToUInt32Bits(p.X)),
        BitConverter.SingleToUInt32Bits(p.Y)), BitConverter.SingleToUInt32Bits(p.Z));
    public static ulong Text(string s)
    {
        ulong h = Offset;
        foreach (char c in s) h = Mix(h, c);
        return h;
    }
}
