using Godot;

internal enum CoastalSprayPart { Column, FirstWing, SecondWing, FineWing, Tall, Cliff, Ring, Mist, Drops, Curtain, Veil, Count }

internal readonly record struct CoastalSprayEnvelope(float Drive, float LowestLaunch, float HighestLaunch, float Wind)
{
    internal bool Bounded => float.IsFinite(Drive) && float.IsFinite(LowestLaunch) && float.IsFinite(HighestLaunch);
}

internal readonly record struct CoastalSprayFootprint(float Radius, float Drop, float Lift, float Range, float MinimumDrive = 0)
{
    // Bounds include the full animation, nozzle movement, viewer-facing rotation and wind drift.
    internal static CoastalSprayFootprint For(CoastalSprayPart part, CoastalSprayEnvelope envelope) => part switch
    {
        CoastalSprayPart.Column => new(12 + 0.14f * envelope.Wind, 9, 6, 0),
        CoastalSprayPart.FirstWing => new(20 + 0.14f * envelope.Wind, 10, 9, 70, 0.075f),
        CoastalSprayPart.SecondWing => new(20 + 0.14f * envelope.Wind, 10, 9, 70, 0.23f),
        CoastalSprayPart.FineWing => new(20 + 0.14f * envelope.Wind, 10, 9, 32, 0.46f),
        CoastalSprayPart.Tall => new(28 + 0.50f * envelope.Wind, 19, 17, 0, 0.65f),
        CoastalSprayPart.Cliff => new(50, 23, 28, 0, 0.95f),
        CoastalSprayPart.Ring => new(3, 0.1f, 0.4f, 0),
        CoastalSprayPart.Mist => new(8 + 1.7f * envelope.Wind, 7, 8, 60),
        CoastalSprayPart.Drops => new(6 + 0.82f * envelope.Wind, 13, 7, 30),
        CoastalSprayPart.Curtain => new(43 + 1.6f * envelope.Wind, 170, 43 + 1.6f * envelope.Wind, 0, 0.86f),
        CoastalSprayPart.Veil => new(65, 7, 9, 0, 0.36f),
        _ => throw new System.ArgumentOutOfRangeException(nameof(part))
    };

    internal Aabb Bounds(Vector2 source, CoastalSprayEnvelope envelope)
    {
        var min = new Vector3(source.X - Radius, envelope.LowestLaunch - Drop, source.Y - Radius);
        var max = new Vector3(source.X + Radius, envelope.HighestLaunch + Lift, source.Y + Radius);
        return new(min, max - min);
    }
}
