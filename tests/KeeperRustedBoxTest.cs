using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperRustedBoxTest : WatchStartupTest
{
    private const KeeperHand Left = KeeperHand.Left, Right = KeeperHand.Right;
    private const string Use = "patrol_interact", StepBack = "survey_back";
    private const float StandOff = .55f, GripTolerance = .05f, TimingSlack = .25f;
    private const float BeyondArmReach = .98f, RearStandOff = -.43f;
    private const float LipOcclusionFraction = .86f, ProbeDriftTolerance = .025f;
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
            await CheckPryGates(spike);
            await CheckWalkingAbort(spike);
            await CheckOcclusionAbort(spike);
            await CheckHandPreemption(spike);
            await CheckTreeExit(spike);
            await CheckPopCancellation(spike);
            await CheckPry(spike);
            await CheckCreak();
            CheckSalvageCell();
            await CheckTakeOrder(spike);
        }
        finally { await ClosePatrol(); }
        GD.Print("Rusted box passed reach and occlusion, spike loan and return, sealed and open cancellation, sound, and salvage order.");
        Quit();
    }

    private async Task StandAtBox()
    {
        await FaceLip(StandOff);
        await Until(() => Hands.GetHeld(Left) is MarineRadioItem && Hands.GetHeld(Right) != null,
            "The keeper did not settle with both hands full at the front of the locker.");
        Require(_box.State == RustedBoxState.Closed, "The locker must start rusted shut.");
    }

    private async Task FaceLip(float standoff)
    {
        var feet = _box.ToGlobal(new Vector3(0, 0, -standoff)) + Vector3.Up * .07f;
        var view = _box.LipPoint - feet - Vector3.Up * SurveyWalker.EyeHeight;
        float yaw = Mathf.Atan2(-view.X, -view.Z);
        float pitch = Mathf.Atan2(view.Y, new Vector2(view.X, view.Z).Length());
        Player.PlaceVoyager(feet, yaw, pitch, Vector3.Zero);
        await AimAt(_box.LipPoint);
        await Frames(6);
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

    private async Task CheckPryGates(MarlinspikeItem spike)
    {
        await FaceLip(BeyondArmReach);
        CheckPryRejected(spike, "an aimed stance beyond the two palm contacts");
        await FaceLip(RearStandOff);
        CheckPryRejected(spike, "the far side of the locker");
        await StandAtBox();
        var feetBefore = Player.GlobalPosition;
        var blocker = BlockLip();
        try
        {
            await Frames(2);
            Require(Player.GlobalPosition.DistanceTo(feetBefore) < ProbeDriftTolerance,
                "The sight blocker displaced the keeper before the occlusion check.");
            CheckPryRejected(spike, "a collider covering the wedge marker");
        }
        finally { blocker.Free(); }
    }

    private void CheckPryRejected(MarlinspikeItem spike, string condition)
    {
        var aim = PatrolInteractionChoice.Aim(PatrolInteractionKind.PryRustedBox, _box, _box.LipPoint, Player.Lens, "probe");
        Require(aim.Facing > .85f && aim.DistanceSquared < 1.6f * 1.6f, $"The probe does not face the box at {condition}.");
        Require(Player.InteractionFocus.Kind != PatrolInteractionKind.PryRustedBox && !_box.BeginPry(Player, Right),
            $"The locker accepted {condition}.");
        Require(Hands.GetHeld(Right) == spike && Hands.GetEquipped(Right) == spike, "A failed pry displaced the spike.");
    }

    private StaticBody3D BlockLip()
    {
        var center = Player.Lens.GlobalPosition.Lerp(_box.LipPoint, LipOcclusionFraction);
        var wall = new StaticBody3D { Position = center, CollisionMask = 0 };
        wall.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(.05f, .20f, .05f) } });
        Root.AddChild(wall);
        return wall;
    }

    private async Task StartPry(MarlinspikeItem spike)
    {
        await Until(() => Player.InteractionFocus.Kind == PatrolInteractionKind.PryRustedBox, "The locker did not offer the pry.");
        await Tap(Use);
        Require(_box.State == RustedBoxState.Prying && _box.WedgedSpike == spike && Hands.GetEquipped(Right) == spike,
            "Interact did not wedge the original, still-assigned marlinspike.");
        Require(!_box.OpenForSave && Hands.GetHeld(Right) == null, "The sealed pry did not loan the held tool.");
    }

    private async Task CheckWalkingAbort(MarlinspikeItem spike)
    {
        await StartPry(spike);
        await Tap(Use);
        Require(Player.HeldMagnification == 1f && _box.State == RustedBoxState.Prying,
            "A second interact interrupted the pry or activated observation.");
        Input.ActionPress(StepBack);
        try { await Until(() => _box.State == RustedBoxState.Closed, "Stepping away did not abort the pry."); }
        finally { Input.ActionRelease(StepBack); }
        await WaitForClosed(spike);
        await StandAtBox();
    }

    private async Task CheckOcclusionAbort(MarlinspikeItem spike)
    {
        await StartPry(spike);
        await Frames(30);
        var feetBefore = Player.GlobalPosition;
        var wall = BlockLip();
        try
        {
            await WaitForClosed(spike);
            Require(Player.GlobalPosition.DistanceTo(feetBefore) < ProbeDriftTolerance,
                "The sight blocker moved the keeper during the pry.");
        }
        finally { wall.Free(); }
    }

    private async Task CheckHandPreemption(MarlinspikeItem spike)
    {
        await StartPry(spike);
        Player.HandActions.Release(Left);
        _box.Abort();
        await WaitForClosed(spike);
    }

    private async Task CheckTreeExit(MarlinspikeItem spike)
    {
        await StartPry(spike);
        var parent = _box.GetParent();
        parent.RemoveChild(_box);
        Require(_box.WedgedSpike == null && Hands.GetEquipped(Right) == spike && !spike.IsQueuedForDeletion(),
            "A departing box kept its borrowed marlinspike.");
        parent.AddChild(_box);
        await WaitForClosed(spike);
    }

    private async Task WaitForClosed(MarlinspikeItem spike)
    {
        await Until(() => _box.State == RustedBoxState.Closed && Hands.GetHeld(Right) == spike && _box.LidSettled,
            "Canceling a sealed pry did not return the spike and shut the lid.");
        Require(!_box.OpenForSave && _box.LidAngle < .01f && KeeperHands.All.All(Player.HandActions.IsFree),
            "A canceled sealed pry left an open lid or retained a hand action.");
    }

    private async Task CheckPopCancellation(MarlinspikeItem spike)
    {
        await StartPry(spike);
        await Until(() => _box.OpenForSave, "The seal did not pop.");
        Require(_box.State == RustedBoxState.Prying, "The save has no interval to observe the popped seal during follow-through.");
        _box.Abort();
        await Until(() => Hands.GetHeld(Right) == spike && _box.LidSettled, "Box canceled after pop did not return the tool or settle.");
        Require(_box.State == RustedBoxState.Open && _box.OpenForSave && _box.LidAngle > 1.5f,
            "Cancellation after the seal popped closed the lid.");
        _box.RestoreInventory(open: false, _box.Contents);
    }

    private async Task CheckPry(MarlinspikeItem spike)
    {
        await StartPry(spike);
        float elapsed = 4f / Engine.PhysicsTicksPerSecond, minLever = 0, maxLever = 0;
        GripTracking worst = default;
        while (_box.State == RustedBoxState.Prying)
        {
            Require(elapsed < RustedBox.PryDuration + TimingSlack, "The pry overran its struggle.");
            float lever = spike.GlobalBasis.Y.AngleTo(_box.GlobalBasis.Y);
            (minLever, maxLever) = (minLever == 0 ? lever : Mathf.Min(minLever, lever), Mathf.Max(maxLever, lever));
            if (elapsed is > TrackFrom and < TrackUntil)
            {
                var tracking = TrackingError(spike);
                if (tracking.Error > worst.Error) worst = tracking with { Time = elapsed };
            }
            await Frames(1);
            elapsed += 1f / Engine.PhysicsTicksPerSecond;
        }
        Require(_box.State == RustedBoxState.Open, "The pry did not open the locker.");
        Require(elapsed > RustedBox.PryDuration - TimingSlack, $"The pry finished too early at {elapsed:0.00}s.");
        Require(worst.Error < GripTolerance,
            $"The {worst.Hand} palm drifted {worst.Error:0.000}m off the shaft at {worst.Time:0.00}s " +
            $"with {worst.WristDistance:0.000}m shoulder-to-wrist demand.");
        Require(maxLever - minLever > .2f, "The lever did not work through the jerks.");
        await Until(() => _box.LidSettled && _box.LidAngle > 1.5f, "The lid did not spring open and settle on its stop.");
        await Until(() => Hands.GetHeld(Right) == spike, "The marlinspike did not come back to hand.");
    }

    private async Task CheckCreak()
    {
        var player = _box.GetNode<AudioStreamPlayer3D>("LidCreak");
        var hinge = (AudioStreamWav)player.Stream;
        Require(hinge != _box.Creak && hinge.LoopMode == AudioStreamWav.LoopModeEnum.Disabled &&
            _box.Creak.LoopMode == AudioStreamWav.LoopModeEnum.Forward, "The locker and porch share a playback loop setting.");
        await Frames(Mathf.CeilToInt((float)(hinge.GetLength() / player.PitchScale) * Engine.PhysicsTicksPerSecond));
        Require(!player.Playing && _box.LidSettled, "The locker creaked after the lid settled and the full clip elapsed.");
    }

    private void CheckSalvageCell()
    {
        var item = _box.Contents[0];
        var view = Player.Lens.GlobalTransform;
        try
        {
            Player.Lens.GlobalPosition = _box.ToGlobal(new Vector3(0, .72f, -.60f));
            Player.Lens.LookAt(item.GlobalPosition);
            Require(!_box.CanTake(Player, item), "The front panel failed to occlude the salvage behind it.");
        }
        finally { Player.Lens.GlobalTransform = view; }
    }

    private readonly record struct GripTracking(float Error, KeeperHand Hand, float WristDistance, float Time = 0);

    private GripTracking TrackingError(MarlinspikeItem spike)
    {
        GripTracking worst = default;
        foreach (var hand in KeeperHands.All)
        {
            Require(_body.SourceOf(hand) == KeeperHandPoseSource.Device, $"The {hand} hand is not driven by the pry.");
            var target = _box.ShaftGrip(hand, spike.GetGlobalTransformInterpolated().Orthonormalized());
            float error = Hands.PalmTransform(hand).Origin.DistanceTo(target.Origin);
            if (error > worst.Error) worst = new(error, hand, WristDistance(hand, spike, target));
        }
        return worst;
    }

    private float WristDistance(KeeperHand hand, MarlinspikeItem spike, Transform3D target)
    {
        var rig = _body.GetNode<Skeleton3D>("Model/Skeleton3D");
        string arm = hand == Left ? "ArmL" : "ArmR";
        var shoulder = rig.GetGlobalTransformInterpolated() * rig.GetBoneGlobalPose(KeeperBody.RequireBone(rig, arm)).Origin;
        var wrist = target.Origin - target.Basis * KeeperArmSolver.SocketOffset(hand, spike.Profile.Grip);
        return shoulder.DistanceTo(wrist);
    }

    private async Task CheckTakeOrder(MarlinspikeItem spike)
    {
        await Until(() => Hands.GetHeld(Left) is MarineRadioItem, "The radio was not drawn back after the pry.");
        var radio = Hands.Unequip(Left);
        var compass = Hands.Unhook(ChestHook.Right);
        Require(compass is CompassItem && Hands.FirstEmptyHook() == ChestHook.Right,
            "Only the freed right hook should be empty once the compass is unhooked.");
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
        compass.Free();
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
