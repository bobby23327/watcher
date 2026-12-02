#if TOOLS
using Godot;
using Watcher.Domain.Bridges;

internal static class IslandHlodLegacyRig
{
    private const int CableSides = 5;
    private const float HempSaltCoverage = 0.46f;
    private static readonly Color HempTint = new Color(0.34f, 0.28f, 0.19f).SrgbToLinear()
        .Lerp(new Color(0.67f, 0.61f, 0.49f).SrgbToLinear(), HempSaltCoverage).LinearToSrgb();

    internal static MeshInstance3D Make(CoastalRopeBridge bridge)
    {
        using var motion = new BridgeMotion();
        motion.Configure(bridge.MainAnchor, bridge.OuterAnchor, bridge.CableSag, bridge.ClearWidth, bridge.ArticulatedBays);
        var condition = bridge.Condition.Compile(bridge.ArticulatedBays, BridgeJoinery.PlanksPerBay);
        using var rig = new MeshBuilder();
        for (int bay = 0; bay < bridge.ArticulatedBays; bay++)
        {
            var start = motion.RestingPoint((float)bay / bridge.ArticulatedBays);
            var end = motion.RestingPoint((bay + 1f) / bridge.ArticulatedBays);
            AddSpan(rig, start, end, motion.Across, bridge.ClearWidth, condition.TryGetBreak(new(bay, HandrailSide.Right), out _));
            AddSpan(rig, start, end, -motion.Across, bridge.ClearWidth, condition.TryGetBreak(new(bay, HandrailSide.Left), out _));
        }
        return new MeshInstance3D
        {
            Name = "RestingRigging", Mesh = rig.Commit(),
            MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.86f },
        };
    }

    private static void AddSpan(MeshBuilder rig, Vector3 start, Vector3 end, Vector3 side, float width, bool broken)
    {
        var carrier = side * BridgeJoinery.DeckRopeOffset - Vector3.Up * BridgeRopes.CarrierDepth;
        rig.Tube(start + carrier, end + carrier, BridgeRopes.FootRope, HempTint, CableSides);
        if (broken) return;
        var hand = side * (width * 0.5f + BridgeRopes.HandrailOutset) + Vector3.Up * BridgeRopes.HandHeight;
        rig.Tube(start + carrier, start + hand, BridgeRopes.HandRope, HempTint, CableSides);
        var middle = (start + end) * 0.5f + hand - Vector3.Up * BridgeRopes.MidspanHandropeSag;
        rig.Tube(start + hand, middle, BridgeRopes.HandRope, HempTint, CableSides);
        rig.Tube(middle, end + hand, BridgeRopes.HandRope, HempTint, CableSides);
    }
}
#endif
