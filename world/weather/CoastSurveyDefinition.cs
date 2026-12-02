using Godot;
using System;
using Watcher.Domain.Coast;

[Tool, GlobalClass]
public partial class CoastSurveyDefinition : Resource
{
    [Export] public Image Soundings { get; set; }
    [Export] public Image TidalBarriers { get; set; }
    [Export] public Image TidalTerrain { get; set; }
    [Export] public CoastSurveyGrid TidalGrid { get; set; }
    [Export] public Image ShoreDistance { get; set; }
    [Export] public Image RockWaterlines { get; set; }
    [Export] public CoastSurveyGrid Grid { get; set; }
    [Export] public float OffshoreElevationBlendMeters { get; set; }
    [ExportGroup("Shoal circulation")]
    [Export] public Vector2 ShoalRadiiMeters { get; set; }
    [Export] public Vector2 EddyCenterMeters { get; set; }
    [Export] public Vector2 FairStormCurrentMps { get; set; }
    [Export] public float EddyWanderMeters { get; set; }
    [Export] public float EddyWanderFrequency { get; set; }
    [Export] public float EddySpinPerSecond { get; set; }
    [Export] public float EddyRadiusSquared { get; set; }

    private WeakReference<CoastSurveyRuntime> _resident;

    internal CoastSurveyRuntime AcquireRuntime()
    {
        // Baked surveys share their immutable payload only while a mounted sea uses it.
        if (Engine.IsEditorHint() || !ResourcePath.StartsWith("res://", StringComparison.Ordinal)) return new(this);
        if (_resident != null && _resident.TryGetTarget(out var runtime) && runtime.Matches(this)) return runtime;
        runtime = new(this);
        _resident = new(runtime);
        return runtime;
    }

    internal ShoalCirculation CreateCirculation() => new(new(ShoalRadiiMeters.X, ShoalRadiiMeters.Y),
        new(EddyCenterMeters.X, EddyCenterMeters.Y), new(FairStormCurrentMps.X, FairStormCurrentMps.Y),
        EddyWanderMeters, EddyWanderFrequency, EddySpinPerSecond, EddyRadiusSquared);
}
