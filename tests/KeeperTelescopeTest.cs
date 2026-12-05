using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperTelescopeTest : WatchStartupTest
{
    private const KeeperHand Left = KeeperHand.Left;
    private const float Magnified = 6, FovTolerance = .05f;
    private KeeperHands Hands => Player.Hands;
    private Vector3 Dock => Game.Voyage.Chart.HomeBerth.Land + Vector3.Up * .07f;
    private TelescopeItem _scope;
    private float _baseFov;
    private float _near;

    protected override async Task RunTest()
    {
        if (OS.GetCmdlineUserArgs().Contains("--grade-only"))
        {
            await CheckPolarizerRender();
            await CheckGlassEffectsRender();
            Quit();
            return;
        }
        CheckCondensation();
        await OpenFromStartup();
        try
        {
            Player.ApplyCameraComfort(Player.Comfort with { ReducedMotion = false });
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot stage calm weather.");
            Require(Station.Clock.SetHour(14) == Error.Ok && Station.Clock.SetRateMultiplier(0) == Error.Ok, "Cannot stage daylight.");
            await Until(() => Game.Voyage.AllowsHandInput, "Voyage startup never released the patrol hand controls.");
            StandClearOfTargets();
            await Until(() => Hands.GetHeld(Left) != null, "The radio never reached the left hand.");
            await CheckHooked();
            await TakeScope();
            await CheckEmptyE();
            CheckPolarizer();
            await CheckRing();
            await CheckLookScale();
            await CheckDebugFlight();
            await CheckLower();
            CheckRestoreFilter();
            await CheckRightHand();
            await CheckFocusSweep();
        }
        finally { await ClosePatrol(); }
        GD.Print("Telescope passed hook, 6x projection, eyepiece, refocus, mechanical settle, comfort and filter controls.");
        Quit();
    }

    private void StandClearOfTargets()
    {
        const float PlatformHeight = 20f, FloorThickness = .4f;
        var feet = Dock + Vector3.Up * PlatformHeight;
        var floor = new StaticBody3D { Position = feet - Vector3.Up * (FloorThickness * .5f) };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(8f, FloorThickness, 8f) } });
        Game.AddChild(floor);
        Player.PlaceVoyager(feet, Game.Voyage.Chart.HomeBerth.Yaw, 0, Vector3.Zero);
    }

    private async Task CheckHooked()
    {
        _scope = Hands.OnHook(ChestHook.MiddleLeft) as TelescopeItem;
        Require(_scope != null, "The starting telescope is not on the middle-left hook.");
        await Frames(10);
        _baseFov = Player.BaseVerticalFov;
        _near = Player.Lens.Near;
        CheckKeeperVisibility(true);
        Require(_scope.Magnification == 1 && Player.HeldMagnification == 1 && !_scope.ViewVisible,
            "A hooked telescope must not magnify or show its eyepiece.");
    }

    private async Task TakeScope()
    {
        var hook = ChestHook.MiddleLeft;
        SendKey(Key.Tab, pressed: true);
        await Frames(30);
        var pointer = Player.Lens.UnprojectPosition(Hands.HookMount(hook).GetGlobalTransformInterpolated().Origin);
        Use(true, pointer);
        var hint = Player.GetNode<Label>("HookPrompts/Hint");
        string releaseHint = ControlText.Local("松开 ", "Release ");
        await Until(() => hint.Text.Contains(releaseHint), "The telescope exchange did not reach the hook.");
        Use(false, pointer);
        Require(Hands.GetHeld(Left) == _scope && Hands.HookPickupContact(Left) != null,
            "The telescope was not exchanged into the hand for regrasp.");
        SendKey(Key.Tab, pressed: false);
        Use(true);
        await Frames(45);
        Require(!_scope.IsUsing && Hands.HookPickupContact(Left) == null, "A use press caught the telescope before regrasp finished.");
        Use(false);
        Require(_scope.Magnification == 1 && Player.HeldMagnification == 1 && !_scope.ViewVisible,
            "A lowered telescope magnified the view or exposed its eyepiece.");
        await CheckUnmagnifiedFov();
        Require(!((IKeeperItemInput)_scope).ReceiveItemInput(Wheel(MouseButton.WheelUp), Left) &&
            !Player.ReceiveInteractionInput(Wheel(MouseButton.WheelUp), true) && _scope.Filter == TelescopeFilter.Clear,
            "The wheel turned the ring of a lowered telescope.");
    }

    private async Task CheckEmptyE()
    {
        SendKey(Key.E, pressed: true);
        try
        {
            await Frames(24);
            Require(Player.InteractionFocus.Kind == PatrolInteractionKind.None && Player.HeldMagnification == 1f,
                "Holding empty E changed the interaction or magnification before raising the telescope.");
            await CheckUnmagnifiedFov();
            await CheckRaise();
        }
        finally { SendKey(Key.E, pressed: false); }
        float fov = Player.Lens.Fov;
        SendKey(Key.E, pressed: true);
        try
        {
            await Frames(24);
            Require(_scope.ViewVisible && Player.HeldMagnification == Magnified && Mathf.Abs(Player.Lens.Fov - fov) < FovTolerance,
                "Holding empty E changed the raised telescope view.");
        }
        finally { SendKey(Key.E, pressed: false); }
    }

    private async Task CheckRaise()
    {
        Use(true);
        await Frames(4);
        Require(_scope.IsUsing && _scope.Magnification is > 1 and < Magnified, "The telescope must ramp rather than snap to 6x.");
        await CheckRaisePresentation();
        float expected = Mathf.RadToDeg(2 * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(_baseFov) * .5f) / Magnified));
        Require(Mathf.IsEqualApprox(_scope.Magnification, Magnified) && Player.HeldMagnification == _scope.Magnification,
            $"A raised telescope reported x{_scope.Magnification}.");
        Require(Mathf.Abs(Player.Lens.Fov - expected) < FovTolerance, $"Raised FOV {Player.Lens.Fov}, expected {expected}.");
        Require(_scope.ViewVisible, "The eyepiece overlay is hidden while raised.");
        var housing = _scope.GetNode<MeshInstance3D>("Model/Housing");
        Require(housing.Layers == 1u << 17, "The raised tube must leave the lens so it cannot clip the near plane.");
        CheckKeeperVisibility(false);
    }

    private void CheckKeeperVisibility(bool expected)
    {
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        foreach (string name in new[] { "Uniform", "LeftGlove", "RightGlove" })
        {
            var mesh = rig.GetNode<MeshInstance3D>(name);
            Require(mesh.Visible && ((mesh.Layers & Player.Lens.CullMask) != 0) == expected,
                $"{name} has the wrong coverage in the patrol lens (expected visible: {expected}).");
        }
        Require(Player.Lens.Near == _near, "The telescope moved the near plane of the world camera.");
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
        await CheckUnmagnifiedFov();
        Require(!_scope.ViewVisible, "The eyepiece overlay stayed after lowering.");
        CheckKeeperVisibility(true);
        Require(!Player.ReceiveInteractionInput(Wheel(MouseButton.WheelUp), true) && _scope.Filter == TelescopeFilter.Polarized,
            "A lowered telescope still consumed the wheel.");
    }

    private async Task CheckUnmagnifiedFov()
    {
        // Remove the independent patrol FOV animation for the projection assertion.
        var comfort = Player.Comfort;
        Player.ApplyCameraComfort(comfort with { ReducedMotion = true });
        try
        {
            await Frames(2);
            Require(Mathf.Abs(Player.Lens.Fov - _baseFov) < FovTolerance,
                $"Unmagnified FOV {Player.Lens.Fov} differs from the configured FOV {_baseFov}.");
        }
        finally { Player.ApplyCameraComfort(comfort); }
    }

    private async Task CheckDebugFlight()
    {
        SendKey(Key.F6, pressed: true);
        SendKey(Key.F6, pressed: false);
        Require(Player.IsDebugFlying && !_scope.IsUsing && !_scope.ViewVisible && Mathf.Abs(Player.Lens.Fov - _baseFov) < FovTolerance,
            "F6 inherited the magnified patrol projection or kept the eyepiece.");
        CheckKeeperVisibility(true);
        SendKey(Key.F6, pressed: true);
        SendKey(Key.F6, pressed: false);
        await Frames(8);
        Use(true);
        await Frames(30);
        Require(!Player.IsDebugFlying && !_scope.IsUsing && !_scope.ViewVisible, "Returning from flight rearmed a held use button.");
        Use(false);
        Use(true);
        await Frames(30);
        Require(_scope.ViewVisible, "A neutral use edge did not restore the telescope after flight.");
    }

    private void CheckRestoreFilter()
    {
        _scope.RestoreFilter(TelescopeFilter.Clear);
        var ring = _scope.GetNode<Node3D>("Model/FrontRing");
        Require(_scope.Filter == TelescopeFilter.Clear && ring.Rotation.Y == 0f && !_scope.ViewVisible,
            "Restoring a filter must seat the ring without raising the telescope.");
    }

    private async Task CheckRightHand()
    {
        Hands.SwapHands();
        await Until(() => Hands.GetHeld(KeeperHand.Right) == _scope, "The right hand never received the telescope.");
        Use(true, hand: KeeperHand.Right);
        await Frames(30);
        Require(_scope.ViewVisible && Player.HeldMagnification == Magnified, "The right hand did not seat the telescope.");
        CheckKeeperVisibility(false);
        Use(false, hand: KeeperHand.Right);
        await Frames(30);
        Require(!_scope.ViewVisible && Player.HeldMagnification == 1f, "The right hand did not lower the telescope.");
        CheckKeeperVisibility(true);
    }

    private void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = pressed };
        Root.PushInput(input);
    }

    private void Use(bool down, Vector2? pointer = null, KeeperHand hand = Left)
    {
        using var input = new InputEventMouseButton { ButtonIndex = hand == Left ? MouseButton.Left : MouseButton.Right, Pressed = down,
            Position = pointer ?? Root.GetVisibleRect().GetCenter() };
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
