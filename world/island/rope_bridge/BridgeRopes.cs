using Godot;
using System.Collections.Generic;

[Tool]
public partial class BridgeRopes : MultiMeshInstance3D
{
    public static readonly Shader Hemp = GD.Load<Shader>("res://world/island/rope_bridge/hemp.gdshader");
    public const int SegmentsPerBayBudget = 14;
    public const int FrayBudget = 40;
    public const int RopeSides = 15;
    public const int BraidRings = 10;
    public const float HandRope = 0.038f;
    public const float FootRope = 0.043f;
    public const float HangerRope = 0.019f;
    public const float HandHeight = 1.18f;
    public const float HandrailOutset = 0.17f;
    public const float MidspanHandropeSag = 0.036f;
    public const float CarrierDepth = 0.13f;
    public const float CarrierBottom = -CarrierDepth - FootRope;
    private const float HeightRebuildTolerance = 0.002f;
    public const float FrayedSpot = 0.56f;
    private readonly record struct RiggingBay(Vector3 FootA, Vector3 HandA, Vector3 FootB, Vector3 HandB);
    private int _used;
    private int _contactIndex;
    private int _bayIndex;
    private Godot.Collections.Array<AnimatableBody3D> _deck;
    private List<CollisionShape3D>[] _contacts;
    private Transform3D _toBay;
    private MultiMeshInstance3D _hitches = new MultiMeshInstance3D();

    public void Prepare(Godot.Collections.Array<AnimatableBody3D> deck, ArrayMesh hitchMesh, Material fittings)
    {
        _deck = deck;
        int bays = deck.Count;
        _contacts = new List<CollisionShape3D>[bays];
        for (int i = 0; i < bays; i++)
            _contacts[i] = new List<CollisionShape3D>();
        MakeStrands(bays);
        MakeHitches(bays, hitchMesh, fittings);
    }

    private void MakeStrands(int bays)
    {
        var strand = new CylinderMesh();
        strand.TopRadius = 1.0f;
        strand.BottomRadius = 1.0f;
        strand.Height = 1.0f;
        strand.RadialSegments = RopeSides;
        strand.Rings = BraidRings;
        strand.CapTop = false;
        strand.CapBottom = false;
        var fibres = new ShaderMaterial();
        fibres.Shader = Hemp;
        strand.Material = fibres;
        Multimesh = new MultiMesh();
        Multimesh.TransformFormat = MultiMesh.TransformFormatEnum.Transform3D;
        Multimesh.UseCustomData = true;
        Multimesh.Mesh = strand;
        Multimesh.InstanceCount = SegmentsPerBayBudget * bays + FrayBudget;
        Multimesh.VisibleInstanceCount = 0;
    }

    private void MakeHitches(int bays, ArrayMesh hitchMesh, Material fittings)
    {
        _hitches.Name = "CloveHitches";
        _hitches.MaterialOverride = fittings;
        _hitches.Multimesh = new MultiMesh();
        _hitches.Multimesh.TransformFormat = MultiMesh.TransformFormatEnum.Transform3D;
        _hitches.Multimesh.Mesh = hitchMesh;
        _hitches.Multimesh.InstanceCount = bays * 2;
        AddChild(_hitches);
    }

    public void Refit(Vector3[] centers, Vector3[] banks, float width)
    {
        _used = 0;
        var last = centers.Length - 1;
        var breach = Mathf.Clamp(Mathf.RoundToInt(last * FrayedSpot), 1, last - 2);
        for (int i = 0; i < last; i++)
        {
            _bayIndex = i;
            _contactIndex = 0;
            _toBay = _deck[i].Transform.AffineInverse();
            for (int sign = -1; sign <= 1; sign += 2)
            {
                RiggingBay bounds = Ends(centers, banks, i, sign, width);
                bool torn = i == breach && sign > 0;
                Span(bounds, i, torn);
                Hanger(bounds, i, sign, torn);
            }
        }
        Multimesh.VisibleInstanceCount = _used;
    }

    private static RiggingBay Ends(Vector3[] centers, Vector3[] banks, int i, int side, float width)
    {
        float carrierOffset = side * width * BridgeJoinery.DeckRopeOffset;
        float railOffset = side * (width * 0.5f + HandrailOutset);
        return new RiggingBay(
            centers[i] + banks[i] * carrierOffset - Vector3.Up * CarrierDepth,
            centers[i] + banks[i] * railOffset + Vector3.Up * HandHeight,
            centers[i + 1] + banks[i + 1] * carrierOffset - Vector3.Up * CarrierDepth,
            centers[i + 1] + banks[i + 1] * railOffset + Vector3.Up * HandHeight);
    }

    private void Span(RiggingBay pins, int index, bool torn)
    {
        Cord(pins.FootA, pins.FootB, FootRope);
        if (torn)
        {
            FrayedEnd(pins.HandA, pins.HandB, 0.26f);
            FrayedEnd(pins.HandB, pins.HandA, 0.17f);
            return;
        }
        var curve = (pins.HandA + pins.HandB) * 0.5f - Vector3.Up * MidspanHandropeSag;
        Cord(pins.HandA, curve, HandRope);
        Cord(curve, pins.HandB, HandRope);
        if (index % 3 != 1)
            Cord(pins.FootA.Lerp(pins.HandA, 0.46f), pins.FootB.Lerp(pins.HandB, 0.46f), 0.014f);
    }

    private void Hanger(RiggingBay pins, int index, int side, bool torn)
    {
        Cord(pins.FootA, pins.HandA, HangerRope);
        var z = pins.HandA.DirectionTo(pins.HandB);
        var x = Vector3.Up.Cross(z).Normalized();
        var turn = new Transform3D(new Basis(x, z.Cross(x), z), pins.HandA);
        _hitches.Multimesh.SetInstanceTransform(index * 2 + (side > 0 ? 1 : 0), turn);
        if (!torn && index % 2 == (side > 0 ? 1 : 0))
            Cord(pins.FootA.Lerp(pins.HandA, 0.045f), pins.FootB.Lerp(pins.HandB, 0.81f), 0.012f);
    }

    private void FrayedEnd(Vector3 knot, Vector3 other, float fraction)
    {
        var reach = (other - knot) * fraction;
        var elbow = knot + reach * 0.52f - Vector3.Up * 0.063f;
        var torn = knot + reach - Vector3.Up * 0.31f;
        Cord(knot, elbow, HandRope);
        Cord(elbow, torn, 0.028f);
        var crosswise = reach.Normalized().Cross(Vector3.Up);
        for (int i = 0; i < 5; i++)
        {
            var tip = torn + crosswise * (i - 2) * 0.021f + reach * (0.05f + i * 0.032f) - Vector3.Up * (0.08f + 0.02f * (i % 3));
            Piece(torn, tip, 0.0055f);
        }
    }

    private void Cord(Vector3 a, Vector3 b, float radius)
    {
        Piece(a, b, radius);
        Vector3 localA = _toBay * a;
        Vector3 localB = _toBay * b;
        var contact = Contact(radius);
        var capsule = (CapsuleShape3D)contact.Shape;
        float height = localA.DistanceTo(localB) + radius * 2.0f;
        if (Mathf.Abs(capsule.Height - height) > HeightRebuildTolerance)
            capsule.Height = height;
        Vector3 axis = localA.DirectionTo(localB);
        Vector3 reference = Mathf.Abs(axis.Y) < 0.91f ? Vector3.Up : Vector3.Right;
        Vector3 x = axis.Cross(reference).Normalized();
        contact.Transform = new Transform3D(new Basis(x, axis, x.Cross(axis)), (localA + localB) * 0.5f);
    }

    private CollisionShape3D Contact(float radius)
    {
        var contacts = _contacts[_bayIndex];
        if (_contactIndex == contacts.Count)
        {
            var contact = new CollisionShape3D
            {
                Name = $"CordContact{_contactIndex:D2}",
                Shape = new CapsuleShape3D { Radius = radius }
            };
            _deck[_bayIndex].AddChild(contact);
            contacts.Add(contact);
        }
        return contacts[_contactIndex++];
    }

    private void Piece(Vector3 a, Vector3 b, float radius)
    {
        var span = b - a;
        var axis = span.Normalized();
        var anchor = Mathf.Abs(axis.Y) < 0.91f ? Vector3.Up : Vector3.Right;
        var x = axis.Cross(anchor).Normalized();
        var z = x.Cross(axis);
        var basis = new Basis(x * radius, span, z * radius);
        Multimesh.SetInstanceTransform(_used, new Transform3D(basis, (a + b) * 0.5f));
        Multimesh.SetInstanceCustomData(_used, new Color(span.Length() * 0.25f, 0, 0));
        _used += 1;
    }
}
