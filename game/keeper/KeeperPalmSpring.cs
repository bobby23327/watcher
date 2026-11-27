using Godot;

// Closed-form integration in skeleton space. Rotation error and angular velocity
// share the same parent-space tangent frame across the quaternion sign boundary.
internal struct KeeperPalmSpring
{
    private Transform3D _value, _previous;
    private Vector3 _velocity, _angularVelocity;
    private bool _initialized;

    internal void Reset(Transform3D pose)
    {
        _initialized = true;
        _previous = _value = pose;
        _velocity = _angularVelocity = Vector3.Zero;
    }

    internal Transform3D Follow(Transform3D target, float dt, float frequency, float damping, float response)
    {
        if (!_initialized) Reset(target);
        if (dt <= 0) return _value;
        float omega = Mathf.Tau * frequency;
        float lead = response * damping / omega;
        var linearLead = ((target.Origin - _previous.Origin) / dt).LimitLength(3) * lead;
        var rotation = target.Basis.GetRotationQuaternion();
        var spin = Log(rotation * _previous.Basis.GetRotationQuaternion().Inverse()) / dt;
        var angularLead = spin.LimitLength(8) * lead;
        var coefficients = DampedOscillator(dt, omega, damping);
        var position = Integrate(_value.Origin - target.Origin - linearLead, ref _velocity, coefficients);
        var error = Log(_value.Basis.GetRotationQuaternion() * rotation.Inverse());
        var angle = Integrate(error - angularLead, ref _angularVelocity, coefficients) + angularLead;
        _previous = target;
        _value = new(new Basis(Exp(angle) * rotation), position + target.Origin + linearLead);
        return _value;
    }

    private static Vector4 DampedOscillator(float dt, float omega, float damping)
    {
        float drag = damping * omega;
        float q = omega * omega - drag * drag;
        float sine, cosine;
        if (Mathf.Abs(q) < .0001f * omega * omega)
        {
            cosine = Mathf.Exp(-drag * dt);
            sine = dt * cosine;
        }
        else if (q > 0)
        {
            float rate = Mathf.Sqrt(q);
            float decay = Mathf.Exp(-drag * dt);
            sine = decay * Mathf.Sin(rate * dt) / rate;
            cosine = decay * Mathf.Cos(rate * dt);
        }
        else
        {
            float rate = Mathf.Sqrt(-q);
            float slow = Mathf.Exp((-drag + rate) * dt), fast = Mathf.Exp((-drag - rate) * dt);
            sine = (slow - fast) / (2 * rate);
            cosine = (slow + fast) * .5f;
        }
        return new(cosine + drag*sine, sine, -omega*omega*sine, cosine - drag*sine);
    }

    private static Vector3 Integrate(Vector3 error, ref Vector3 velocity, Vector4 factors)
    {
        var next = factors.X * error + factors.Y * velocity;
        velocity = factors.Z * error + factors.W * velocity;
        return next;
    }

    private static Vector3 Log(Quaternion rotation)
    {
        if (rotation.W < 0) rotation = -rotation;
        var axis = new Vector3(rotation.X, rotation.Y, rotation.Z);
        float length = axis.Length();
        return length < .00001f ? axis * 2 : axis * (2 * Mathf.Atan2(length, rotation.W) / length);
    }

    private static Quaternion Exp(Vector3 angle)
    {
        float length = angle.Length();
        return length < .00001f ? new Quaternion(angle.X*.5f, angle.Y*.5f, angle.Z*.5f, 1).Normalized()
            : new Quaternion(angle / length, length);
    }
}
