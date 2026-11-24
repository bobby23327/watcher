using Godot;
using System.Collections.Generic;

[Tool]
public partial class BridgeRopes : MultiMeshInstance3D
{
    public static readonly Shader Hemp = GD.Load<Shader>("res://world/island/rope_bridge/hemp.gdshader");
    public const int SegmentsPerBayBudget = 16;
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
    private const float HandropeTravel = 0.14f;
    private const float HandropeFrequencyHz = 1.7f;
    private const float HandropeDamping = 3.8f;
    private const float GaleTravel = 0.065f;
    public const float FrayedSpot = 0.56f;
    private readonly record struct RiggingBay(Vector3 FootA, Vector3 HandA, Vector3 FootB, Vector3 HandB);
    private int _used;
    private int _contactIndex;
    private int _bayIndex;
    private Godot.Collections.Array<AnimatableBody3D> _deck;
    private List<CollisionShape3D>[] _contacts;
    private FlexibleSpan[,] _spans;
    private FlexibleSpan _otherTornEnd;
    private Transform3D _toBay;
    private MultiMeshInstance3D _hitches = new MultiMeshInstance3D();

    public void Prepare(Godot.Collections.Array<AnimatableBody3D> deck, ArrayMesh hitchMesh, Material fittings)
    {
        _deck = deck;
        int bays = deck.Count;
        _contacts = new List<CollisionShape3D>[bays];
        _spans = new FlexibleSpan[bays, 2];
        for (int i = 0; i < bays; i++)
        {
            _contacts[i] = new List<CollisionShape3D>();
            for (int side = 0; side < 2; side++)
                _spans[i, side] = NewHandrope();
        }
        _otherTornEnd = NewHandrope();
        MakeStrands(bays);
        MakeHitches(bays, hitchMesh, fittings);
    }

    private FlexibleSpan NewHandrope() => new(this, HandropeTravel, HandropeFrequencyHz, HandropeDamping);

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

    public void Refit(Vector3[] centers, Vector3[] banks, float width, float delta, HorizontalWind wind, float windSeconds, float windDelta)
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
                var drift = wind.GustDisplacement(ToGlobal((bounds.HandA + bounds.HandB) * 0.5f), windSeconds, GaleTravel);
                var flex = _spans[i, sign > 0 ? 1 : 0];
                flex.SetAnchors(bounds.HandA, bounds.HandB);
                flex.Advance(delta, windDelta, drift);
                bool torn = i == breach && sign > 0;
                if (torn)
                {
                    _otherTornEnd.SetAnchors(bounds.HandA, bounds.HandB);
                    _otherTornEnd.Advance(delta, windDelta, drift);
                }
                Span(bounds, i, torn, flex);
                Hanger(bounds, i, sign, torn, flex);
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

    private void Span(RiggingBay pins, int index, bool torn, FlexibleSpan flex)
    {
        Cord(pins.FootA, pins.FootB, FootRope);
        if (torn)
        {
            FrayedEnd(pins.HandA, pins.HandB, 0.26f, flex);
            FrayedEnd(pins.HandB, pins.HandA, 0.17f, _otherTornEnd);
            return;
        }
        FlexibleCord(pins.HandA, pins.HandB, HandRope, MidspanHandropeSag, flex);
        if (index % 3 != 1)
            FlexibleCord(pins.FootA.Lerp(pins.HandA, 0.46f), pins.FootB.Lerp(pins.HandB, 0.46f), 0.014f, 0, flex);
    }

    private void FlexibleCord(Vector3 a, Vector3 b, float radius, float sag, FlexibleSpan flex)
    {
        var middle = (a + b) * 0.5f - Vector3.Up * sag + flex.Deflection(0.5f);
        Cord(a, middle, radius, flex);
        Cord(middle, b, radius, flex);
    }

    private void Hanger(RiggingBay pins, int index, int side, bool torn, FlexibleSpan flex)
    {
        Cord(pins.FootA, pins.HandA, HangerRope);
        var z = pins.HandA.DirectionTo(pins.HandB);
        var x = Vector3.Up.Cross(z).Normalized();
        var turn = new Transform3D(new Basis(x, z.Cross(x), z), pins.HandA);
        _hitches.Multimesh.SetInstanceTransform(index * 2 + (side > 0 ? 1 : 0), turn);
        if (!torn && index % 2 == (side > 0 ? 1 : 0))
            FlexibleCord(pins.FootA.Lerp(pins.HandA, 0.045f), pins.FootB.Lerp(pins.HandB, 0.81f), 0.012f, 0, flex);
    }

    private void FrayedEnd(Vector3 knot, Vector3 other, float fraction, FlexibleSpan flex)
    {
        var reach = (other - knot) * fraction;
        var elbow = knot + reach * 0.52f - Vector3.Up * 0.063f + flex.Deflection(fraction * 0.52f);
        var torn = knot + reach - Vector3.Up * 0.31f + flex.Deflection(fraction);
        Cord(knot, elbow, HandRope, flex);
        Cord(elbow, torn, 0.028f, flex);
        var crosswise = reach.Normalized().Cross(Vector3.Up);
        for (int i = 0; i < 5; i++)
        {
            var tip = torn + crosswise * (i - 2) * 0.021f + reach * (0.05f + i * 0.032f) - Vector3.Up * (0.08f + 0.02f * (i % 3));
            Piece(torn, tip, 0.0055f);
        }
    }

    private void Cord(Vector3 a, Vector3 b, float radius, FlexibleSpan flex = null)
    {
        Piece(a, b, radius);
        SpanContact.Fit(Contact(radius, flex), _toBay * a, _toBay * b);
    }

    private CollisionShape3D Contact(float radius, FlexibleSpan flex)
    {
        var contacts = _contacts[_bayIndex];
        if (_contactIndex == contacts.Count)
        {
            CollisionShape3D contact = flex == null ? new CollisionShape3D() : new SpanContact { Span = flex };
            contact.Name = $"CordContact{_contactIndex:D2}";
            contact.Shape = new CapsuleShape3D { Radius = radius };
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
