using Godot;
using System;

internal sealed class LaunchDeckProfile
{
    private const float FootContactAllowance = 0.06f;
    private const float DeckStepAllowance = 0.20f;
    private readonly Vector3[] _floor;
    private readonly Vector3[] _rim;

    internal float Bow => _rim[0].Z;
    internal float Stern => _rim[^1].Z;
    internal float HalfBeam { get; }

    internal LaunchDeckProfile(Vector3[] floor, Vector3[] rim)
    {
        Validate(floor, allowSteps: true);
        Validate(rim, allowSteps: false);
        if (floor[0].Z != rim[0].Z || floor[^1].Z != rim[^1].Z)
            throw new ArgumentException("The launch deck and rim must cover the same stations.");
        _floor = floor;
        _rim = rim;
        foreach (var section in _rim) HalfBeam = Mathf.Max(HalfBeam, section.X);
    }

    internal Vector3 FloorAt(float z) => At(_floor, z);
    internal Vector3 RimAt(float z) => At(_rim, z);

    internal bool SupportsStance(Vector3 point)
    {
        if (point.Z < Bow || point.Z > Stern) return false;
        var section = FloorAt(point.Z);
        float clearance = point.Y - section.Y;
        return Mathf.Abs(point.X) <= section.X && clearance is >= -FootContactAllowance and <= DeckStepAllowance;
    }

    private static Vector3 At(Vector3[] sections, float z)
    {
        if (z <= sections[0].Z) return sections[0];
        for (int i = 1; i < sections.Length; i++)
        {
            Vector3 a = sections[i - 1], b = sections[i];
            if (z <= b.Z && a.Z < b.Z) return a.Lerp(b, (z - a.Z) / (b.Z - a.Z));
        }
        return sections[^1];
    }

    private static void Validate(Vector3[] sections, bool allowSteps)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if (sections.Length < 2) throw new ArgumentException("The launch needs sections from bow to stern.");
        float previous = float.NegativeInfinity;
        foreach (var section in sections)
        {
            if (!section.IsFinite() || section.X <= 0f || section.Z < previous || (!allowSteps && section.Z == previous))
                throw new ArgumentException("Launch sections must be finite positive widths ordered from bow to stern.");
            previous = section.Z;
        }
    }
}
