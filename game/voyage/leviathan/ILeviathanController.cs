using Godot;
using Watcher.Domain.Voyage;

public interface ILeviathanController
{
    LeviathanConfig Config { get; }
    bool AutoSpawnEnabled { get; set; }
    bool BypassLighthouse { get; set; }
    int? ForcedBeastCount { get; set; }
    bool IsUnlocked { get; }
    int ActiveBeastCount { get; }
    int TargetBeastCount { get; }
    int ActiveRingWaveCount { get; }
    float Escalation01 { get; }
    void ApplyConfig(LeviathanConfig config);
    bool TrySpawnActionAtWorld(LeviathanActionKind action, Vector2 worldXz, Vector2 headingDir, Vector2 targetWorldXz,
        bool ignoreClearance, out ulong beastId, out string reason);
    void ClearAll();
    string FormatStatus();
}
