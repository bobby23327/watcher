using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperRustedBoxTest : WatchStartupTest
{
    private const KeeperHand Left = KeeperHand.Left, Right = KeeperHand.Right;
    private const string Use = "patrol_interact";
    private const float StandOff = .55f, GripTolerance = .05f, TimingSlack = .25f;
    // Contacts own the palms once the radio has been stowed out of the way and the arm spring has locked.
    private const float TrackFrom = .8f, TrackUntil = 1.3f;
    private KeeperHands Hands => Player.Hands;
    private RustedBox _box;
    private KeeperBody _body;

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        try
        {
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot stage a calm quay.");
            await Until(() => Game.Voyage.AllowsHandInput, "Voyage startup never released the patrol hand controls.");
            _box = Station.FindChildren("*", "", true, false).OfType<RustedBox>().Single();
            _body = Player.GetNode<KeeperBody>("Keeper");
            await StandAtBox();
            await CheckNoSpikeNoOffer();
            var spike = await DrawSpike();
            await CheckAbort(spike);
            await CheckPry(spike);
            await CheckTakeOrder(spike);
        }
        finally { await ClosePatrol(); }
        GD.Print("Rusted box passed offer gating, abort, two-hand pry timing, lid, salvage hand-hook-refuse order and no reopen.");
        Quit();
    }

    private Vector3 Stand => _box.ToGlobal(new Vector3(0, 0, -StandOff)) + Vector3.Up * .07f;

    private async Task StandAtBox()
    {
        var toBox = _box.GlobalBasis * Vector3.Back;
        Player.PlaceVoyager(Stand, Mathf.Atan2(-toBox.X, -toBox.Z), 0, Vector3.Zero);
        try { await Until(() => Hands.GetHeld(Left) is MarineRadioItem && Hands.GetHeld(Right) != null, ""); }
        catch (TimeoutException)
        {
            throw new TimeoutException($"The keeper did not settle with both hands full at {Player.GlobalPosition} " +
                $"({Player.CurrentMedium}, {Player.CurrentMovement}); box at {_box.GlobalPosition}, " +
                $"held {Hands.GetHeld(Left)?.Name}/{Hands.GetHeld(Right)?.Name}.");
        }
        await AimAt(_box.LipPoint);
        await Frames(6);
        Require(_box.State == RustedBoxState.Closed, "The locker must start rusted shut.");
    }

    private async Task CheckNoSpikeNoOffer()
    {
        for (int i = 0; i < 20; i++)
        {
            Require(Player.InteractionFocus.Kind is not (PatrolInteractionKind.PryRustedBox or PatrolInteractionKind.TakeBoxItem),
                "The locker offered an action without a marlinspike in hand.");
            await Frames(1);
        }
    }

    private async Task<MarlinspikeItem> DrawSpike()
    {
        var spike = Hands.OnHook(ChestHook.MiddleRight) as MarlinspikeItem;
        Require(spike != null, "The marlinspike must start on the middle-right hook.");
        Require(Hands.Operation(Right, ChestHook.MiddleRight) == HookOperation.Exchange, "The right hand cannot swap lantern for spike.");
        Hands.TransferAtHook(Right, ChestHook.MiddleRight);
        Require(Hands.GetHeld(Right) == spike && Hands.OnHook(ChestHook.MiddleRight) is HurricaneLanternItem,
            "The lantern and marlinspike did not exchange.");
        await Until(() => Player.InteractionFocus.Kind == PatrolInteractionKind.PryRustedBox, "撬开锈箱 was not offered with a held marlinspike.");
        return spike;
    }

    private async Task CheckAbort(MarlinspikeItem spike)
    {
        await Tap(Use);
        Require(_box.State == RustedBoxState.Prying && _box.WedgedSpike == spike, "Interact did not wedge the marlinspike.");
        await Frames(12);
        Player.PlaceVoyager(Stand + _box.GlobalBasis * Vector3.Forward * .3f, Player.GlobalRotation.Y, 0, Vector3.Zero);
        await Frames(2);
        Require(_box.State == RustedBoxState.Closed, "Stepping away did not abort the pry.");
        await Until(() => Hands.GetHeld(Right) == spike && _box.LidSettled && _box.LidAngle < .01f,
            "An aborted pry must return the spike and let the lid fall shut.");
        await StandAtBox();
        await Until(() => Player.InteractionFocus.Kind == PatrolInteractionKind.PryRustedBox, "The pry was not offered again after an abort.");
    }

    private async Task CheckPry(MarlinspikeItem spike)
    {
        await Tap(Use);
        Require(_box.State == RustedBoxState.Prying, "Interact did not start the pry.");
        float elapsed = 4f / Engine.PhysicsTicksPerSecond, worst = 0, minLever = 0, maxLever = 0;
        while (_box.State == RustedBoxState.Prying)
        {
            Require(elapsed < RustedBox.PryDuration + TimingSlack, "The pry overran its struggle.");
            float lever = spike.GlobalBasis.Y.AngleTo(_box.GlobalBasis.Y);
            (minLever, maxLever) = (minLever == 0 ? lever : Mathf.Min(minLever, lever), Mathf.Max(maxLever, lever));
            if (elapsed is > TrackFrom and < TrackUntil) worst = Mathf.Max(worst, TrackingError(spike));
            await Frames(1);
            elapsed += 1f / Engine.PhysicsTicksPerSecond;
        }
        Require(_box.State == RustedBoxState.Open, "The pry did not open the locker.");
        Require(elapsed > RustedBox.PryDuration - TimingSlack, $"The pry finished too early at {elapsed:0.00}s.");
        Require(worst < GripTolerance, $"A palm drifted {worst:0.000}m off the shaft during the struggle.");
        Require(maxLever - minLever > .2f, "The lever did not work through the jerks.");
        await Until(() => _box.LidSettled && _box.LidAngle > 1.5f, "The lid did not spring open and settle on its stop.");
        await Until(() => Hands.GetHeld(Right) == spike, "The marlinspike did not come back to hand.");
    }

    private float TrackingError(MarlinspikeItem spike)
    {
        float worst = 0;
        foreach (var hand in KeeperHands.All)
        {
            Require(_body.SourceOf(hand) == KeeperHandPoseSource.Device, $"The {hand} hand is not driven by the pry.");
            var target = _box.ShaftGrip(hand, spike.GetGlobalTransformInterpolated().Orthonormalized()).Origin;
            worst = Mathf.Max(worst, Hands.PalmTransform(hand).Origin.DistanceTo(target));
        }
        return worst;
    }

    private async Task CheckTakeOrder(MarlinspikeItem spike)
    {
        await Until(() => Hands.GetHeld(Left) is MarineRadioItem, "The radio was not drawn back after the pry.");
        var radio = Hands.Unequip(Left);
        Require(Hands.FirstEmptyHook() == ChestHook.Right, "Only the right hook should be free.");
        var first = await TakeNext();
        Require(Hands.GetHeld(Left) == first, $"{first.DisplayLabel} did not go into the empty left hand.");
        var second = await TakeNext();
        Require(Hands.OnHook(ChestHook.Right) == second, $"{second.DisplayLabel} did not go onto the empty hook.");
        int remaining = _box.Contents.Count;
        var third = await TakeItem(_box.Contents[0]);
        Require(_box.Contents.Count == remaining && third.GetParent().GetParent() == _box &&
            _box.LastHint == UiText.Label("UI_HANDS_HOOKS_FULL"),
            "A full keeper must be refused with a hint and leave the salvage in the locker.");
        Require(Hands.GetHeld(Right) == spike, "Taking salvage disturbed the marlinspike hand.");
        await AimAt(_box.LipPoint);
        for (int i = 0; i < 20; i++)
        {
            Require(Player.InteractionFocus.Kind != PatrolInteractionKind.PryRustedBox, "An open locker offered the pry again.");
            await Frames(1);
        }
        radio.Free();
    }

    private async Task<HandheldItem> TakeNext()
    {
        var item = await TakeItem(_box.Contents[0]);
        Require(item.HookGrip != null && item.HasGrip(Left) && item.HasGrip(Right), $"{item.DisplayLabel} is not hookable salvage.");
        Require(!_box.Holds(item), $"{item.DisplayLabel} stayed in the locker.");
        return item;
    }

    // Neighbouring salvage can win the focus by a hair, so the test takes whichever item the prompt names.
    private async Task<HandheldItem> TakeItem(HandheldItem aim)
    {
        await AimAt(aim.GlobalPosition);
        await Until(() => Player.InteractionFocus.Kind == PatrolInteractionKind.TakeBoxItem, $"取出物品 was not offered near {aim.DisplayLabel}.");
        var item = (HandheldItem)GodotObject.InstanceFromId(Player.InteractionFocus.TargetId);
        Require(_box.Holds(item), $"The 取出物品 prompt names {item.DisplayLabel}, which is not in the locker.");
        await Tap(Use);
        return item;
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task Until(Func<bool> check, string failure, int seconds = 4)
    {
        for (int i = 0; i < seconds * Engine.PhysicsTicksPerSecond; i++)
        {
            if (check()) return;
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        throw new TimeoutException(failure);
    }
}
