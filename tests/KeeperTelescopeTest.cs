using Godot;
using System;
using System.Threading.Tasks;

public partial class KeeperTelescopeTest : WatchStartupTest
{
    private const KeeperHand Left = KeeperHand.Left;
    private const float Magnified = 6, FovTolerance = .05f;
    private KeeperHands Hands => Player.Hands;
    private Vector3 Dock => Game.Voyage.Chart.HomeBerth.Land + Vector3.Up * .07f;
    private TelescopeItem _scope;
    private float _baseFov;

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        try
        {
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot stage calm weather.");
            Require(Station.Clock.SetHour(14) == Error.Ok && Station.Clock.SetRateMultiplier(0) == Error.Ok, "Cannot stage daylight.");
            await Until(() => Game.Voyage.AllowsHandInput, "Voyage startup never released the patrol hand controls.");
            Player.PlaceVoyager(Dock, Game.Voyage.Chart.HomeBerth.Yaw, 0, Vector3.Zero);
            await Until(() => Hands.GetHeld(Left) != null, "The radio never reached the left hand.");
            await CheckHooked();
            await TakeScope();
            await CheckRaise();
            CheckPolarizer();
            await CheckRing();
            await CheckLookScale();
            await CheckLower();
        }
        finally { await ClosePatrol(); }
        GD.Print("Telescope passed hook, raise, 6x lens, eyepiece, polarizer ring, look scale and lower checks.");
        Quit();
    }

    private async Task CheckHooked()
    {
        _scope = Hands.OnHook(ChestHook.MiddleLeft) as TelescopeItem;
        Require(_scope != null, "The starting telescope is not on the middle-left hook.");
        await Frames(10);
        _baseFov = Player.Lens.Fov;
        Require(_scope.Magnification == 1 && Player.HeldMagnification == 1 && !_scope.ViewVisible,
            "A hooked telescope must not magnify or show its eyepiece.");
    }

    private async Task TakeScope()
    {
        _scope = (TelescopeItem)Hands.Unhook(ChestHook.MiddleLeft);
        Game.AddChild(_scope);
        _scope.GlobalPosition = Player.GlobalPosition + Vector3.Up;
        Hands.ToggleStowed(Left);
        await Until(() => Hands.CanTakeIntoHand(Left, _scope), "The left hand never emptied for the telescope.");
        Hands.TakeIntoHand(Left, _scope);
        await Until(() => Hands.GetHeld(Left) == _scope, "The left hand never took the telescope.");
        await Frames(30);
        Require(_scope.Magnification == 1 && Mathf.Abs(Player.Lens.Fov - _baseFov) < FovTolerance && !_scope.ViewVisible,
            $"A lowered telescope changed the view: x{_scope.Magnification}, {Player.Lens.Fov} vs {_baseFov}.");
        Require(!((IKeeperItemInput)_scope).ReceiveItemInput(Wheel(MouseButton.WheelUp), Left) &&
            !Player.ReceiveInteractionInput(Wheel(MouseButton.WheelUp), true) && _scope.Filter == TelescopeFilter.Clear,
            "The wheel turned the ring of a lowered telescope.");
    }

    private async Task CheckRaise()
    {
        Use(true);
        await Frames(4);
        Require(_scope.IsUsing && _scope.Magnification is > 1 and < Magnified, "The telescope must ramp rather than snap to 6x.");
        await Frames(30);
        float expected = Mathf.RadToDeg(2 * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(_baseFov) * .5f) / Magnified));
        Require(Mathf.IsEqualApprox(_scope.Magnification, Magnified) && Player.HeldMagnification == _scope.Magnification,
            $"A raised telescope reported x{_scope.Magnification}.");
        Require(Mathf.Abs(Player.Lens.Fov - expected) < FovTolerance, $"Raised FOV {Player.Lens.Fov}, expected {expected}.");
        Require(_scope.ViewVisible, "The eyepiece overlay is hidden while raised.");
        var housing = _scope.GetNode<MeshInstance3D>("Model/Housing");
        Require(housing.Layers == 1u << 17, "The raised tube must leave the lens so it cannot clip the near plane.");
    }

    private void CheckPolarizer()
    {
        var sequence = new (InputEvent Input, TelescopeFilter Expected)[]
        {
            (Wheel(MouseButton.WheelUp), TelescopeFilter.Polarized), (Wheel(MouseButton.WheelDown), TelescopeFilter.Clear),
            (Pad(JoyButton.DpadDown), TelescopeFilter.Polarized), (Pad(JoyButton.DpadUp), TelescopeFilter.Clear),
            (Wheel(MouseButton.WheelDown), TelescopeFilter.Polarized),
        };
        foreach (var (input, expected) in sequence)
        {
            Require(Player.ReceiveInteractionInput(input, true), $"{input.AsText()} was not consumed by the raised telescope.");
            Require(_scope.Filter == expected, $"{input.AsText()} left the ring at {_scope.Filter}, expected {expected}.");
        }
        Require(Hands.GetHeld(Left) == _scope, "D-pad up swapped hands instead of turning the ring.");
    }

    private async Task CheckRing()
    {
        var ring = _scope.GetNode<Node3D>("Model/FrontRing");
        float start = ring.Rotation.Y;
        await Frames(20);
        Require(start < Mathf.Pi * .5f - .01f && Mathf.Abs(ring.Rotation.Y - Mathf.Pi * .5f) < .001f,
            $"The front ring did not turn to the polarizer: {start} -> {ring.Rotation.Y}.");
        Require(_scope.ViewVisible && _scope.Filter == TelescopeFilter.Polarized, "The polarizer hid the eyepiece.");
    }

    private async Task CheckLookScale()
    {
        float raised = await LookSweep();
        Use(false);
        await Frames(30);
        float lowered = await LookSweep();
        Require(Mathf.Abs(lowered / raised - Magnified) < .25f, $"Look rate lowered {lowered} vs raised {raised} is not {Magnified}x.");
        Use(true);
        await Frames(30);
    }

    private async Task<float> LookSweep()
    {
        float start = Player.VoyageYaw;
        Input.ActionPress("patrol_look_right");
        try { await Frames(12); }
        finally { Input.ActionRelease("patrol_look_right"); }
        await Frames(2);
        return Mathf.Abs(Mathf.AngleDifference(start, Player.VoyageYaw));
    }

    private async Task CheckLower()
    {
        Use(false);
        await Frames(30);
        Require(!_scope.IsUsing && _scope.Magnification == 1 && Player.HeldMagnification == 1, "Releasing use left the lens magnified.");
        Require(Mathf.Abs(Player.Lens.Fov - _baseFov) < FovTolerance, $"Lowered FOV {Player.Lens.Fov} did not return to {_baseFov}.");
        Require(!_scope.ViewVisible, "The eyepiece overlay stayed after lowering.");
        Require(!Player.ReceiveInteractionInput(Wheel(MouseButton.WheelUp), true) && _scope.Filter == TelescopeFilter.Polarized,
            "A lowered telescope still consumed the wheel.");
    }

    private void Use(bool down)
    {
        using var input = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down,
            Position = Root.GetVisibleRect().GetCenter() };
        Root.PushInput(input, true);
    }

    private static InputEventMouseButton Wheel(MouseButton button) => new() { ButtonIndex = button, Pressed = true, Factor = 1 };
    private static InputEventJoypadButton Pad(JoyButton button) => new() { ButtonIndex = button, Pressed = true };

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.ProcessFrame);
    }

    private async Task Until(Func<bool> check, string failure, int seconds = 6)
    {
        for (int i = 0; i < seconds * Engine.PhysicsTicksPerSecond; i++)
        {
            if (check()) return;
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        throw new TimeoutException(failure);
    }
}
