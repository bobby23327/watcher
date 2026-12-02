using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WatchSupplyCratesTest : WatchStartupTest
{
    private const string RightUse = "keeper_use_right", LeftUse = "keeper_use_left", Interact = "patrol_interact";
    private const string CrateScene = "res://world/interaction/supplies/breakable_supply_crate.tscn";
    private const string CoastScene = "res://world/voyage/island/kittiwake_coast.tscn";
    private const int SeedSamples = 2048;
    private const float MinimumSampleRate = .45f, MaximumSampleRate = .55f;
    private const float StandOff = .85f, SafeLandingAboveDeck = .07f, FarStandOff = 2.2f;
    private const int SettleFrames = 12, SwingFrames = 30, BeforeContactFrames = 5;
    private const int TimeoutSeconds = 6;
    private BreakableSupplyCrate _crate;
    private SupplyInventory Inventory => Game.Voyage.Supplies;
    private SupplyBoxState State => Inventory.ReadBox(_crate.SourceId);
    private Vector3 AimPoint => _crate.ToGlobal(new Vector3(0, .60f, 0));

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        try
        {
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot stage a calm supply jetty.");
            await Until(() => Game.Voyage.AllowsHandInput, "Voyage hand controls never became active.");
            _crate = Station.GetNode<BreakableSupplyCrate>("Harbour/SupplyJetty/WatchSupplyCrate");
            CheckDefinitions();
            await CheckMissedStrikes();
            await CheckHitTiming();
            await BreakCrate();
            await CheckPickup();
            await CheckTimbersRetire();
        }
        finally { await ClosePatrol(); }
        GD.Print("Both supply definitions, hit gates, three-hit fracture, timber pool and physical pickup passed.");
        Quit();
    }

    private void CheckDefinitions()
    {
        var kittiwake = GD.Load<PackedScene>(CoastScene).Instantiate<Node3D>();
        var remote = kittiwake.GetNode<BreakableSupplyCrate>("KittiwakeSupplyCrate");
        Require(_crate.SourceId == VoyageSupplyState.WatchBoxId && remote.SourceId == VoyageSupplyState.KittiwakeBoxId,
            "Each coast needs its own persistent supply source.");
        var table = _crate.DropTable;
        int watchCards = 0, remoteCards = 0;
        bool separateRolls = false;
        for (int seed = 0; seed < SeedSamples; seed++)
        {
            var watch = table.Resolve(seed, _crate.SourceId);
            var remoteDrop = remote.DropTable.Resolve(seed, remote.SourceId);
            Require(watch == table.Resolve(seed, _crate.SourceId), "A crate rerolled with the same seed and source.");
            if (watch.DropStatus == SupplyDropStatus.Available) watchCards++;
            if (remoteDrop.DropStatus == SupplyDropStatus.Available) remoteCards++;
            separateRolls |= watch != remoteDrop;
        }
        Require(InExpectedRange(watchCards) && InExpectedRange(remoteCards), "Both crate drops should be close to half cards.");
        Require(separateRolls, "Both crates share the same seeded card sequence.");
        kittiwake.Free();
    }

    private static bool InExpectedRange(int count) =>
        count >= SeedSamples * MinimumSampleRate && count <= SeedSamples * MaximumSampleRate;

    private async Task CheckMissedStrikes()
    {
        await StandAt(-StandOff);
        await Swing(RightUse);
        Require(State.Damage == 0, "A lantern damaged the crate.");
        Player.Hands.TransferAtHook(KeeperHand.Right, ChestHook.MiddleRight);
        await Until(() => Player.Hands.GetHeld(KeeperHand.Right) is MarlinspikeItem, "The marlinspike was not drawn.");
        await Swing(LeftUse);
        Require(State.Damage == 0, "The other hand's press damaged the crate.");

        await StandAt(-StandOff, -FarStandOff);
        await Swing(RightUse);
        Require(State.Damage == 0, "A strike reached the crate from too far away.");
        await StandAt(-StandOff);
        await CheckOccludedStrike();
    }

    private async Task CheckOccludedStrike()
    {
        var wall = new StaticBody3D();
        wall.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(.24f, .24f, .24f) } });
        Game.AddChild(wall);
        wall.GlobalPosition = Player.Lens.GlobalPosition.Lerp(AimPoint, .5f);
        await Frames(BeforeContactFrames);
        await Swing(RightUse);
        Require(State.Damage == 0, "A strike passed through a solid blocker.");
        wall.QueueFree();
        await Frames(BeforeContactFrames);
    }

    private async Task CheckHitTiming()
    {
        SendUse(true);
        await Frames(BeforeContactFrames);
        Require(State.Damage == 0, "The input event damaged the crate before the swing reached contact.");
        await Frames(SwingFrames);
        Require(State.Damage == 1 && _crate.GetNode<Node3D>("Model/LidCrack").Visible,
            "A held press should deliver one hit and show the first crack.");
        SendUse(false);
        await Frames(BeforeContactFrames);

        SendUse(true);
        await Frames(BeforeContactFrames);
        Player.Hands.ToggleStowed(KeeperHand.Right);
        SendUse(false);
        await Frames(SwingFrames);
        Require(State.Damage == 1, "A spike which was stowed before contact delivered a hit.");
        Player.Hands.ToggleStowed(KeeperHand.Right);
        await Until(() => Player.Hands.GetHeld(KeeperHand.Right) is MarlinspikeItem, "The marlinspike did not return to hand.");
    }

    private async Task BreakCrate()
    {
        var alwaysDrops = (SupplyDropTable)_crate.DropTable.Duplicate();
        alwaysDrops.EmptyWeight = 0;
        _crate.DropTable = alwaysDrops;
        await Swing(RightUse);
        Require(State.Damage == 2 && _crate.GetNode<Node3D>("Model/SplitLid").Visible,
            "The second hit should split the lid.");
        await Swing(RightUse);
        Require(State.Damage == SupplyBoxState.BrokenDamage && State.DropStatus == SupplyDropStatus.Available,
            "The third hit did not resolve the crate's card drop.");
        Require(_crate.GetNode<CollisionShape3D>("Shell").Disabled && !_crate.GetNode<Node3D>("Model").Visible,
            "The fractured crate still blocks the deck.");
        var timbers = Timbers();
        Require(timbers.Length == 4 && timbers.All(body => body.Visible && !body.Freeze),
            "The fracture did not scatter exactly four physical timbers.");
        await ReplaceCrate();
    }

    private RigidBody3D[] Timbers() =>
        Game.Voyage.GetNode<SupplyCrateTimbers>("SupplyCrateTimbers").GetChildren().OfType<RigidBody3D>().ToArray();

    private async Task CheckTimbersRetire()
    {
        var timbers = Timbers();
        await Until(() => timbers.All(body => !body.Visible && body.Freeze && body.CollisionMask == 0),
            "The four timbers did not retire into the pool.");
    }

    private async Task CheckPickup()
    {
        var pickup = _crate.GetNode<SupplyPickup>("DropPoint/SaveCard");
        Require(pickup.ItemId == VoyageSupplyState.SaveCardId && Inventory.SaveCards == VoyageSupplyState.StarterCards,
            "A physical card must be claimed before it credits inventory.");
        await AimAt(pickup.GlobalPosition);
        await Until(() => Player.InteractionFocus.Kind == PatrolInteractionKind.TakeSupplyDrop, "The visible card offered no pickup.");
        await Tap(Interact);
        Require(State.DropStatus == SupplyDropStatus.Claimed && Inventory.SaveCards == VoyageSupplyState.StarterCards + 1,
            "The physical pickup did not add exactly one card.");
        await ReplaceCrate();
        Require(_crate.GetNode("DropPoint").GetChildCount() == 0 && _crate.GetNode<CollisionShape3D>("Shell").Disabled,
            "A restored claimed source respawned its crate or card.");
    }

    private async Task ReplaceCrate()
    {
        var replacement = GD.Load<PackedScene>(CrateScene).Instantiate<BreakableSupplyCrate>();
        replacement.SourceId = _crate.SourceId;
        replacement.DropTable = _crate.DropTable;
        replacement.Transform = _crate.Transform;
        var parent = _crate.GetParent();
        _crate.QueueFree();
        await ToSignal(_crate, Node.SignalName.TreeExited);
        _crate = replacement;
        parent.AddChild(_crate);
        await Frames(BeforeContactFrames);
    }

    private async Task StandAt(float x, float z = 0f)
    {
        var feet = _crate.ToGlobal(new Vector3(x, SafeLandingAboveDeck, z));
        Player.PlaceVoyager(feet, Player.VoyageYaw, 0, Vector3.Zero);
        await Frames(SettleFrames);
        await AimAt(AimPoint);
    }

    private async Task Swing(string action)
    {
        await Tap(action);
        await Frames(SwingFrames);
    }

    private static void SendUse(bool pressed)
    {
        using var input = new InputEventAction { Action = RightUse, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private async Task Frames(int frames)
    {
        for (int i = 0; i < frames; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task Until(Func<bool> ready, string failure)
    {
        for (int i = 0; i < TimeoutSeconds * Engine.PhysicsTicksPerSecond; i++)
        {
            if (ready()) return;
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        throw new TimeoutException(failure);
    }
}
