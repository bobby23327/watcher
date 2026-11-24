using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class PlayerContactTest : AsyncSceneTest
{
    private SurveyWalker _walker;
    private const float Tick = 1f / 60f;

    protected override async Task RunTest()
    {
        _walker = GD.Load<PackedScene>("res://game/walker.tscn").Instantiate<SurveyWalker>();
        Root.AddChild(_walker);
        await CheckChain();
        await CheckHandrope();
        _walker.QueueFree();
        GD.Print("Player contact checks passed.");
        Quit();
    }

    private async Task CheckChain()
    {
        var route = GD.Load<PackedScene>("res://world/island/routes/east.tscn").Instantiate<Node3D>();
        route.RotateY(0.65f);
        route.Position = new Vector3(12, 3, 7);
        Root.AddChild(route);
        var railing = route.GetNode<ChainRailing>("IronBollardsAndChain");
        var chains = railing.GetChildren().OfType<RailingChain>().ToArray();
        var spans = Linework.ChainSpans(railing.Route).ToArray();
        int i = Array.FindIndex(spans, s => s.Start.DistanceTo(s.End) > 2);
        var (a, b) = spans[i];
        var outward = route.GlobalBasis * Vector3.Up.Cross(b - a).Normalized();
        var contact = chains[i].GetChildren().OfType<SpanContact>().ElementAt(1);
        var links = chains[i].GetChildren().OfType<MultiMeshInstance3D>().Single();
        var neighbour = chains[(i + 1) % chains.Length].GetChildren().OfType<SpanContact>().First();
        var fixedPosition = neighbour.GlobalPosition;
        var center = route.ToGlobal((a + b) * 0.5f);
        await CheckPush("chain", contact, center - outward * 0.8f - Vector3.Up * 0.78f, outward, () =>
        {
            int middle = links.Multimesh.InstanceCount / 2;
            var link = links.ToGlobal(links.Multimesh.GetInstanceTransform(middle).Origin);
            Require(Mathf.Abs((link - EndOfCapsule(contact)).Dot(outward)) < 0.005f, "Drawn chain and guard diverged.");
        });
        Require(neighbour.GlobalPosition.IsEqualApprox(fixedPosition), "An untouched span moved.");
        await CheckWindAndContact(chains[i], contact, center - outward * 0.8f - Vector3.Up * 0.78f, outward);
        route.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private async Task CheckWindAndContact(RailingChain chain, SpanContact contact, Vector3 feet, Vector3 outward)
    {
        var calm = EndOfCapsule(contact);
        float bearing = Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(-outward.X, outward.Z)), 360);
        chain.SetWind(new HorizontalWind(bearing, HorizontalWind.GaleSpeed));
        for (int i = 0; i < 90; i++) await Step(Vector3.Zero);
        var held = EndOfCapsule(contact);
        Require((held - calm).Dot(outward) > 0.008f, "The wind did not load the chain before contact.");
        chain.EnvironmentRate = 0;
        await CheckPush("wind-loaded chain", contact, feet, outward);
        Require(EndOfCapsule(contact).DistanceTo(held) < 0.002f, "Contact erased the paused wind load.");
    }

    private async Task CheckHandrope()
    {
        var bridge = GD.Load<PackedScene>("res://world/island/rope_bridge/rope_bridge.tscn").Instantiate<CoastalRopeBridge>();
        bridge.EnvironmentRate = 0;
        Root.AddChild(bridge);
        var bay = bridge.GetNode<AnimatableBody3D>("SuspensionAssembly/DeckBay04");
        var hand = bay.GetChildren().OfType<SpanContact>()
            .Where(c => Mathf.IsEqualApprox(((CapsuleShape3D)c.Shape).Radius, BridgeRopes.HandRope)).ElementAt(2);
        var start = bridge.SampleDeckPosition(4.5f / bridge.ArticulatedBays) + Vector3.Up * 0.05f;
        var outward = Vector3.Up.Cross(bridge.OuterAnchor - bridge.MainAnchor).Normalized();
        await CheckPush("handrope", hand, start, outward);
        bridge.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private static Vector3 EndOfCapsule(SpanContact contact)
    {
        var capsule = (CapsuleShape3D)contact.Shape;
        return contact.ToGlobal(Vector3.Up * (capsule.Height * 0.5f - capsule.Radius));
    }

    private async Task CheckPush(string label, SpanContact contact, Vector3 feet, Vector3 outward, Action checkDrawing = null)
    {
        _walker.PlaceEye(feet + Vector3.Up * SurveyWalker.EyeHeight);
        var rest = EndOfCapsule(contact);
        for (int i = 0; i < 15; i++) await Step(Vector3.Zero);
        Require(EndOfCapsule(contact).DistanceTo(rest) < 0.002f, $"Idle {label} moved before contact.");
        float peak = 0;
        for (int i = 0; i < 75; i++)
        {
            await Step(outward);
            peak = Mathf.Max(peak, (EndOfCapsule(contact) - rest).Dot(outward));
        }
        Require(peak > 0.025f && peak < 0.16f, $"{label} yielded {peak:F3} m.");
        Require(_walker.IsOnFloor() && (_walker.GlobalPosition - rest).Dot(outward) < 0, $"{label} lost containment.");
        if (DisplayServer.GetName() != "headless") checkDrawing?.Invoke();
        _walker.PlaceEye(feet + Vector3.Up * SurveyWalker.EyeHeight);
        for (int i = 0; i < 140; i++) await Step(Vector3.Zero);
        Require(EndOfCapsule(contact).DistanceTo(rest) < 0.002f, $"{label} did not return to rest.");
        GD.Print($"{label} gave {peak:F3} m under the walking capsule and returned to rest.");
    }

    private async Task Step(Vector3 heading)
    {
        await ToSignal(this, SignalName.PhysicsFrame);
        _walker.AdvanceMotion(heading, false, false, 0, Tick);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
