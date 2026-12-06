using Godot;

public interface IBioluminescenceController
{
    bool Enabled { get; set; }
    bool IgnoreDaylight { get; set; }
    float IntensityScale { get; set; }
    bool HasActiveBelt { get; }
    bool HasPinnedBelt { get; }
    bool YieldedToOffshoreEncounters { get; }
    string ActiveBeltId { get; }
    string ActiveBeltName { get; }
    float ActiveBeltDistanceMeters { get; }
    float CurrentNightFactor { get; }
    float CurrentIntensity { get; }
    bool TrySpawnAtWorld(Vector2 worldXz, Vector2 alongDirection, out string reason);
    void ClearPinned();
    string FormatStatus();
}
