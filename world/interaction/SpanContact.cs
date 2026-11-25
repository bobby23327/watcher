using Godot;

[Tool]
public partial class SpanContact : CollisionShape3D, IPlayerContactReceiver
{
    public FlexibleSpan Span { private get; set; }

    public void OnPlayerContact(PlayerContact contact) => Span.Push(contact);

    internal static void Fit(CollisionShape3D contact, Vector3 a, Vector3 b)
    {
        var capsule = (CapsuleShape3D)contact.Shape;
        var height = a.DistanceTo(b) + capsule.Radius * 2;
        const float rebuildTolerance = 0.002f;
        if (Mathf.Abs(capsule.Height - height) > rebuildTolerance)
            capsule.Height = height;
        var axis = a.DirectionTo(b);
        var reference = Mathf.Abs(axis.Y) < 0.91f ? Vector3.Up : Vector3.Right;
        var x = axis.Cross(reference).Normalized();
        var pose = new Transform3D(new Basis(x, axis, x.Cross(axis)), (a + b) * 0.5f);
        if (!contact.Transform.IsEqualApprox(pose)) contact.Transform = pose;
    }
}
