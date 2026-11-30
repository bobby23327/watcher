using Godot;
using System.Collections.Generic;

internal sealed partial class VoyageObstacleStreaming
{
    internal readonly record struct StructureVisual(VoyageObstacle Obstacle, Node3D Model, bool Near);

    internal void CollectVisibleStructures(List<StructureVisual> visuals)
    {
        visuals.Clear();
        foreach (var slot in _slots)
        {
            if (!slot.Obstacle.IsMegastructure) continue;
            if (slot.Visual?.IsVisibleInTree() == true) visuals.Add(new(slot.Obstacle, slot.Visual, true));
            else if (slot.Proxy?.IsVisibleInTree() == true) visuals.Add(new(slot.Obstacle, slot.Proxy, false));
        }
    }
}
