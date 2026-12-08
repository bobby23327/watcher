using Godot;

[Tool]
public partial class RailingChain : StaticBody3D, IWindReceiver, IEnvironmentPlayback
{
    private const int Segments = 4;
    private const float GuardRadius = 0.045f;
    private const float Travel = 0.11f;
    private const float FrequencyHz = 1.8f;
    private const float Damping = 2.4f;
    private const float GaleTravel = 0.035f;
    private HorizontalWind _wind;
    private float _windSeconds;
    public float EnvironmentRate { private get; set; } = 1;
    public void SetWind(HorizontalWind wind) => _wind = wind;
    private readonly SpanContact[] _contacts = new SpanContact[Segments];
    private FlexibleSpan _span;
    private ChainVisualBatch _batch;
    private int _spanIndex;
    private Vector3 _start;
    private Vector3 _end;
    private Vector3 _midpoint;
    private Vector3 _bend;

    internal void Assemble(Vector3 a, Vector3 b, ChainVisualBatch batch, int spanIndex)
    {
        (_start, _end) = (a, b);
        _midpoint = (a + b) * 0.5f;
        _span = new FlexibleSpan(this, Travel, FrequencyHz, Damping);
        _span.SetAnchors(a, b);
        (_batch, _spanIndex) = (batch, spanIndex);
        for (int i = 0; i < Segments; i++)
            _contacts[i] = SpanContact.CreateDrivenCapsule(_span, GuardRadius);
        // Jolt can register each capsule with its final geometry and pose on parenting.
        Refit();
        foreach (var contact in _contacts) AddChild(contact);
    }

    public override void _PhysicsProcess(double delta)
    {
        float windDelta = (float)delta * EnvironmentRate;
        _windSeconds += windDelta;
        var drift = _wind.Speed == 0f || windDelta == 0f ? Vector3.Zero :
            _wind.GustDisplacement(ToGlobal(_midpoint), _windSeconds, GaleTravel) * _wind.SwayStrength();
        if (_span.Advance((float)delta, windDelta, drift))
            Refit();
    }

    private Vector3 Point(float t, Vector3 bend) => _start.Lerp(_end, t) + bend * (4f * t * (1f - t));

    private void Refit()
    {
        var sweep = _span.Deflection(0.5f);
        float sag = Mathf.Sqrt(Linework.ChainSag * Linework.ChainSag - sweep.LengthSquared());
        var bend = sweep + Vector3.Down * sag;
        if (_bend == bend) return;
        _bend = bend;
        _batch.SetBend(_spanIndex, bend);
        var a = Point(0f, bend);
        for (int i = 0; i < Segments; i++)
        {
            var b = Point((i + 1f) / Segments, bend);
            _contacts[i].FitDrivenCapsule(a, b);
            a = b;
        }
    }
}
