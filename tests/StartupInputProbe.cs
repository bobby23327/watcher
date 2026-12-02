using Godot;
using System;
using System.Threading.Tasks;

internal sealed class StartupInputProbe(SceneTree tree, Main game)
{
    private const string SideStep = "survey_right";
    private const string Interact = "patrol_interact";
    private const float StepMeters = 0.1f;
    private const float DeckTolerance = 0.7f;
    private const ulong InputTimeoutMs = 60000;

    internal Task WaitForControl() => WaitFor(() => game.Player.HasControlInput,
        "The player must accept input at the harbour.");

    internal Task<ulong> Walk()
    {
        var start = game.Player.GlobalPosition;
        return PressUntil(SideStep, () =>
        {
            var travel = game.Player.GlobalPosition - start;
            return game.Player.IsOnFloor() && new Vector2(travel.X, travel.Z).LengthSquared() >= StepMeters * StepMeters;
        }, "Starting footsteps did not move the player along the quay.");
    }

    internal Task<ulong> Board()
    {
        var deck = game.Voyage.Boat.DeckExit;
        bool ReachedDeck() => game.Player.GlobalPosition.DistanceTo(deck.GlobalPosition) < DeckTolerance;
        if (ReachedDeck()) throw new InvalidOperationException("Boarding must begin on the quay.");
        return PressUntil(Interact, ReachedDeck, "The interaction input did not board the moored launch.");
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
}
