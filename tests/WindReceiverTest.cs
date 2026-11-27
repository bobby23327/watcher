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
        CheckDeckWindLaw();
        OpenStation(FormerWatchStation.Create());
        await CheckSuspensionRig();
        await CloseStation();
        OpenStation(GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>());
        _across = Vector3.Right;
        foreach (int sign in new[] { 1, -1 })
        {
            SetWind(_across * sign, HorizontalWind.GaleSpeed);
            await Frames(3);
            if (RenderingServer.GetRenderingDevice() != null) CheckWindowHabitat();
        }
        await CheckRegistration();
        await CloseStation();
        GD.Print("Wind receiver checks passed on the window island and the archived suspension rig.");
        Quit();
    }

    private void OpenStation(WatchStation station)
    {
        _station = station;
        Root.AddChild(_station);
        _station.Clock.SetRateMultiplier(3);
    }

    private async Task CheckSuspensionRig()
    {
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
    }

    private async Task CloseStation()
    {
        _station.QueueFree();
        await ToSignal(_station, Node.SignalName.TreeExited);
        // The station's last asynchronous cloud readback can still be queued on the graphics device.
        if (RenderingServer.GetRenderingDevice() is { } device)
            for (int i = 0; i <= device.GetFrameDelay(); i++)
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static void CheckDeckWindLaw()
    {
        const int bays = 19;
        const float tick = 1f / 60f;
        var rest = new Vector3[bays + 1];
        for (int i = 0; i <= bays; i++) rest[i] = Vector3.Back * i;
        var light = new BridgeAerodynamics(bays);
        var gale = new BridgeAerodynamics(bays);
        var lightWind = new HorizontalWind(270f, 9f);
        var galeWind = new HorizontalWind(270f, 18f);
        for (int i = 0; i < 360; i++)
        {
            light.Advance(tick, lightWind, Transform3D.Identity, Vector3.Right, rest);
            gale.Advance(tick, galeWind, Transform3D.Identity, Vector3.Right, rest);
        }
        var strong = gale.Pose(bays / 2);
        Require(strong.Sway > light.Pose(bays / 2).Sway * 2.8f && strong.Roll < -0.02f,
            "Crosswind drag did not grow with speed squared or tip the leeward edge down.");
        Require(gale.Pose(1) == default && gale.Pose(bays - 1) == default, "The wind moved a shore bearing.");
        float phase = gale.Phase;
        gale.Advance(0f, lightWind, Transform3D.Identity, Vector3.Right, rest);
        Require(gale.Phase == phase, "Weather pause let the cloth phase advance.");
        gale.Advance(tick, lightWind, Transform3D.Identity, Vector3.Right, rest);
        Require(gale.Phase > phase && gale.Phase - phase < 0.25f, "A wind-speed change jumped the accumulated cloth phase.");
    }

    private async Task CheckCrosswind(int sign)
    {
        SetWind(_across * sign, HorizontalWind.GaleSpeed);
        await Frames(200);
        Require(_station.Weather == WatchStation.SeaState.BlueHour, "Editing wind changed the sea state.");
        Require((End(_chain, 1) - _chainRest).Dot(_across) * sign > 0.004f, "Chain did not lean downwind.");
        Require(HandBend() * sign > 0.015f, "The handrope did not bow independently of its moving anchors.");
        await CheckDeckTravel(sign);
        if (RenderingServer.GetRenderingDevice() != null) CheckArchivedVegetation(_across * sign);
    }

    private async Task CheckDeckTravel(int sign)
    {
        const int window = 120;
        float meanSway = 0;
        var low = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var high = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        for (int i = 0; i < window; i++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            var offset = _bridge.SampleDeckPosition(0.5f) - _deckRest;
            var sample = new Vector2(offset.Dot(_across), offset.Y);
            meanSway += sample.X / window;
            low = low.Min(sample);
            high = high.Max(sample);
        }
        var travel = high - low;
        Require(meanSway * sign > 0.29f && travel.X > 0.25f && travel.Y > 0.29f,
            $"The span only moved {travel.X:F3} m across and {travel.Y:F3} m high with a mean drift of {meanSway:F3} m.");
        GD.Print($"Crosswind {sign}: {travel.X:F3} m sway, {travel.Y:F3} m rise and fall.");
    }

    private void CheckArchivedVegetation(Vector3 heading)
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

    private void CheckWindowHabitat()
    {
        var habitat = _station.GetNode<Node3D>("BasaltIsland/CoastalHabitat");
        string[] plants = ["Growth_-5_0/marram", "Growth_3_-4/swept_fescue",
            "Growth_3_-4/heather", "PineSites/HeadlandPine/Crown"];
        foreach (string path in plants)
        {
            var plant = habitat.GetNode<GeometryInstance3D>(path);
            var local = _station.Ocean.SampleAt(plant.GetParent<Node3D>().GlobalPosition).Wind;
            Require(plant.GetInstanceShaderParameter("wind_heading").AsVector2().IsEqualApprox(local.Heading)
                && Mathf.IsEqualApprox(plant.GetInstanceShaderParameter("wind_speed_mps").AsSingle(), local.Speed)
                && plant.GetInstanceShaderParameter("wind_travel").AsSingle() > 0, $"No local wind at {path}.");
        }
    }

    private async Task CheckAlongBridge()
    {
        SetWind(_bridge.OuterAnchor - _bridge.MainAnchor, HorizontalWind.GaleSpeed);
        await Frames(130);
        var drift = _bridge.SampleDeckPosition(0.5f) - _deckRest;
        Require(Mathf.Abs(HandBend()) < 0.002f && Mathf.Abs(drift.Dot(_across)) < 0.002f,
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
