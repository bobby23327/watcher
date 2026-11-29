using Godot;
using System;
using System.Threading.Tasks;
using Activity = Watcher.Domain.Environment.GullActivity;

public partial class GullDeckPerchTest : AsyncSceneTest
{
    private const double StepSeconds = 1.0 / 24;
    private const int MaxFlightFrames = 24 * 100;
    private const float PerchProximity = 0.30f;
    private float _launchSpeed = 2f;

    protected override async Task RunTest()
    {
        var coast = new Node3D();
        Root.AddChild(coast);
        var flock = new Gulls();
        coast.AddChild(flock);
        flock.SetPhysicsProcess(false);
        using var survey = Image.CreateEmpty(128, 128, false, Image.Format.Rf);
        flock.BindCoast(survey, coast, 1);
        var bow = BindLaunch(coast, flock);
        var buoy = BindBuoy(coast, flock);
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        CheckMovingLaunch(flock, bow, buoy);
        _launchSpeed = 0f;
        int keeper = WaitForBird(flock, bow.GlobalPosition);
        CheckRebase(coast, flock, keeper);
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        CheckHornStartle(flock, bow, keeper);
        int traveller = WaitForBird(flock, bow.GlobalPosition);
        _launchSpeed = 1.2f;
        ExpectPushOff(flock, traveller);
        GD.Print("A buoy and a stationary launch accepted gulls. Horn and hull movement used the original push-off.");
        Quit();
    }

    private Marker3D BindLaunch(Node3D coast, Gulls flock)
    {
        var boat = GD.Load<PackedScene>("res://game/voyage/boat/survey_boat.tscn").Instantiate<SurveyBoat>();
        boat.Position = new(-42, 0, 55.2f);
        boat.Rotation = new(0, -1.8285675f, 0);
        boat.Freeze = true;
        coast.AddChild(boat);
        var deck = boat.GetNode<Node3D>("Deck");
        var devices = deck.GetNodeOrNull<BoatDeckDevices>("DeckDevices");
        if (devices == null)
        {
            devices = GD.Load<PackedScene>("res://game/voyage/instruments/deck_devices/boat_deck_devices.tscn")
                .Instantiate<BoatDeckDevices>();
            deck.AddChild(devices);
        }
        flock.BindLaunchPerch(devices.BowPerch, () => _launchSpeed);
        return devices.BowPerch;
    }

    private static Vector3 BindBuoy(Node3D coast, Gulls flock)
    {
        var buoy = GD.Load<PackedScene>("res://world/harbour/warning_buoy.tscn").Instantiate<Buoy>();
        buoy.Position = new(-30, 0, 53.5f);
        coast.AddChild(buoy);
        var hull = buoy.GetNode<Node3D>("FloatingHull");
        flock.BindBuoyPerch(hull);
        return hull.ToGlobal(new(0, 3.205f, 0));
    }

    private static void CheckMovingLaunch(Gulls flock, Marker3D bow, Vector3 buoy)
    {
        bool landedOnBuoy = false;
        for (int frame = 0; frame < MaxFlightFrames; frame++)
        {
            flock._PhysicsProcess(StepSeconds);
            if (BirdAt(flock, bow.GlobalPosition) >= 0)
                throw new InvalidOperationException("A gull landed while the launch speed exceeded its approach limit.");
            landedOnBuoy |= BirdAt(flock, buoy) >= 0;
        }
        if (!landedOnBuoy) throw new InvalidOperationException("No gull landed on the warning buoy.");
    }

    private static int BirdAt(Gulls flock, Vector3 point)
    {
        for (int i = 0; i < Gulls.FlockSize; i++)
        {
            var bird = flock.Observe(i);
            if (bird.Mode == Activity.Perched && bird.Position.DistanceSquaredTo(point) < PerchProximity * PerchProximity)
                return i;
        }
        return -1;
    }

    private static int WaitForBird(Gulls flock, Vector3 point)
    {
        for (int frame = 0; frame < MaxFlightFrames; frame++)
        {
            flock._PhysicsProcess(StepSeconds);
            if (BirdAt(flock, point) is int i and >= 0) return i;
        }
        throw new InvalidOperationException("No gull settled on the stationary launch.");
    }

    private static void CheckRebase(Node3D coast, Gulls flock, int index)
    {
        var bird = flock.Observe(index);
        var shift = new Vector3(-1280, 0, 512);
        coast.GlobalPosition += shift;
        flock.Rebase(shift);
        var shifted = flock.Observe(index);
        if (shifted.Position != bird.Position + shift || shifted.Mode != bird.Mode)
            throw new InvalidOperationException("A perched gull lost its position or activity at rebase.");
    }

    private static void CheckHornStartle(Gulls flock, Marker3D bow, int index)
    {
        flock.StartleNearHorn(bow.GlobalPosition + Vector3.Right * 28);
        for (int i = 0; i < 12; i++) flock._PhysicsProcess(StepSeconds);
        if (flock.Observe(index).Mode != Activity.Perched)
            throw new InvalidOperationException("A distant horn disturbed the perch.");
        flock.StartleNearHorn(bow.GlobalPosition + Vector3.Back * 4);
        ExpectPushOff(flock, index);
    }

    private static void ExpectPushOff(Gulls flock, int index)
    {
        for (int i = 0; i < 16; i++)
        {
            flock._PhysicsProcess(StepSeconds);
            if (flock.Observe(index).Mode == Activity.PushOff) return;
        }
        throw new InvalidOperationException("A perched gull missed the keyed takeoff sequence.");
    }
}
