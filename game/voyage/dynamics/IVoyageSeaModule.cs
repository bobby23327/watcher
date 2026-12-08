using Godot;
using System;

internal sealed class VoyageSeaModuleContext
{
    internal VoyageRuntime Runtime { get; init; }
    internal WatchStation Station { get; init; }
    internal Ocean Sea { get; init; }
    internal VoyageChart Chart { get; init; }
    internal VoyageFrame Frame { get; init; }
    internal SurveyBoat Boat { get; init; }
    internal PatrolPlayer Player { get; init; }
    internal BoatWindscreen Windscreen { get; init; }
    internal CoastalSubmersion Submersion { get; init; }
    internal Func<Vector2, float> SampleChartDepth { get; init; }
    internal Func<float> QualityScale { get; init; }
}

internal readonly record struct VoyageSeaModuleFrame(
    Vector2 Origin,
    Vector2 PlayerChart,
    Vector2 BoatChart,
    Vector2 ObserverChart,
    Vector2 ObserverHeading,
    bool Piloting,
    bool Underway,
    float SquallWeight,
    float WindSpeedMps,
    Vector2 WindVelocity,
    float AnomalyWeight,
    float SeaLevelY,
    float WaveClock);

internal interface IVoyageSeaModule
{
    string Id { get; }
    bool Enabled { get; set; }
    void Initialize(VoyageSeaModuleContext context);
    void StepPhysics(float delta, float envDelta, in VoyageSeaModuleFrame frame);
    void Present(float delta, Camera3D camera, in VoyageSeaModuleFrame frame);
    void Rebase(Vector3 shift);
    void Reset();
    void Release();
}
