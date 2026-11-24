using Godot;

internal sealed class BreathParcel(MeshInstance3D volume)
{
    private static readonly StringName Exhale = "exhale";
    private const float FullStretchWindMps = 9f;
    private const float MaximumLateralStrain = 1.2f;
    private float _age, _life, _cold, _seed, _width;
    private Vector3 _velocity, _position, _swirl, _crosswind;
    private Basis _frame;

    internal void Clear() => volume.Visible = false;

    internal void Release(Transform3D eye, Vector3 carried, float cold, int cycle, int index)
    {
        _age = 0;
        _cold = cold;
        _crosswind = Vector3.Zero;
        _seed = Mathf.PosMod(0.37f + cycle * 0.618f + index * 0.382f, 1f);
        float turn = _seed * Mathf.Tau;
        _width = 0.88f + 0.31f * Mathf.Sin(turn + 0.8f);
        _life = 0.97f + 0.29f * _width;
        _frame = eye.Basis.Orthonormalized();
        _position = eye * new Vector3(0.047f + 0.009f * Mathf.Cos(turn), -0.138f, -0.085f);
        _swirl = _frame * new Vector3(Mathf.Cos(turn), Mathf.Sin(turn), 0);
        float pulse = Mathf.Sin(Mathf.Pi * (index + 0.5f) / PatrolBreathVapor.PuffsPerBreath);
        _velocity = carried + _frame * new Vector3(0.12f, -0.09f, -1.1f - 0.60f * pulse) + _swirl * 0.17f;
        volume.Visible = true;
    }

    internal void Advect(float delta, Vector3 wind)
    {
        if (!volume.Visible) return;
        _age += delta;
        if (_age >= _life)
        {
            Clear();
            return;
        }
        // Air entrains the plume progressively as it clears the shelter of the face.
        float mixing = Mathf.SmoothStep(0.035f, 0.70f, _age);
        var air = wind * Mathf.Lerp(0.075f, 0.65f, mixing) + Vector3.Up * 0.25f;
        var previous = _velocity;
        float retention = Mathf.Exp(-2.15f * delta);
        _velocity = air.Lerp(_velocity, retention);
        _crosswind = wind.Slide(_frame.Z).Lerp(_crosswind, retention);
        float curl = Mathf.Sin(_seed * Mathf.Tau + _age * 7.4f);
        _position += ((previous + _velocity) * 0.5f + _swirl * (0.11f * curl)) * delta;
        Draw(mixing);
    }

    private void Draw(float mixing)
    {
        float age = _age / _life;
        float radius = (0.027f + 0.215f * Mathf.Pow(age, 0.74f)) * _width;
        var radii = new Vector3(radius, radius * 0.84f, radius * 1.27f);
        var roll = new Basis(Vector3.Back, _seed * Mathf.Tau + age * 1.17f);
        var shape = (_frame * roll).ScaledLocal(radii);
        float strain = mixing * MaximumLateralStrain * Mathf.SmoothStep(0f, FullStretchWindMps, _crosswind.Length());
        volume.GlobalTransform = new Transform3D(StretchAlong(shape, _crosswind.Normalized(), strain), _position);
        float extinction = 2.2f * _cold * Mathf.SmoothStep(0f, 0.12f, age)
            * (1f - Mathf.SmoothStep(0.19f, 1f, age));
        // Spreading the same condensate over a wider parcel reduces its optical density.
        volume.SetInstanceShaderParameter(Exhale, new Vector4(age, extinction / (1f + strain), _seed, _width));
    }

    private static Basis StretchAlong(Basis shape, Vector3 direction, float strain)
    {
        Vector3 Stretch(Vector3 axis) => axis + direction * (strain * direction.Dot(axis));
        return new Basis(Stretch(shape.X), Stretch(shape.Y), Stretch(shape.Z));
    }
}
