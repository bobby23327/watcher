using Godot;
using System;
using System.Threading.Tasks;

internal sealed class StartupInputProbe(SceneTree tree, Main game)
{
    private const string SideStep = "survey_right";
    private const float StepMeters = 0.1f;
    private const float LadderEntrySubmersion = 0.16f;
    private const float DriveThrottle = 0.9f;
    private const ulong InputTimeoutMs = 60000;

    internal Task WaitForControl() => WaitFor(() => game.Player.HasControlInput,
        "The player must accept input at the restored position.");

    internal Task<ulong> Walk()
    {
        var start = game.Player.GlobalPosition;
        return PressUntil(SideStep, () =>
        {
            var travel = game.Player.GlobalPosition - start;
            return game.Player.IsOnFloor() && new Vector2(travel.X, travel.Z).LengthSquared() >= StepMeters * StepMeters;
        }, "Starting footsteps did not move the player along the quay.");
    }

    internal async Task<ulong> Board()
    {
        var boat = game.Voyage.Boat;
        if (game.Player.Piloting || !game.Player.IsOnFloor() || boat.Mooring != BoatMooring.Anchored)
            throw new InvalidOperationException("The boarding probe requires the opening quay and anchored launch.");
        var ladder = boat.GetNode<PatrolLadder>("Deck/PortClimbLadder");
        VoyagePatrol.PlaceBesideLadder(game, ladder, SurveyWalker.WaterlineAtChest + LadderEntrySubmersion);
        await WaitFor(() => game.Player.CurrentMedium != SurveyWalker.Medium.Land, "The player did not enter the harbour water.");
        await VoyagePatrol.ClimbAboard(tree, game, ladder);
        ulong boardedAt = Time.GetTicksMsec();
        await ConfirmBoarded();
        VoyagePatrol.PlaceAtHelmApproach(game);
        return boardedAt;
    }

    internal async Task ConfirmBoarded()
    {
        await WaitFor(() => !game.Player.IsClimbing && !game.Player.PresentingBoatTransfer &&
            FootContacts.TryFloor(game.Player, out var floor) && floor.Collider == game.Voyage.Boat,
            "The player must finish the transfer and stand on the original launch.");
    }

    internal async Task<ulong> Drive()
    {
        if (!game.Player.Piloting || game.Voyage.Boat.Mooring != BoatMooring.Free)
            throw new InvalidOperationException("The throttle check must begin at the saved offshore helm.");
        SendThrottle(true);
        try
        {
            await WaitFor(() => game.Voyage.Boat.WakeInput.Throttle >= DriveThrottle,
                "W did not apply throttle to the restored launch.");
            return Time.GetTicksMsec();
        }
        finally { SendThrottle(false); }
    }

    private async Task<ulong> PressUntil(string action, Func<bool> reached, string failure)
    {
        Send(action, true);
        try
        {
            await WaitFor(reached, failure);
            return Time.GetTicksMsec();
        }
        finally { Send(action, false); }
    }

    private async Task WaitFor(Func<bool> reached, string failure)
    {
        ulong deadline = Time.GetTicksMsec() + InputTimeoutMs;
        do
        {
            await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            if (reached()) return;
        } while (Time.GetTicksMsec() < deadline);
        throw new TimeoutException(failure);
    }

    private static void Send(string action, bool pressed)
    {
        using var input = new InputEventAction { Action = action, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private static void SendThrottle(bool pressed)
    {
        using var input = new InputEventKey { PhysicalKeycode = Key.W, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }
}
