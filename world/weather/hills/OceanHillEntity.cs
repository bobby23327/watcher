using Godot;
using System;
using System.Runtime.InteropServices;

public enum OceanHillArchetype { Plateau, Ridge, Knoll, Valley }

internal readonly record struct OceanHillPhase(double Drift, double Breath)
{
    internal void Validate()
    {
        if (!(double.IsFinite(Drift) && Drift >= 0 && double.IsFinite(Breath) && Breath >= 0))
            throw new ArgumentOutOfRangeException(nameof(OceanHillPhase));
    }
}

// Three std430 vec4 slots; the shader also receives the physical drift for diagnostics.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct OceanHillEntity(Vector4 Data0, Vector4 Data1, Vector4 Data2)
{
    internal Vector2 Center => new(Data0.X, Data0.Y);
    internal float Amplitude => Data1.Z;
    internal float Radius => Data2.X / 1.25f;
    internal float Shape => 1.2f * (3f - Data1.W);
    internal OceanHillArchetype Archetype => (OceanHillArchetype)(int)Data2.Y;

    internal OceanHillEntity WithAmplitude(float gain) => new(Data0, Data1 with { Z = Amplitude * gain }, Data2);

    internal float SupportAlong(Vector2 axis)
    {
        float u = (Data1.X * axis.X + Data1.Y * axis.Y) / Data0.Z;
        float v = (-Data1.Y * axis.X + Data1.X * axis.Y) / Data0.W;
        return Mathf.Sqrt(u * u + v * v);
    }

    internal float MeanOverTile() =>
        Mathf.Pi * Amplitude * (0.25f + 0.05f * Shape) /
        (Data0.Z * Data0.W * OceanHillSystem.DomainMeters * OceanHillSystem.DomainMeters);

    internal float MaximumGradient(float minimumRadius = 0f)
    {
        if (minimumRadius >= 1f) return 0f;
        // Critical radius of 2r(1-r²)²[(3-b)+4br²], including the b=0 cubic.
        float a = 3f - Shape, b = 4f * Shape, c = 5f * a - 3f * b;
        float peak = 2f * a / (Mathf.Sqrt(c * c + 28f * b * a) + c);
        float t = Mathf.Max(peak, minimumRadius * minimumRadius);
        float derivative = 2f * Mathf.Sqrt(t) * (1f - t) * (1f - t) * (a + b * t);
        return Mathf.Abs(Amplitude) * Mathf.Max(Data0.Z, Data0.W) * derivative;
    }
}

public readonly record struct OceanHillEvent(int Id, Vector2 Center, OceanHillArchetype Archetype,
    double StartSeconds, float LifetimeSeconds, int Slot, double BirthDrift)
{
    internal const float MinimumLifetimeSeconds = 14f, MaximumLifetimeSeconds = 3600f;
    internal bool Active(double seconds) => seconds >= StartSeconds && seconds < StartSeconds + LifetimeSeconds;

    internal void Validate()
    {
        if (Id <= 0 || Slot is < 0 or >= OceanHillSystem.MaximumLocalEvents || !Center.IsFinite() ||
            !Enum.IsDefined(Archetype) || !double.IsFinite(StartSeconds) || StartSeconds < 0 || !double.IsFinite(BirthDrift) || BirthDrift < 0 ||
            !float.IsFinite(LifetimeSeconds) || LifetimeSeconds is < MinimumLifetimeSeconds or > MaximumLifetimeSeconds)
            throw new ArgumentOutOfRangeException(nameof(OceanHillEvent));
    }
}
