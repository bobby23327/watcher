using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using Watcher.Domain.Bridges;

public partial class BridgeConditionSceneTest : AsyncSceneTest
{
    private readonly record struct Gap(int Bay, HandrailSide Side);
    private readonly Gap[] _gaps = [new(5, HandrailSide.Left), new(11, HandrailSide.Right)];
    private CoastalRopeBridge _bridge;

    protected override async Task RunTest()
    {
        _bridge = GD.Load<PackedScene>("res://world/island/rope_bridge/rope_bridge.tscn").Instantiate<CoastalRopeBridge>();
        _bridge.Condition = null;
        Root.AddChild(_bridge);
        try
        {
            await Frame();
            VerifyRig([]);
            var first = PlankBounds(2, 0);
            var second = PlankBounds(9, 2);
            var intact = PlankBounds(2, 1);
            _bridge.Condition = new BridgeConditionProfile {
                BrokenHandrails = [new() { Position = 0.25f, Side = HandrailSide.Left }, new() { Position = 0.56f, Side = HandrailSide.Right }],
                WornPlanks = [new() { Bay = 2, Plank = 0 }, new() { Bay = 9, Plank = 2 }] };
            await Frame();
            await Frame();
            VerifyRig(_gaps);
            Require(PlankBounds(2, 0).Size.Z < first.Size.Z && PlankBounds(9, 2).Size.Z < second.Size.Z
                && PlankBounds(2, 1).IsEqualApprox(intact), "Worn plank selection disagrees with the built timber.");
        }
        finally
        {
            _bridge.QueueFree();
            await ToSignal(_bridge, Node.SignalName.TreeExited);
        }
        GD.Print("Intact and multi-break bridge physics, draw bindings and GPU tail rows passed.");
        Quit();
    }

    private Aabb PlankBounds(int bay, int plank) =>
        _bridge.GetNode<MeshInstance3D>($"SuspensionAssembly/DeckBay{bay:D2}/Plank{plank:D2}/SplitOak").Mesh.GetAabb();

    private async Task Frame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private void VerifyRig(Gap[] gaps)
    {
        var assembly = _bridge.GetNode<Node3D>("SuspensionAssembly");
        var ropes = assembly.GetNode<BridgeRopes>("HandropesAndHangers");
        var mesh = ropes.GetNode<MultiMeshInstance3D>("RigNear").Multimesh;
        var bindings = Enumerable.Range(0, mesh.InstanceCount).Select(mesh.GetInstanceCustomData).ToArray();
        for (int bay = 0; bay < _bridge.ArticulatedBays; bay++)
        foreach (HandrailSide side in Enum.GetValues<HandrailSide>())
        {
            bool intact = !gaps.Contains(new(bay, side));
            var segment = assembly.GetNode<BridgeDeckBay>($"DeckBay{bay:D2}");
            int guards = segment.GetChildren().OfType<SpanContact>().Count(contact =>
                Mathf.IsEqualApprox(((CapsuleShape3D)contact.Shape).Radius, BridgeRopes.HandRope)
                && (contact.Position.X < 0) == (side == HandrailSide.Left));
            Require(guards == (intact ? 2 : 0), $"Wrong physical guard count on {bay}/{side}.");
            Require(bindings.Any(b => b.R == bay && b.G == (int)side && (BridgeRigVisuals.Cord)b.B == BridgeRigVisuals.Cord.Hand) == intact,
                $"Drawn handrail disagrees with the physical handrail on {bay}/{side}.");
        }
        VerifyTails(ropes, bindings, gaps);
    }

    private void VerifyTails(BridgeRopes ropes, Color[] bindings, Gap[] gaps)
    {
        using var state = ropes.StateTexture.GetImage();
        Require(state.GetHeight() == 3 + 2 * gaps.Length, "Unexpected deformation texture layout.");
        var free = bindings.Where(b => (BridgeRigVisuals.Cord)b.B == BridgeRigVisuals.Cord.FreeEnd).ToArray();
        Require(free.Length == 2 * gaps.Length * (BridgeFreeEnd.Nodes - 1), "Unexpected free end count.");
        var origin = (_bridge.MainAnchor + _bridge.OuterAnchor) * 0.5f;
        for (int index = 0; index < gaps.Length; index++)
        for (int end = 0; end < 2; end++)
        {
            int row = 3 + 2 * index + end;
            Require(free.Count(b => b.R == index && b.G == end) == BridgeFreeEnd.Nodes - 1, $"Missing bindings for row {row}.");
            var root = state.GetPixel(0, row);
            var anchor = _bridge.ToGlobal(new Vector3(root.R, root.G, root.B) + origin);
            var station = _bridge.SampleDeckPosition((float)(gaps[index].Bay + end) / _bridge.ArticulatedBays);
            var across = Vector3.Up.Cross((_bridge.OuterAnchor - _bridge.MainAnchor).Slide(Vector3.Up).Normalized());
            float offset = (anchor - station).Dot(across);
            float side = gaps[index].Side == HandrailSide.Left ? -1f : 1f;
            Require(Mathf.Abs(offset * side - (_bridge.ClearWidth * 0.5f + BridgeRopes.HandrailOutset)) < 0.1f
                && Mathf.Abs(anchor.Y - station.Y - BridgeRopes.HandHeight) < 0.1f
                && Mathf.Abs((anchor - station).Dot(across.Cross(Vector3.Up))) < 0.1f, $"Tail row {row} has lateral offset {offset} and vertical offset {anchor.Y - station.Y} at bay {gaps[index].Bay}.");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
