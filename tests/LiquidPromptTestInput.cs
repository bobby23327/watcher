using Godot;
using System;
using System.Threading.Tasks;

internal static class LiquidPromptTestInput
{
    private static readonly TimeSpan RevealTimeout = TimeSpan.FromSeconds(5);

    internal static LiquidPrompt Find(Main game) => game.GetNode<LiquidPrompt>("PatrolPresentation/LiquidPrompt");

    internal static Task WaitForReveal(LiquidPrompt prompt, LiquidPromptKind kind) =>
        WaitFor(prompt.GetTree(), () =>
        {
            if (prompt.Kind != kind)
                throw new InvalidOperationException($"Expected the {kind} prompt, found {prompt.Kind}.");
            return prompt.IsInteractive;
        }, RevealTimeout, $"The {kind} prompt did not finish revealing its choices.");

    internal static async Task WaitFor(SceneTree tree, Func<bool> ready, TimeSpan timeout, string failure)
    {
        ulong started = Time.GetTicksMsec();
        while (!ready())
        {
            if (Time.GetTicksMsec() - started >= timeout.TotalMilliseconds) throw new TimeoutException(failure);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    internal static void Choose(LiquidPrompt prompt, LiquidPromptSlot slot)
    {
        if (!prompt.IsInteractive) throw new InvalidOperationException($"The {prompt.Kind} prompt is not interactive.");
        Click(prompt.ButtonFor(slot));
    }

    internal static void Click(Button button)
    {
        if (!button.IsVisibleInTree() || button.Disabled)
            throw new InvalidOperationException($"Button {button.Name} is unavailable.");
        var viewport = button.GetViewport();
        var point = button.GetGlobalTransformWithCanvas() * (button.Size * 0.5f);
        using var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point };
        using var down = new InputEventMouseButton
        {
            ButtonIndex = MouseButton.Left, ButtonMask = MouseButtonMask.Left, Pressed = true,
            Position = point, GlobalPosition = point,
        };
        using var up = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = point, GlobalPosition = point };
        viewport.PushInput(motion, true);
        viewport.PushInput(down, true);
        viewport.PushInput(up, true);
    }

    internal static void Press(Viewport viewport, Key key)
    {
        using var down = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true };
        using var up = new InputEventKey { PhysicalKeycode = key, Keycode = key };
        viewport.PushInput(down);
        viewport.PushInput(up);
    }
}
