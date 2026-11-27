using Godot;
using System;

internal sealed class TwinReviewWater : IDisposable
{
    private const float SoundingOverrun = 0.5f;
    private readonly Node3D _bed;
    private readonly PhysicsRayQueryParameters3D _sounding;
    private float _level;

    internal TwinReviewWater(Node3D bed, SurveyBoat boat)
    {
        _bed = bed;
        _sounding = new PhysicsRayQueryParameters3D
        {
            CollisionMask = boat.CollisionMask,
            Exclude = new Godot.Collections.Array<Rid> { boat.GetRid() },
            HitFromInside = true,
        };
    }

    internal float Height(Vector2 _) => _level;

    internal void SetLevel(float level)
    {
        if (!float.IsFinite(level) || level <= _bed.GlobalPosition.Y)
            throw new ArgumentOutOfRangeException(nameof(level), "The waterline must stay above the seabed.");
        _level = level;
    }

    internal BoatWater Sample(Vector2 at) => new(_level, Depth(at), Vector2.Zero, Vector2.Zero);

    internal float Depth(Vector2 at)
    {
        // Starting at the waterline keeps the skywalk and cave roof out of a hull sounding.
        _sounding.From = new(at.X, _level, at.Y);
        _sounding.To = new(at.X, _bed.GlobalPosition.Y - SoundingOverrun, at.Y);
        using var hit = _bed.GetWorld3D().DirectSpaceState.IntersectRay(_sounding);
        if (hit.Count == 0) throw new InvalidOperationException($"The review coast has no seabed at {at}.");
        return Mathf.Max(0f, _level - hit["position"].AsVector3().Y);
    }

    public void Dispose() => _sounding.Dispose();
}
