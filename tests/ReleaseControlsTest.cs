using Godot;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ReleaseControlsTest : AsyncSceneTest
{
    protected override Task RunTest()
    {
        CheckDefaultsAndConfig();
        CheckInspectionMigration();
        CheckLegacyPadContextCollision();
        CheckContextConflicts();
        CheckCaptureAndApply();
        CheckHeldInputs();
        GD.Print("Release controls passed migration, contextual conflicts, capture, reset, persistence, and held input checks.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckDefaultsAndConfig()
    {
        using var legacy = new ConfigFile();
        legacy.SetValue(ControlPreferences.Section, "chest_hook_mode", (int)ChestHookControlMode.PointAndClick);
        Require(ControlPreferences.Read(legacy) == (ControlPreferences.Defaults with { HookMode = ChestHookControlMode.PointAndClick }),
            "The legacy chest hook preference did not migrate with default aim settings.");
        Require(!ControlBindings.Read(legacy).Differences(ControlBindings.Defaults).Any(), "Legacy settings changed the default bindings.");
        legacy.SetValue(ControlPreferences.Section, Slot(ControlCommand.Interact).ConfigKey, "Key:Escape");
        try { ControlBindings.Read(legacy); }
        catch (InvalidDataException) { return; }
        throw new System.InvalidOperationException("Saved input overrode the protected Escape key.");
    }

    private static void CheckContextConflicts()
    {
        var defaults = ControlBindings.Defaults;
        var rise = Slot(ControlCommand.Rise);
        var inspection = Slot(ControlCommand.Inspect);
        var replacement = (BindingProposal.Available)defaults.Propose(inspection, defaults[rise]);
        Require(replacement.Conflicts.SequenceEqual([rise]) && replacement.Bindings[rise] == defaults[inspection],
            "The shared inspection conflicts with jump on foot and can exchange bindings with it.");
        var move = Slot(ControlCommand.Forward, BindingDevice.Gamepad);
        var use = Slot(ControlCommand.Interact, BindingDevice.Gamepad);
        Require(defaults.Propose(move, defaults[use]) is BindingProposal.Unavailable,
            "A digital movement shortcut cannot remove the gamepad's only interaction button.");
        var swap = Slot(ControlCommand.SwapHands);
        var wheel = ControlBinding.Mouse(MouseButton.WheelLeft);
        Require(swap.CanUse(wheel) && !rise.CanUse(wheel), "Wheel pulses were not limited to tap actions.");
        Require(!Slot(ControlCommand.StowLeft).CanUse(wheel) && !Slot(ControlCommand.StowRight).CanUse(wheel),
            "Stow bindings must support holding to drop salvage.");
    }

    private static void CheckInspectionMigration()
    {
        using var legacy = new ConfigFile();
        var key = Slot(ControlCommand.Inspect);
        var pad = Slot(ControlCommand.Inspect, BindingDevice.Gamepad);
        legacy.SetValue(ControlPreferences.Section, "keyboard_keeper_inspect_hooks", "Key:Alt");
        legacy.SetValue(ControlPreferences.Section, "keyboard_voyage_panel", "Key:Space");
        legacy.SetValue(ControlPreferences.Section, "pad_keeper_inspect_hooks", "Button:Back");
        legacy.SetValue(ControlPreferences.Section, "pad_voyage_panel", "Button:LeftStick");
        var defaults = ControlBindings.Read(legacy);
        Require(defaults[key] == ControlBinding.Keyboard(Key.Tab) && defaults[pad] == ControlBinding.Button(JoyButton.Back),
            "Legacy defaults must migrate to Tab and View.");
        legacy.SetValue(ControlPreferences.Section, "keyboard_keeper_inspect_hooks", "Key:G");
        legacy.SetValue(ControlPreferences.Section, "keyboard_voyage_panel", "Key:H");
        Require(ControlBindings.Read(legacy)[key] == ControlBinding.Keyboard(Key.G),
            "A compatible custom hook key takes priority over a custom helm key.");
        legacy.SetValue(ControlPreferences.Section, Slot(ControlCommand.HelmPress).ConfigKey, "Key:G");
        Require(ControlBindings.Read(legacy)[key] == ControlBinding.Keyboard(Key.H),
            "Migration must use the compatible custom helm key when the hook key conflicts.");
        legacy.SetValue(ControlPreferences.Section, key.ConfigKey, "Key:J");
        Require(ControlBindings.Read(legacy)[key] == ControlBinding.Keyboard(Key.J),
            "The unified key must override both legacy entries.");
    }

    private static void CheckLegacyPadContextCollision()
    {
        using var legacy = new ConfigFile();
        var panelPress = Slot(ControlCommand.HelmPress, BindingDevice.Gamepad);
        var inspection = Slot(ControlCommand.Inspect, BindingDevice.Gamepad);
        var view = ControlBinding.Button(JoyButton.Back);
        legacy.SetValue(ControlPreferences.Section, panelPress.ConfigKey, view.Encode());
        legacy.SetValue(ControlPreferences.Section, "pad_keeper_inspect_hooks", view.Encode());
        legacy.SetValue(ControlPreferences.Section, "pad_voyage_panel", "Button:LeftStick");
        var migrated = ControlBindings.Read(legacy);
        Require(migrated[panelPress] == view && migrated[inspection].Assigned && migrated[inspection] != view,
            "Merging contexts must preserve an existing helm device binding and find a different inspection button.");
    }

    private void CheckCaptureAndApply()
    {
        var scene = GD.Load<PackedScene>("res://game/settings/controls_settings_page.tscn");
        var page = scene.Instantiate<ControlsSettingsPage>();
        Root.AddChild(page);
        try
        {
            using var baseline = new ConfigFile();
            page.Capture(baseline);
            page.Edit(baseline);
            CheckCaptureCancel(page);
            CheckCaptureReplacement(page);
            CheckDigitalMovementShortcut(page);
            CheckTriggerCapture(page);
            CheckInspectionCapture(page);
            Button(page, "ResetBindings").EmitSignal(BaseButton.SignalName.Pressed);
            using var reset = new ConfigFile();
            page.Write(reset);
            page.Apply(reset);
            Require(!ControlBindings.Capture().Differences(ControlBindings.Defaults).Any(),
                "Reset left one or more actions rebound.");
        }
        finally { page.Free(); }
    }

    private static void CheckCaptureCancel(ControlsSettingsPage page)
    {
        SelectSlot(page, ControlCommand.Interact, BindingDevice.KeyboardMouse);
        using var forward = new InputEventKey { PhysicalKeycode = Key.W, Pressed = true };
        Require(page.HandleInput(forward) && Button(page, "ReplaceBinding").IsVisibleInTree(),
            "A conflicting raw key did not open the replace confirmation.");
        using var cancel = new InputEventKey { PhysicalKeycode = Key.Escape, Pressed = true };
        Require(page.HandleInput(cancel) && !Button(page, "ReplaceBinding").IsVisibleInTree(),
            "Escape did not cancel the pending replacement.");
        using var untouched = new ConfigFile();
        page.Write(untouched);
        Require(!ControlBindings.Read(untouched).Differences(ControlBindings.Defaults).Any(), "Cancel changed the draft map.");
    }

    private static void CheckCaptureReplacement(ControlsSettingsPage page)
    {
        SelectSlot(page, ControlCommand.Interact, BindingDevice.KeyboardMouse);
        using var forward = new InputEventKey { PhysicalKeycode = Key.W, Pressed = true };
        Require(page.HandleInput(forward), "The interaction slot did not capture a physical key.");
        Button(page, "ReplaceBinding").EmitSignal(BaseButton.SignalName.Pressed);
        using var edited = new ConfigFile();
        page.Write(edited);
        page.Apply(edited);
        Require(forward.IsAction(ControlCatalog.Interact) && !forward.IsAction("survey_forward"),
            "The old movement input survived the confirmed conflict replacement.");
        using var live = new ConfigFile();
        page.Capture(live);
        Require(!ControlBindings.Read(live).Differences(ControlBindings.Read(edited)).Any(),
            "Captured settings did not match input actually running in the engine.");
    }

    private static void CheckDigitalMovementShortcut(ControlsSettingsPage page)
    {
        SelectSlot(page, ControlCommand.Forward, BindingDevice.Gamepad);
        using var trigger = new InputEventJoypadMotion { Axis = JoyAxis.TriggerLeft, AxisValue = .82f };
        Require(page.HandleInput(trigger), "The pad trigger was not delivered to capture.");
        Require(!Button(page, "ReplaceBinding").IsVisibleInTree(), "Optional digital movement displaced the left hand's only pad input.");
        using var spare = new InputEventJoypadButton { ButtonIndex = JoyButton.RightStick, Pressed = true };
        Require(page.HandleInput(spare), "The gamepad slot did not accept an unused button after a denied conflict.");
        using var saved = new ConfigFile();
        page.Write(saved);
        using var reloaded = new ConfigFile();
        Require(reloaded.Parse(saved.EncodeToText()) == Error.Ok, "Could not reopen the serialized binding settings.");
        page.Apply(reloaded);
        Require(spare.IsAction("patrol_pad_digital_forward") && InputMap.ActionGetEvents("patrol_pad_forward").Count == 1,
            "Digital remapping removed the default analog movement.");
        using var cancel = new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true };
        Require(cancel.IsAction("ui_cancel"), "Rebinding removed the protected gamepad menu action.");
    }

    private static void CheckTriggerCapture(ControlsSettingsPage page)
    {
        Require(ControlPrompt.For(ControlCatalog.Interact, BindingDevice.Gamepad) == "X", "The default pad prompt was unexpected.");
        SelectSlot(page, ControlCommand.Interact, BindingDevice.Gamepad);
        using var trigger = new InputEventJoypadMotion { Axis = JoyAxis.TriggerLeft, AxisValue = .82f };
        Require(page.HandleInput(trigger) && Button(page, "ReplaceBinding").IsVisibleInTree(),
            "The trigger did not reach the conflicting gamepad binding.");
        Button(page, "ReplaceBinding").EmitSignal(BaseButton.SignalName.Pressed);
        using var saved = new ConfigFile();
        page.Write(saved);
        page.Apply(saved);
        Require(trigger.IsAction(ControlCatalog.Interact) && ControlBinding.IsHeld(trigger, ControlCatalog.Interact) &&
            !trigger.IsAction(ControlCatalog.UseLeft), "The confirmed trigger input did not resolve to its new action.");
        Require(ControlPrompt.For(ControlCatalog.Interact, BindingDevice.Gamepad) == "LT",
            "The prompt did not reflect the rebound trigger.");
    }

    private static void CheckInspectionCapture(ControlsSettingsPage page)
    {
        SelectSlot(page, ControlCommand.Inspect, BindingDevice.KeyboardMouse);
        using var rebound = new InputEventKey { PhysicalKeycode = Key.G, Pressed = true };
        Require(page.HandleInput(rebound), "The shared inspection row did not capture a physical key.");
        using var saved = new ConfigFile();
        page.Write(saved);
        page.Apply(saved);
        Require(rebound.IsAction(ControlCatalog.Inspect) &&
            ControlPrompt.For(ControlCatalog.Inspect, BindingDevice.KeyboardMouse) == "G",
            "The shared inspection action and prompt must follow the settings change together.");
    }

    private static void CheckHeldInputs()
    {
        var controls = new PatrolControls(new PatrolViewProfile());
        const string forward = "survey_forward";
        Input.ActionPress(forward);
        Require(controls.ReadMovement() == Vector2.Up, "Forward did not reach patrol movement.");
        controls.ReleaseHeld();
        Require(controls.ReadMovement() == Vector2.Zero, "A held command leaked past the pause transition.");
        Input.ActionRelease(forward);
        Require(controls.ReadMovement() == Vector2.Zero, "Releasing a suppressed command still moved the player.");
        Input.ActionPress(forward);
        Require(controls.ReadMovement() == Vector2.Up, "The command was not restored after releasing and pressing again.");
        Input.ActionRelease(forward);
    }

    private static BindingSlot Slot(ControlCommand command, BindingDevice device = BindingDevice.KeyboardMouse) =>
        new(ControlCatalog.Actions.Single(action => action.Command == command), device);

    private static Button Button(ControlsSettingsPage page, string name) =>
        (Button)page.FindChild(name, owned: false);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new System.InvalidOperationException(message);
    }

    private static void SelectSlot(ControlsSettingsPage page, ControlCommand command, BindingDevice device)
    {
        var row = page.GetNode<VBoxContainer>($"%Bindings/{command}");
        ((Button)row.FindChild(device.ToString(), owned: false)).EmitSignal(BaseButton.SignalName.Pressed);
    }
}
