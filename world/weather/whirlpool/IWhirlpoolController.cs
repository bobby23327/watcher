using Godot;
using Watcher.Domain.Voyage;

internal interface IWhirlpoolController
{
    WhirlpoolConfig Config { get; }
    bool AutoSpawnEnabled { get; set; }
    bool DebugRingsVisible { get; set; }
    int ActiveCount { get; }
    int ActiveMajorCount { get; }

    void ApplyConfig(WhirlpoolConfig config);
    bool TrySpawnAtWorld(WhirlpoolTier tier, Vector2 worldXz, bool ignoreStandoff, out WhirlpoolSlot spawned, out string reason);
    bool TrySpawnClusterAtWorld(Vector2 worldXz, bool ignoreStandoff, out int spawnedCount, out string reason);
    void ClearAll();
    string FormatStatus();
}
