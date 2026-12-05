using Godot;
using Watcher.Domain.Voyage;

public interface IRogueWaveController
{
    RogueWaveConfig Config { get; }
    bool AutoSpawnEnabled { get; set; }
    int ActiveCount { get; }
    void ApplyConfig(RogueWaveConfig config);
    bool TrySpawnAtWorld(RogueWaveTier tier, Vector2 worldXz, Vector2 travelDirection, bool ignoreClearance,
        out RogueWaveSlot spawned, out string reason);
    void ClearAll();
    string FormatStatus();
}
