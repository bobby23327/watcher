using Godot;

[Tool]
public partial class SpanContact : CollisionShape3D, IPlayerContactReceiver
{
    private const float HeightRebuildToleranceM = 0.002f;
    private CapsuleShape3D _drivenCapsule;
    private float _diameter;
    private float _publishedHeight;
    private Transform3D _publishedPose = Transform3D.Identity;

    public FlexibleSpan Span { private get; set; }

    public void OnPlayerContact(PlayerContact contact) => Span.Push(contact);

    internal static void Fit(CollisionShape3D contact, Vector3 a, Vector3 b)
    {
        var capsule = (CapsuleShape3D)contact.Shape;
        var height = a.DistanceTo(b) + capsule.Radius * 2;
        if (Mathf.Abs(capsule.Height - height) > HeightRebuildToleranceM)
            capsule.Height = height;
        var pose = ContactPose(a, b);
        if (!contact.Transform.IsEqualApprox(pose)) contact.Transform = pose;
    }

    internal static SpanContact CreateDrivenCapsule(FlexibleSpan span, float radius)
    {
        var capsule = new CapsuleShape3D { Radius = radius };
        return new SpanContact
        {
            Span = span, Shape = capsule, _drivenCapsule = capsule,
            _diameter = capsule.Radius * 2, _publishedHeight = capsule.Height
        };
    }

    internal void FitDrivenCapsule(Vector3 a, Vector3 b)
    {
        // The bridge creates and exclusively drives these capsule dimensions and local poses.
        float height = a.DistanceTo(b) + _diameter;
        if (Mathf.Abs(_publishedHeight - height) > HeightRebuildToleranceM)
        {
            _drivenCapsule.Height = height;
            _publishedHeight = height;
        }
        var pose = ContactPose(a, b);
        if (_publishedPose.IsEqualApprox(pose)) return;
        Transform = pose;
        _publishedPose = pose;
    }

    private static Transform3D ContactPose(Vector3 a, Vector3 b)
    {
        var axis = a.DirectionTo(b);
        var reference = Mathf.Abs(axis.Y) < 0.91f ? Vector3.Up : Vector3.Right;
        var x = axis.Cross(reference).Normalized();
        return new Transform3D(new Basis(x, axis, x.Cross(axis)), (a + b) * 0.5f);
    }
}
