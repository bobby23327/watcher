using Godot;
using System;

// Local weather areas can cover one harbour without reaching the opposite shore.
internal sealed class CoastalAirField : IDisposable
{
    private const int Side = 9;
    private const float WidthMeters = 2 * CoastalImpactCells.HalfExtentMeters;
    private const float SurveyHeightMeters = 2;
    private const float SampleInterval = 0.25f;
    private readonly Func<Vector3, AirConditions> _sample;
    private readonly Image _image = Image.CreateEmpty(Side, Side, false, Image.Format.Rgf);
    private readonly Vector2[] _velocities = new Vector2[Side * Side];
    private float _lastClock = float.NegativeInfinity;
    internal ImageTexture Texture { get; }
    internal float MaximumWindSpeed { get; private set; }

    internal CoastalAirField(Func<Vector3, AirConditions> sample)
    {
        _sample = sample ?? throw new ArgumentNullException(nameof(sample));
        Texture = ImageTexture.CreateFromImage(_image);
    }

    internal void Update(float clock, Transform3D coastToWorld)
    {
        if (clock >= _lastClock && clock - _lastClock < SampleInterval) return;
        _lastClock = clock;
        var worldToLocal = coastToWorld.Basis.Inverse();
        bool changed = false;
        float speedSquared = 0;
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            var local = new Vector3(GridPosition(x), SurveyHeightMeters, GridPosition(z));
            var wind = _sample(coastToWorld * local).Velocity;
            var speed = worldToLocal * new Vector3(wind.X, 0, wind.Y);
            var velocity = new Vector2(speed.X, speed.Z);
            speedSquared = Mathf.Max(speedSquared, velocity.LengthSquared());
            int index = z * Side + x;
            if (_velocities[index] == velocity) continue;
            _velocities[index] = velocity;
            _image.SetPixel(x, z, new Color(velocity.X, velocity.Y, 0, 1));
            changed = true;
        }
        if (changed) Texture.Update(_image);
        MaximumWindSpeed = Mathf.Sqrt(speedSquared);
    }

    private static float GridPosition(int cell) => (cell / (Side - 1f) - 0.5f) * WidthMeters;

    public void Dispose()
    {
        Texture.Dispose();
        _image.Dispose();
    }
}
