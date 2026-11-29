using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public sealed partial class OffshoreEncountersTest : AsyncSceneTest
{
    private const string Interact = "patrol_interact";
    private const string Hook = "keeper_use_left";
    private static readonly Vector2 BowStance = new(0f, -3.47f);
    private static readonly Vector2 OffshoreBoat = new(1936f, -915f);
    private readonly string _savePath = $"user://offshore-encounters-{Guid.NewGuid():N}.json";
    private Main _game;
    private VoyageRuntime Voyage => _game.Voyage;
    private PatrolPlayer Player => _game.Player;
    private SurveyBoat Boat => Voyage.Boat;

    protected override async Task RunTest()
    {
        try
        {
            await Open();
            VerifyHydrography();
            await VerifyRates();
            VerifyFogDriftBound();
            VerifyStormCycle();
            await VerifyHookAndChart();
            await VerifyChartDestination();
            await VerifyMaintenance();
            VerifyStoredProgress();
        }
        finally
        {
            Send(Hook, false);
            await Close();
        }
        GD.Print("OffshoreEncountersTest passed: habitats, storm latch, rebased hook, chart and locker, dock repair and save.");
        Quit();
    }

    private async Task Open()
    {
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.VoyageSavePath = _savePath;
        _game.SuspendOnFocusLoss = false;
        Root.AddChild(_game);
        Voyage.SetPlayerActive(true);
        _game.Station.SetWeatherPreset(WeatherPreset.DeadCalm);
        await Ticks(4);
    }

    private async Task Close()
    {
        if (IsInstanceValid(_game))
        {
            _game.QueueFree();
            await ToSignal(_game, Node.SignalName.TreeExited);
            await ToSignal(this, SignalName.ProcessFrame);
        }
        string path = ProjectSettings.GlobalizePath(VoyageRuntime.SavePathForLayout(_savePath, VoyageChart.Load().BuoyLayout));
        File.Delete(path);
        File.Delete(path + ".bak");
    }

    private void VerifyHydrography()
    {
        var placement = new OffshorePlacement(Voyage.Chart);
        Require(Voyage.Chart.DepthAt(new Vector2(2410, -890)) > 60f, "The authored deep trough has no valid sounding.");
        Require(!float.IsFinite(Voyage.Chart.DepthAt(new Vector2(6000, -5900))), "Unsurveyed sea acquired a fictitious sounding.");
        Require(placement.SealSites.Count > 0, "The surveyed basalt coast supplied no haul-out sites.");
        foreach (var site in placement.SealSites)
            Require(placement.SealHeightAt(site) > 0f, "A seal resting point is off the exposed reef.");
    }

    private async Task VerifyRates()
    {
        var clock = _game.Station.Clock;
        Require(clock.SetRateMultiplier(0d) == Error.Ok, "The environment did not enter a hold.");
        double held = clock.PlaybackSeconds;
        await Ticks(8);
        Require(clock.PlaybackSeconds == held, "The offshore environment clock advanced during a hold.");
        Require(clock.SetRateMultiplier(20d) == Error.Ok, "The environment did not enter fast-forward.");
        await Ticks(15);
        Require(clock.PlaybackSeconds > held + 1d && Voyage.OffshoreStormCycle == 0,
            "Fast-forward did not progress, or the held weather preview generated a storm.");
        Require(clock.SetRateMultiplier(1d) == Error.Ok, "The environment did not resume at normal rate.");
    }

    private void VerifyStormCycle()
    {
        var placement = new OffshorePlacement(Voyage.Chart);
        var owner = new Node3D();
        Root.AddChild(owner);
        var manager = new StormFlotsamManager(owner, _game.Station.Ocean.Sea, placement);
        manager.Reset(19, null);
        manager.ObserveStorm(false, true, 2f, 25d, 25d, 0);
        manager.ObserveStorm(true, false, 0.5f, 30d, 55d, 0);
        Require(manager.StormCycle == 0, "A weather preview armed a storm cycle.");
        manager.ObserveStorm(true, true, 1.2f, 20d, 75d, 0);
        manager.ObserveStorm(true, false, 1.1f, 30d, 105d, 0);
        Require(manager.StormCycle == 0, "A lingering strong swell advanced the cycle.");
        manager.ObserveStorm(true, false, 0.85f, 30d, 135d, 0);
        manager.ObserveStorm(true, false, 0.85f, 31d, 166d, 0);
        Require(manager.StormCycle == 1, "A single settled storm must produce exactly one cycle.");
        VerifySalvagedContainer(manager);
        owner.QueueFree();
    }

    private void VerifyFogDriftBound()
    {
        const float dt = 1f / 60f;
        const float rate = 20f;
        var owner = new Node3D();
        Root.AddChild(owner);
        var air = new AirConditions(270f, 10.5f, 0f);
        var bank = new FogBank(owner, OffshoreBoat, new Random(19), air.Heading);
        var frame = new SeaPhenomenonFrame(0d, dt, Vector3.Zero, OffshoreBoat, Vector2.Right,
            Vector2.Zero, air, 0f, 0f, 1f, false, false, 0f);
        bank.Appear();
        for (int i = 0; i < 500; i++) bank.Step(frame, rate * dt);
        var end = owner.GetNode<Node3D>("DriftingFogBank").GlobalPosition;
        Require(new Vector2(end.X, end.Z).Length() <= FogBank.DriftLimitMeters + 0.01f && bank.Finished,
            "The fast-forward fog drift crossed its cleared route envelope.");
        owner.QueueFree();
    }

    private static void VerifySalvagedContainer(StormFlotsamManager manager)
    {
        var at = new Vector2(1120, -221);
        var boat = new Vector3(at.X, 0, at.Y + 7);
        manager.SetReplayItems([new(77, FlotsamKind.Container, at, 1.3f, 0f, 1f, 0f)]);
        manager.Step(boat, Vector2.Zero, 166d, 1f / 60f, true, 0, 0);
        Require(manager.TryGetHookTarget(77, out _), "A nearby container offered no salvage point.");
        manager.Collect(77, FlotsamKind.Container);
        manager.Step(boat, Vector2.Zero, 167d, 1f / 60f, true, 0, 0);
        Require(manager.Items.Length == 1 && !manager.TryGetHookTarget(77, out _),
            "Taking the wood liner removed the steel hull or allowed another claim.");
    }

    private async Task VerifyHookAndChart()
    {
        await EnterFixtureWater();
        var approach = OffshoreBoat - Vector2.Down * 5.10f;
        var wood = new FlotsamVisualItem(101, FlotsamKind.Driftwood, approach, 1.3f, 0f, 1f, 0f);
        Voyage.SetOffshoreReplayItems([wood]);
        await Ticks(8);
        await GetHook();
        await Catch(wood.Id);
        await Ticks(4);
        Require(!Voyage.TryOffshoreReplayHook(wood.Id, out _), "Recovered wood remained eligible for another grant.");
        await RecoverAttachedCanister(approach);
    }

    private async Task RecoverAttachedCanister(Vector2 approach)
    {
        var canister = new FlotsamVisualItem(102, FlotsamKind.Canister, approach, 0.34f, 0f, 1f, 0f);
        Voyage.SetOffshoreReplayItems([canister]);
        await Ticks(6);
        await Catch(canister.Id);
        await Ticks(62);
        var lifted = Boat.GetNode<MeshInstance3D>("HoistedCanister");
        Require(lifted.Visible, "The physical hook never lifted the suspended canister.");
        AimOnDeck(new(-0.30f, 1.5f), lifted.GlobalPosition);
        await Ticks(5);
        await Tap(Interact, 2);
        Require(!lifted.Visible, $"The canister did not open on deck. Interaction was {Player.InteractionFocus.Kind}.");
        Require(Boat.Panel.RecoveredNavigation.Visible, "The recovered paper chart was not displayed at the helm.");
    }

    private async Task VerifyChartDestination()
    {
        const string BuoyId = OffshorePlacement.ChartBuoyId;
        var buoys = Voyage.GetNode<VoyageBuoys>("Buoys");
        buoys.SeekMooring(BuoyId);
        PlaceAtChartMooring(buoys);
        Player.TakeHelm(Boat.Seat, Boat.Seat.GlobalRotation.Y, 0f);
        await Ticks(12);
        Voyage.ExecuteInteraction(PatrolInteractionKind.LeaveHelm);
        await Ticks(4);
        await GetHook();
        PlaceAtChartMooring(buoys);
        AimOnDeck(BowStance, buoys.RequireMooring(BuoyId).Position);
        await Ticks(3);
        await Tap(Hook, 30);
        Require(Voyage.TiedBuoyId == BuoyId, "The chart's mooring drum could not be secured by the physical hook.");
        var lid = buoys.RequireMooring(BuoyId).Body.GetNode<Node3D>("LockerLid");
        AimOnDeck(BowStance, lid.GlobalPosition);
        await Ticks(3);
        var choice = Voyage.InteractionChoices().Use;
        Require(choice.Kind == PatrolInteractionKind.ReadBuoyLocker,
            $"Expected locker focus at {Player.Lens.GlobalPosition.DistanceTo(lid.GlobalPosition):F2} m, found {choice.Kind}.");
        float closed = lid.Rotation.X;
        await Tap(Interact, 2);
        Require(!Mathf.IsEqualApprox(lid.Rotation.X, closed), "E did not open the chart's mooring locker.");
    }

    private void PlaceAtChartMooring(VoyageBuoys buoys)
    {
        const float LaunchToRing = 7.9f;
        const string BuoyId = OffshorePlacement.ChartBuoyId;
        var ring = buoys.RequireMooring(BuoyId);
        var lockerOffset = buoys.LockerPosition(BuoyId) - ring.Position;
        var outward = (lockerOffset with { Y = 0f }).Normalized();
        var at = ring.Position + outward * LaunchToRing;
        at.Y = _game.Station.SeaHeightAt(new(at.X, at.Z));
        float yaw = Mathf.Atan2(outward.X, outward.Z);
        Boat.Place(at, yaw, new(ring.Velocity.X, ring.Velocity.Z), BoatMooring.Free, Vector2.Zero, 0f);
    }

    private async Task EnterFixtureWater()
    {
        Vector3 local = Voyage.LocalPosition(new(OffshoreBoat.X, 0, OffshoreBoat.Y));
        local.Y = _game.Station.SeaHeightAt(new(local.X, local.Z));
        Boat.Place(local, 0, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0);
        Player.TakeHelm(Boat.Seat, 0, 0);
        await Ticks(8);
        Require(Voyage.Origin.Length() >= 1024f, "The fixture did not traverse the origin shift.");
        Voyage.ExecuteInteraction(PatrolInteractionKind.LeaveHelm);
        await Ticks(4);
        Require(!Player.Piloting, "The offshore fixture stayed at the helm.");
    }

    private async Task GetHook()
    {
        var rack = Boat.GetNode<Marker3D>("Deck/BoatHookRack");
        AimOnDeck(new(0.88f, -1.73f), rack.GlobalPosition);
        await Ticks(5);
        Voyage.ExecuteInteraction(PatrolInteractionKind.TakeBoatHook);
        Require(Voyage.CarryingBoatHook, $"The hook rack could not be used. Focus was {Player.InteractionFocus.Kind}.");
    }

    private async Task Catch(ulong id)
    {
        Require(Voyage.TryOffshoreReplayHook(id, out var at), $"Missing stable target {id}.");
        AimOnDeck(BowStance, at);
        await Ticks(4);
        Require(Voyage.AllowsHandInput && Voyage.HandleBoatHookUse(KeeperHand.Left, true), "The player could not extend the carried hook.");
        var tool = Boat.GetNode<BoatHook>("Deck/BoatHookRack/BoatHook");
        float tipDistance = float.PositiveInfinity;
        for (int i = 0; i < 38 && Voyage.TryOffshoreReplayHook(id, out at); i++)
        {
            await Ticks(1);
            tipDistance = Mathf.Min(tipDistance, tool.Throat(tool.AimPose(Player.Lens.GlobalTransform)).DistanceTo(at));
        }
        Voyage.HandleBoatHookUse(KeeperHand.Left, false);
        if (Voyage.TryOffshoreReplayHook(id, out at))
            throw new InvalidOperationException(HookFailure(id, at, tipDistance));
    }

    private string HookFailure(ulong id, Vector3 target, float tipDistance)
    {
        var eye = Player.Lens.GlobalPosition;
        var direction = target - eye;
        var exclude = new Godot.Collections.Array<Rid> { Player.GetRid() };
        using var nativeExclude = (Godot.Collections.Array)exclude;
        using var ray = PhysicsRayQueryParameters3D.Create(eye, target, Player.CollisionMask, exclude);
        ray.HitFromInside = true;
        using var hit = Player.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        var collider = hit.Count > 0 ? hit["collider"].AsGodotObject().ToString() : "clear";
        var notice = Voyage.GetNode<CanvasLayer>("VoyagePrompts").GetChild<Label>(0).Text;
        float facing = (-Player.Lens.GlobalBasis.Z).Dot(direction.Normalized());
        return $"Hook missed {id}. Tip {tipDistance:F2} m, eye {direction.Length():F2} m, facing {facing:F3}, ray {collider}. {notice}";
    }

    private void AimOnDeck(Vector2 stance, Vector3 target)
    {
        float floor = Boat.DeckProfile.FloorAt(stance.Y).Y + 0.045f;
        Vector3 feet = Boat.ToGlobal(new(stance.X, floor, stance.Y));
        Vector3 aim = (target - feet - Vector3.Up * SurveyWalker.EyeHeight).Normalized();
        Player.PlaceVoyager(feet, Mathf.Atan2(-aim.X, -aim.Z), Mathf.Asin(aim.Y), Vector3.Zero);
    }

    private async Task VerifyMaintenance()
    {
        var berth = Voyage.Chart.HomeBerth;
        Voyage.ExecuteInteraction(PatrolInteractionKind.Tie);
        Boat.Place(Voyage.LocalPosition(berth.Boat), berth.Yaw, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0);
        Player.TakeHelm(Boat.Seat, berth.Yaw, 0f);
        await Ticks(8);
        Voyage.ExecuteInteraction(PatrolInteractionKind.Tie);
        Require(Boat.Mooring == BoatMooring.Tied, "The returning boat could not secure the home berth.");
        Voyage.ExecuteInteraction(PatrolInteractionKind.LeaveHelm);
        await Ticks(4);
        Boat.RestoreOffshoreCondition(5, 0f);
        Voyage.ExecuteInteraction(PatrolInteractionKind.RepairOffshoreHull);
        Require(Boat.HullCondition == 60, "A damaged launch could not be made fit to return to sea.");
        Voyage.ExecuteInteraction(PatrolInteractionKind.RepairOffshoreHull);
        Require(Boat.HullCondition == 85, "A salvaged material was not applied to the hull.");
    }

    private void VerifyStoredProgress()
    {
        Require(Voyage.SaveNow(), "The offshore voyage did not save.");
        string path = VoyageRuntime.SavePathForLayout(_savePath, Voyage.Chart.BuoyLayout);
        var result = new VoyageStorage(path, Voyage.Chart).Load();
        var state = result.Snapshot?.Offshore;
        Require(state != null && state.BoatCondition == 85 && state.RepairParts == 0, "Repairs did not survive the voyage snapshot.");
        Require(state.CanisterProgress == OffshoreCanisterProgress.RecordRead &&
            Array.IndexOf(state.CollectedIds, 101UL) >= 0 && Array.IndexOf(state.CollectedIds, 102UL) >= 0,
            "Recovered items and the chart were not saved together.");
    }

    private async Task Tap(string action, int holdTicks)
    {
        Send(action, true);
        await Ticks(holdTicks);
        Send(action, false);
        await Ticks(3);
    }

    private static void Send(string action, bool pressed)
    {
        using var input = new InputEventAction { Action = action, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void Require(bool condition, string problem)
    {
        if (!condition) throw new InvalidOperationException(problem);
    }
}
