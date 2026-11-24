using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WindReceiverTest : AsyncSceneTest
{
    private partial class Vane : Node, IWindReceiver
    {
        public HorizontalWind Wind { get; private set; }
        public int Updates { get; private set; }
        public void SetWind(HorizontalWind wind) { Wind = wind; Updates++; }
    }

    private WatchStation _station;
    private CoastalRopeBridge _bridge;
    private SpanContact[] _hand;
    private SpanContact _chain;
    private Vector3 _across;
    private Vector3 _chainRest;
    private Vector3 _deckRest;

    protected override async Task RunTest()
    {
        _station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(_station);
        _station.Clock.SetRateMultiplier(3);
        _bridge = _station.RequireFixture<CoastalRopeBridge>("coastal_rope_bridge");
        _across = Vector3.Up.Cross(_bridge.OuterAnchor - _bridge.MainAnchor).Normalized();
        var bay = _bridge.GetNode<AnimatableBody3D>("SuspensionAssembly/DeckBay04");
        _hand = bay.GetChildren().OfType<SpanContact>()
            .Where(c => Mathf.IsEqualApprox(((CapsuleShape3D)c.Shape).Radius, BridgeRopes.HandRope)).Take(2).ToArray();
        var chain = _station.GetNode<RailingChain>("BasaltIsland/ServiceRoutes/East/IronBollardsAndChain/ChainSpan00");
        _chain = chain.GetChildren().OfType<SpanContact>().ElementAt(1);
        SetWind(_across, 0);
        await Frames(90);
        _chainRest = End(_chain, 1);
        _deckRest = _bridge.SampleDeckPosition(0.5f);
        await CheckCrosswind(1);
        await CheckCrosswind(-1);
        await CheckAlongBridge();
        await CheckRegistration();
        _station.QueueFree();
        await ToSignal(_station, Node.SignalName.TreeExited);
        // The station's last asynchronous cloud readback can still be queued on the graphics device.
        if (RenderingServer.GetRenderingDevice() is { } device)
            for (int i = 0; i <= device.GetFrameDelay(); i++)
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GD.Print("Wind receiver checks passed.");
        Quit();
    }

    private async Task CheckCrosswind(int sign)
    {
        SetWind(_across * sign, HorizontalWind.GaleSpeed);
        await Frames(200);
        Require(_station.Weather == WatchStation.SeaState.BlueHour, "Editing wind changed the sea state.");
        Require((End(_chain, 1) - _chainRest).Dot(_across) * sign > 0.004f, "Chain did not lean downwind.");
        Require(HandBend() * sign > 0.015f, "The handrope did not bow independently of its moving anchors.");
        float meanSway = 0;
        for (int i = 0; i < 120; i++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            meanSway += (_bridge.SampleDeckPosition(0.5f) - _deckRest).Dot(_across) / 120;
        }
        Require(meanSway * sign > 0.06f, "Deck did not shift with the crosswind.");
        if (DisplayServer.GetName() != "headless") CheckVegetation(_across * sign);
    }

    private void CheckVegetation(Vector3 heading)
    {
        string[] plants = ["Woodland/Grasses/Fescue", "Woodland/PineSites/HollowPine/Pine/Crown",
            "Satellite/Halophytes", "FescueLichenAndSalt"];
        foreach (var path in plants)
        {
            var plant = _station.GetNode<GeometryInstance3D>("BasaltIsland/" + path);
            var wind = plant.GetInstanceShaderParameter("wind_heading").AsVector2();
            Require(wind.IsEqualApprox(new Vector2(heading.X, heading.Z))
                && plant.GetInstanceShaderParameter("wind_travel").AsSingle() > 0, $"Wrong wind at {path}.");
        }
    }

    private async Task CheckAlongBridge()
    {
        SetWind(_bridge.OuterAnchor - _bridge.MainAnchor, HorizontalWind.GaleSpeed);
        await Frames(130);
        Require(Mathf.Abs(HandBend()) < 0.002f && _bridge.SampleDeckPosition(0.5f).DistanceTo(_deckRest) < 0.002f,
            "Along-span wind produced a lateral bridge load.");
        SetWind(_across, 0);
        await Frames(90);
        Require(End(_chain, 1).DistanceTo(_chainRest) < 0.002f, "Chain did not settle in calm air.");
    }

    private async Task CheckRegistration()
    {
        var vane = new Vane();
        _station.AddChild(vane);
        await Frames(2);
        Require(vane.Updates == 1 && vane.Wind == _station.Ocean.Conditions.Wind, "Late receiver missed the current wind.");
        var air = _station.Ocean.Conditions;
        _station.Ocean.SetConditions(new AirConditions(air.WindFromDegrees, air.WindSpeed, 42));
        Require(vane.Updates == 1, "Rain republished an unchanged wind.");
        vane.Reparent(Root);
        SetWind(_across, 6);
        Require(vane.Updates == 1, "The station changed a receiver outside its scene.");
        vane.Reparent(_station);
        await Frames(2);
        Require(vane.Updates == 2 && vane.Wind == _station.Ocean.Conditions.Wind, "Reattached receiver retained stale wind.");
    }

    private float HandBend() => (End(_hand[0], 1) - (End(_hand[0], -1) + End(_hand[1], 1)) * 0.5f).Dot(_across);

    private static Vector3 End(SpanContact shape, int sign)
    {
        var capsule = (CapsuleShape3D)shape.Shape;
        return shape.ToGlobal(Vector3.Up * sign * (capsule.Height * 0.5f - capsule.Radius));
    }

    private void SetWind(Vector3 heading, float speed)
    {
        float bearing = Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(-heading.X, heading.Z)), 360);
        _station.Ocean.SetConditions(new AirConditions(bearing, speed, 0));
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
