using Godot;
using System;

public partial class SurveyBoat
{
    internal const float MinimumBuoyRopeLength = 2.5f;
    internal const float MaximumBuoyRopeLength = 6f;
    private const float TetherStiffness = 3.6f;
    private const float TetherDamping = 2.8f;
    private const float MaximumTetherAcceleration = 3.2f;

    internal Marker3D MooringCleat { get; private set; }
    internal string TiedBuoyId { get; private set; }
    internal float BuoyRopeLength { get; private set; }
    internal float BuoyMooringTension { get; private set; }

    internal void TieToBuoy(string id, float ropeLength)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (!float.IsFinite(ropeLength) || ropeLength is < MinimumBuoyRopeLength or > MaximumBuoyRopeLength)
            throw new ArgumentOutOfRangeException(nameof(ropeLength));
        if (Mooring != BoatMooring.Free) throw new InvalidOperationException("Only a free launch can tie to a buoy.");
        TiedBuoyId = id;
        BuoyRopeLength = ropeLength;
        Mooring = BoatMooring.TiedToBuoy;
    }

    internal void ApplyBuoyTether(Vector3 ring, Vector3 ringVelocity)
    {
        if (Mooring != BoatMooring.TiedToBuoy)
            throw new InvalidOperationException("Only a buoy-moored launch has a tether force.");
        if (!ring.IsFinite() || !ringVelocity.IsFinite()) throw new ArgumentException("The buoy ring pose must be finite.");
        var cleat = MooringCleat.GlobalPosition;
        Vector2 offset = Xz(ring - cleat);
        float slackUsed = offset.Length() - BuoyRopeLength;
        if (slackUsed <= 0f)
        {
            BuoyMooringTension = 0f;
            return;
        }
        Vector2 direction = offset.Normalized();
        var cleatVelocity = LinearVelocity + AngularVelocity.Cross(cleat - ToGlobal(CenterOfMass));
        float separationRate = Xz(cleatVelocity - ringVelocity).Dot(-direction);
        float acceleration = Mathf.Clamp(slackUsed * TetherStiffness + separationRate * TetherDamping,
            0f, MaximumTetherAcceleration);
        BuoyMooringTension = acceleration / MaximumTetherAcceleration;
        // The horizontal load at the cleat lets the bow swivel while the hull rides the waves.
        ApplyForce(ToWorld(direction) * (Mass * acceleration), cleat - GlobalPosition);
    }

    private void ClearBuoyTether()
    {
        TiedBuoyId = null;
        BuoyRopeLength = 0f;
        BuoyMooringTension = 0f;
    }
}
