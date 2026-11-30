using Godot;

public readonly record struct DriftWater(float Height, Vector2 Velocity);

internal readonly record struct ShoreWaterPoint(float Height, Vector2 Local, Vector2 Source, bool Isolated,
    float Attenuation = 1f, float GridSpan = 0f);

internal interface IShoreWaterField
{
    // Begin each physics batch here to refresh the station frame. Resolved sources expire with this version.
    ulong ShoreQueryVersion { get; }
    // Opt in only when queries can share the published version until the scene thread joins the batch.
    bool SupportsParallelReads => false;
    ShoreWaterPoint ResolveShorePoint(Vector2 worldXz);
    Vector2 ShoreVelocity(in ShoreWaterPoint point);
}

public interface IDriftSea
{
    float SampleHeight(Vector2 worldXz);
    DriftWater SampleDrift(Vector2 worldXz);
    float MeanDepthAt(Vector2 worldXz);
    float WaveRmsMeters { get; }
}
