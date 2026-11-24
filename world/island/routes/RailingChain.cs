using Godot;

[Tool]
public partial class RailingChain : StaticBody3D, IWindReceiver, IEnvironmentPlayback
{
    private const int Segments = 4;
    private const float GuardRadius = 0.045f;
    private const float Travel = 0.11f;
    private const float FrequencyHz = 2.3f;
    private const float Damping = 4.5f;
    private const float GaleTravel = 0.035f;
    private HorizontalWind _wind;
    private float _windSeconds;
    public float EnvironmentRate { private get; set; } = 1;
    public void SetWind(HorizontalWind wind) => _wind = wind;
    private readonly SpanContact[] _contacts = new SpanContact[Segments];
    private FlexibleSpan _span;
    private MultiMesh _links;
    private Vector3 _start;
    private Vector3 _end;

    internal void Assemble(Vector3 a, Vector3 b, Mesh link, Material iron)
    {
        (_start, _end) = (a, b);
        _span = new FlexibleSpan(this, Travel, FrequencyHz, Damping);
        _span.SetAnchors(a, b);
        _links = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = link,
            InstanceCount = Mathf.Max(1, Mathf.RoundToInt(a.DistanceTo(b) / Linework.LinkPitch)) };
        AddChild(new MultiMeshInstance3D { Multimesh = _links, MaterialOverride = iron });
        for (int i = 0; i < Segments; i++)
        {
            _contacts[i] = new SpanContact { Span = _span, Shape = new CapsuleShape3D { Radius = GuardRadius } };
            AddChild(_contacts[i]);
        }
        Refit();
    }

    public override void _PhysicsProcess(double delta)
    {
        float windDelta = (float)delta * EnvironmentRate;
        _windSeconds += windDelta;
        var drift = _wind.GustDisplacement(ToGlobal((_start + _end) * 0.5f), _windSeconds, GaleTravel);
        if (_span.Advance((float)delta, windDelta, drift))
            Refit();
    }

    private Vector3 Point(float t) => Linework.SagPoint(_start, _end, t, Linework.ChainSag) + _span.Deflection(t);

    private void Refit()
    {
        for (int i = 0; i < Segments; i++)
            SpanContact.Fit(_contacts[i], Point((float)i / Segments), Point((i + 1f) / Segments));
        int count = _links.InstanceCount;
        var a = _start;
        for (int i = 0; i < count; i++)
        {
            var b = Point((i + 1f) / count);
            var along = a.DirectionTo(b);
            var width = along.Cross(Vector3.Up).Normalized();
            if (i % 2 == 0) width = width.Cross(along);
            var axes = new Basis(width, along.Cross(width), (b - a) / Linework.LinkPitch);
            _links.SetInstanceTransform(i, new Transform3D(axes, (a + b) * 0.5f));
            a = b;
        }
    }
}
