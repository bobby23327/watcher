using Godot;
using System;
using System.Threading.Tasks;

public partial class HarbourGeometry : AsyncSceneTest
{
    private const float FitTolerance = 0.065f;
    private static readonly Vector3 AnchorNormal = new Vector3(0.22f, 0.46f, 0.86f).Normalized();
    private readonly PackedScene _harbourScene = GD.Load<PackedScene>("res://world/harbour/harbour.tscn");
    private readonly PackedScene _walkerScene = GD.Load<PackedScene>("res://game/walker.tscn");

    private PhysicsDirectSpaceState3D _space;
    private Shape3D _capsule;
    private Harbour _harbour;

    protected override async Task RunTest()
    {
        var walker = _walkerScene.Instantiate<CharacterBody3D>();
        _capsule = walker.GetNode<CollisionShape3D>("Shape").Shape;
        walker.Free();
        _harbour = _harbourScene.Instantiate<Harbour>();
        Root.AddChild(_harbour);
        _space = Root.World3D.DirectSpaceState;
        await ToSignal(this, SignalName.PhysicsFrame);
        CheckYard();
        CheckCantilever();
        CheckQuay();
        CheckCastEye();
        await CheckMovingHull();
        _harbour.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print("Harbour geometry passed: foundations, machinery, quay, swept anchor aperture and moving buoy.");
        Quit();
    }

    private void CheckYard()
    {
        Node3D shed = _harbour.GetNode<Node3D>("DieselStation");
        CheckHeight(shed, new(0, 6, 0), 3.69f, "Roof ridge");
        CheckHeight(shed, new(1.89f, 3, 2.71f), 1.44f, "Upper freight case");
        CheckHeight(shed, new(4.3f, 2, 0.83f), 0.90f, "Fuel barrel");
        CheckHeight(shed, new(-0.82f, 0.8f, 2.7f), 0.235f, "Door threshold");
        CheckHeight(shed, new(4.60f, 1.0f, -0.98f), 0.0f, "Tank containment footing");
    }

    private void CheckCantilever()
    {
        Node3D bridge = _harbour.GetNode<Node3D>("HydrophoneCantilever");
        CheckHeight(bridge, new(-6, 2, 0), 0.01f, "Open grating");
        CheckHeight(bridge, new(-10.10f, 2.2f, -0.54f), 1.494f, "Winch flange");
        CheckHeight(bridge, new(-10.10f, 2.2f, 0), 1.388f, "Winch line pack");
        var clear = Sweep(bridge.ToGlobal(new(-7.0f, -4, -2.5f)), Vector3.Back * 5.0f);
        Require(clear > 0.99f, "The underbridge passage blocked a swimmer.");
        var stopped = Sweep(bridge.ToGlobal(new(-7.75f, 1.01f, 0)), Vector3.Left * 3.5f);
        Require(stopped < 0.72f, "The player passed through winch and motor.");
    }

    private void CheckQuay()
    {
        Node3D quay = _harbour.GetNode<Node3D>("SupplyJetty");
        CheckHeight(quay, new(-1.10f, 2, 5.03f), -0.08f, "Remaining masonry");
        Vector3 nearPile = quay.ToGlobal(new(1.24f, -2.75f, 6.81f));
        Require(Sweep(nearPile + Vector3.Right * 1.25f, Vector3.Left * 2.5f) < 0.5f,
            "The swimmer passed through the lower driven timber.");
        Require(Sweep(quay.ToGlobal(new(0.1f, -1.35f, 7.8f)), Vector3.Forward * 1.1f) > 0.99f,
            "The water gap between the broken piles is obstructed.");
    }

    private void CheckCastEye()
    {
        Node3D eye = _harbour.GetNode<Node3D>("SubmergedMooring");
        Vector3 radial = AnchorNormal.Cross(Vector3.Up).Normalized();
        Vector3 rim = eye.GlobalPosition + radial * 5.46f;
        float throughSteel = Sweep(rim + AnchorNormal * 2.5f, -AnchorNormal * 5.0f);
        float throughAperture = Sweep(eye.GlobalPosition + AnchorNormal * 2.5f, -AnchorNormal * 5.0f);
        Require(throughSteel < 0.5f && throughAperture > 0.99f, "The cast ring must have a solid rim and open centre.");
    }

    private async Task CheckMovingHull()
    {
        Buoy buoy = _harbour.GetNode<Buoy>("WarningBuoy");
        AnimatableBody3D hull = buoy.GetNode<AnimatableBody3D>("FloatingHull");
        var coast = new Vector2(buoy.GlobalPosition.X, buoy.GlobalPosition.Z);
        foreach (float level in new[] { -1.2f, 1.35f })
        {
            buoy.BindHeightSampler(p => level + (p.X - coast.X) * 0.15f + (p.Y - coast.Y) * 0.08f);
            await ToSignal(this, SignalName.PhysicsFrame);
            await ToSignal(this, SignalName.PhysicsFrame);
            Require(Mathf.IsEqualApprox(hull.GlobalPosition.Y, level), "The buoy left the sampled crest.");
            float blocked = Sweep(hull.ToGlobal(new(2.2f, -0.12f, 0)), -hull.GlobalBasis.X * 3.0f);
            Require(blocked > 0.20f && blocked < 0.46f, "The hull collider failed to follow swell and heel.");
            var hit = Ray(hull.ToGlobal(new(0.5f, 2.4f, 0)), hull.ToGlobal(new(0.5f, -1.6f, 0)));
            Require(hit.Count != 0 && hit["collider"].AsGodotObject() == hull, "Wave-aligned hull ray missed.");
        }
        CheckShortCrestSupport(buoy, hull, coast);
    }

    private static void CheckShortCrestSupport(Buoy buoy, Node3D hull, Vector2 center)
    {
        const float curvature = 0.2f;
        buoy.BindHeightSampler(p => 1f - curvature * p.DistanceSquaredTo(center));
        float diskMean = 1f - 0.5f * curvature * buoy.HullSampleRadius * buoy.HullSampleRadius;
        Require(Mathf.Abs(hull.GlobalPosition.Y - diskMean) < 0.00001f,
            "Short-crest heave must follow the displaced water over the round hull.");
        Require(hull.GlobalBasis.Y.DistanceTo(Vector3.Up) < 0.00001f,
            "A symmetric short crest tilted the buoy toward a single sample.");
    }

    private void CheckHeight(Node3D frame, Vector3 start, float elevation, string name)
    {
        var hit = Ray(frame.ToGlobal(start), frame.ToGlobal(start with { Y = -8 }));
        Require(hit.Count > 0, $"{name} has no collision.");
        float actual = frame.ToLocal(hit["position"].AsVector3()).Y;
        Require(Mathf.Abs(actual - elevation) < FitTolerance, $"{name} surface {actual:F3} m, expected {elevation:F3} m.");
    }

    private Godot.Collections.Dictionary Ray(Vector3 from, Vector3 to)
        => _space.IntersectRay(PhysicsRayQueryParameters3D.Create(from, to));

    private float Sweep(Vector3 from, Vector3 motion)
    {
        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = _capsule,
            Transform = new Transform3D(Basis.Identity, from),
            Motion = motion
        };
        return _space.CastMotion(query)[0];
    }

    private static void Require(bool passed, string reason)
    {
        if (!passed)
            throw new InvalidOperationException(reason);
    }
}
