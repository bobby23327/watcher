using Godot;

[Tool]
public partial class SpanContact : CollisionShape3D, IPlayerContactReceiver
{
    private const float HeightRebuildToleranceM = 0.002f;
    private CapsuleShape3D _drivenCapsule;
    private float _diameter;
    private float _publishedHeight;
    private Transform3D _publishedPose = Transform3D.Identity;
    private (Vector3 Start, Vector3 End)? _lastFit;

    public FlexibleSpan Span { private get; set; }

    public void OnPlayerContact(PlayerContact contact) => Span.Push(contact);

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
        if (_lastFit == (a, b)) return;
        _lastFit = (a, b);
        var chord = b - a;
        float length = chord.Length();
        float height = length + _diameter;
        if (Mathf.Abs(_publishedHeight - height) > HeightRebuildToleranceM)
        {
            _drivenCapsule.Height = height;
            _publishedHeight = height;
        }
        var axis = length > 0f ? chord / length : Vector3.Zero;
        var pose = ContactPose(axis, (a + b) * 0.5f);
        if (_publishedPose.IsEqualApprox(pose)) return;
        Transform = pose;
        _publishedPose = pose;
    }

    private static Transform3D ContactPose(Vector3 axis, Vector3 center)
    {
        var reference = Mathf.Abs(axis.Y) < 0.91f ? Vector3.Up : Vector3.Right;
        var x = axis.Cross(reference).Normalized();
        return new Transform3D(new Basis(x, axis, x.Cross(axis)), center);
    }
}
