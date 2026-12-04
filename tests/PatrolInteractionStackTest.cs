using Godot;
using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Equipment = FacilityBench.Equipment;

public partial class PatrolInteractionStackTest : WatchStartupTest
{
    private const string DieselStationPath = "Harbour/DieselStation";
    private const string DieselBenchPath = DieselStationPath + "/Powerhouse/ServiceDoor/Checkout";
    private const string DieselOperatorPath = DieselStationPath + "/Operator";
    private const string CaptureDirectory = "res://.godot/interaction-stack";
    private const string PressureResult = "油压正常";
    private const string SoundingResult = "探头已收浅";
    private const int SettleTicks = 6;
    private const int ThresholdToleranceTicks = 2;
    private const int CaptureSettleFrames = 24;
    private const float TapSeconds = .08f;
    private const float HoldThresholdSeconds = .22f;
    private const float NeighborRevealLimitSeconds = .30f;
    private const float BenchDistanceMeters = 1f;
    private const float OffsetBenchMeters = .4f;
    private const int FirstIndex = 0, SecondIndex = 1, ThirdIndex = 2;
    private const int FullCount = 3, AfterRemovalCount = FullCount - 1;
    private static readonly TimeSpan StateTimeout = TimeSpan.FromSeconds(10);
    private static readonly StringName InteractionAction = ControlCatalog.Interact;
    private readonly bool _captureStack = OS.GetCmdlineUserArgs().Contains("--capture-stack");
    private CanvasItem Reticle => Game.GetNode<CanvasItem>("PatrolPresentation/CenterPoint");
    private CanvasItem ReticleHand => Reticle.GetNode<CanvasItem>("Hand");
    private Label FirstCount => Reticle.GetNode<Label>("Counts/First");
    private Label SecondCount => Reticle.GetNode<Label>("Counts/Second");
    private Label PreviousOption => Reticle.GetNode<Label>("PreviousOption");
    private Label SelectedOption => Reticle.GetNode<Label>("SelectedOption");
    private Label NextOption => Reticle.GetNode<Label>("NextOption");
    private bool MenuVisible => Game.GetNode<CanvasLayer>("PatrolBreak").Visible;

    private readonly record struct Benches(FacilityBench Primary, FacilityBench Tied, FacilityBench OffCenter);

    protected override async Task RunTest()
    {
        try
        {
            CheckInteractionBindingMigration();
            if (_captureStack) PrepareCapture();
            await OpenWithDefaultSettings();
            var sample = await StandAtDiesel();
            var benches = await AddBenches(sample);
            await Ticks(SettleTicks);
            RequireChoice(benches.Primary, FullCount, FirstIndex, selecting: false);
            await CaptureStack("idle");
            await CheckTap(benches);
            await CheckWheel(benches);
            await CheckDisappearingChoice(benches);
            await CheckPauseOwnership(benches);
            await CheckFreshTap(benches.Primary, benches.OffCenter);
        }
        finally
        {
            if (IsInstanceValid(Game)) Player.CancelInteractions();
            SendKey(Key.F, pressed: false);
            await ClosePatrol();
        }
        GD.Print("F5 interaction stack and interaction binding migration passed.");
        Quit();
    }

    private static void CheckInteractionBindingMigration()
    {
        var slot = ControlBindings.KeyboardInteraction;
        var legacyKey = ControlCatalog.LegacyInteraction;
        using var legacy = new ConfigFile();
        legacy.SetValue(ControlPreferences.Section, slot.ConfigKey, legacyKey.Encode());
        var migrated = ControlBindings.Read(legacy);
        Require(migrated[slot] == ControlBinding.Keyboard(Key.F), "The legacy default E did not migrate to F.");

        if (migrated.Propose(slot, legacyKey) is not BindingProposal.Available rebound)
            throw new InvalidOperationException("The player could not explicitly choose E again.");
        using var written = new ConfigFile();
        rebound.Bindings.Write(written);
        using var reloaded = new ConfigFile();
        Require(reloaded.Parse(written.EncodeToText()) == Error.Ok, "Could not reload the written binding settings.");
        Require(ControlBindings.Read(reloaded)[slot] == legacyKey, "The explicit E binding did not survive a settings round trip.");
    }

    private async Task OpenWithDefaultSettings()
    {
        NodeAdded += IsolateSettings;
        try { await OpenFromStartup(); }
        finally { NodeAdded -= IsolateSettings; }
    }

    private void IsolateSettings(Node node)
    {
        if (node is SettingsPanel settings) settings.ConfigPath = SavePath + ".cfg";
    }

    private async Task<AudioStream> StandAtDiesel()
    {
        Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot select calm weather.");
        var diesel = Station.GetNode<FacilityBench>(DieselBenchPath);
        var stance = Station.GetNode<Node3D>(DieselOperatorPath);
        var away = (stance.GlobalPosition - diesel.GlobalPosition).Slide(Vector3.Up);
        Require(!away.IsZeroApprox(), "The operating stance is on the diesel control.");
        float yaw = Mathf.Atan2(-away.X, -away.Z);
        Player.PlaceVoyager(stance.GlobalPosition, yaw, 0f, Vector3.Zero);
        await WaitFor(() => Player.HasControlInput && Player.IsOnFloor(), "The diesel stance did not become controllable ground.");
        await Ticks(SettleTicks);
        Require(Player.InteractionStack.Count == 0, "Facing away from the diesel should leave the fixture area clear.");
        await WaitFor(() => !ReticleHand.IsVisibleInTree(), "The reticle hand remained visible without eligible choices.");
        RequireHiddenStack();
        return diesel.Sample;
    }

    private async Task<Benches> AddBenches(AudioStream sample)
    {
        var group = new Node3D { Name = "VerifyInteractionStack" };
        Station.AddChild(group);
        group.GlobalTransform = Player.Lens.GlobalTransform;
        var center = Vector3.Forward * BenchDistanceMeters;

        // Register the higher stable ID first and give the lower-facing choice the earliest ID.
        var tied = AddBench(group, "Second", Equipment.Recorder, center, sample);
        await Ticks(SettleTicks);
        RequireChoice(tied, count: 1, index: FirstIndex, selecting: false);
        var offCenter = AddBench(group, "Away", Equipment.SoundingLine, center + Vector3.Right * OffsetBenchMeters, sample);
        var primary = AddBench(group, "First", Equipment.Diesel, center, sample);
        return new(primary, tied, offCenter);
    }

    private static FacilityBench AddBench(Node3D parent, string name, Equipment test, Vector3 position, AudioStream sample)
    {
        Node3D mechanism = test == Equipment.SoundingLine ? new Node3D() : new OmniLight3D();
        var bench = new FacilityBench
        {
            Name = name, Position = position, Test = test, Mechanism = mechanism, Legend = name, Sample = sample,
        };
        bench.AddChild(mechanism);
        parent.AddChild(bench);
        return bench;
    }

    private async Task CheckTap(Benches benches)
    {
        SendKey(Key.F, pressed: true);
        await Ticks(PressTicks(TapSeconds));
        SendWheel(MouseButton.WheelDown);
        await Ticks(SettleTicks / 2);
        RequireChoice(benches.Primary, FullCount, FirstIndex, selecting: false);
        RequireIdle(benches.Primary, benches.Tied, benches.OffCenter);
        SendKey(Key.F, pressed: false);
        await Ticks(SettleTicks);
        RequireOperated(benches.Primary, PressureResult);
        RequireIdle(benches.Tied, benches.OffCenter);
        await WaitFor(() => IsIdle(benches.Primary), "The primary bench remained active after its test cycle.");
    }

    private async Task CheckWheel(Benches benches)
    {
        SendKey(Key.F, pressed: true);
        await Ticks(PressTicks(HoldThresholdSeconds) - ThresholdToleranceTicks);
        RequireChoice(benches.Primary, FullCount, FirstIndex, selecting: false);
        await Ticks(ThresholdToleranceTicks * 2);
        RequireChoice(benches.Primary, FullCount, FirstIndex, selecting: true);
        await WaitForNeighbors();
        await Scroll(MouseButton.WheelDown, benches.Tied, FullCount, SecondIndex);
        RequireIdle(benches.Primary, benches.Tied, benches.OffCenter);
        await CaptureStack("selection");
        await Scroll(MouseButton.WheelDown, benches.OffCenter, FullCount, ThirdIndex);
        await Scroll(MouseButton.WheelDown, benches.Primary, FullCount, FirstIndex);
        await Scroll(MouseButton.WheelUp, benches.OffCenter, FullCount, ThirdIndex);
        RequireIdle(benches.Primary, benches.Tied, benches.OffCenter);
        SendKey(Key.F, pressed: false);
        await Ticks(SettleTicks);
        RequireOperated(benches.OffCenter, SoundingResult);
        RequireIdle(benches.Primary, benches.Tied);
        RequireChoice(benches.Primary, FullCount, FirstIndex, selecting: false);
        await WaitFor(() => IsIdle(benches.OffCenter), "The off-center bench remained active after its test cycle.");
    }

    private async Task CheckDisappearingChoice(Benches benches)
    {
        await HoldF();
        await Scroll(MouseButton.WheelDown, benches.Tied, FullCount, SecondIndex);
        benches.Tied.Free();
        await Ticks(SettleTicks);
        Require(!Player.InteractionStack.Selecting, "A freed target left its selection open.");
        SendWheel(MouseButton.WheelDown);
        SendKey(Key.F, pressed: false);
        await Ticks(SettleTicks);
        RequireIdle(benches.Primary, benches.OffCenter);
        RequireChoice(benches.Primary, AfterRemovalCount, FirstIndex, selecting: false);
    }

    private async Task CheckPauseOwnership(Benches benches)
    {
        await HoldF();
        await Scroll(MouseButton.WheelDown, benches.OffCenter, AfterRemovalCount, SecondIndex);
        TapEscape();
        await WaitFor(() => MenuVisible, "Esc did not open the pause menu during selection.");
        RequireHiddenStack();
        SendWheel(MouseButton.WheelUp);
        SendKey(Key.F, pressed: false);
        SendKey(Key.F, pressed: true);
        TapEscape();
        await Ticks(PressTicks(HoldThresholdSeconds) + SettleTicks);
        Require(!MenuVisible && !Paused, "Esc did not return from the pause menu.");
        RequireChoice(benches.Primary, AfterRemovalCount, FirstIndex, selecting: false);
        SendKey(Key.F, pressed: false);
        await Ticks(SettleTicks);
        RequireIdle(benches.Primary, benches.OffCenter);
    }

    private async Task CheckFreshTap(FacilityBench primary, FacilityBench offCenter)
    {
        SendKey(Key.F, pressed: true);
        SendKey(Key.F, pressed: false);
        await Ticks(SettleTicks);
        RequireOperated(primary, PressureResult);
        RequireIdle(offCenter);
    }

    private async Task HoldF()
    {
        SendKey(Key.F, pressed: true);
        await Ticks(PressTicks(HoldThresholdSeconds) + SettleTicks);
    }

    private async Task Scroll(MouseButton wheel, FacilityBench expected, int count, int index)
    {
        SendWheel(wheel);
        await Ticks(SettleTicks);
        RequireChoice(expected, count, index, selecting: true);
        await WaitForNeighbors();
    }

    private void RequireChoice(FacilityBench expected, int count, int index, bool selecting)
    {
        var stack = Player.InteractionStack;
        var focus = Player.InteractionFocus;
        Require(stack.Count == count && stack.SelectedIndex == index && stack.Selecting == selecting,
            $"Expected stack count {count}, index {index}, selecting {selecting}. Received {stack}.");
        Require(focus.Kind == PatrolInteractionKind.OperateBench && focus.TargetId == expected.GetInstanceId(),
            $"Expected bench {expected.Name} at stack index {index}. Received {focus}.");
        Require(ReticleHand.IsVisibleInTree(), "The reticle hand was hidden while a target was eligible.");
        string countText = selecting ? string.Create(CultureInfo.InvariantCulture, $"{index + 1}/{count}") :
            count.ToString(CultureInfo.InvariantCulture);
        Require(Shows(FirstCount, countText) || Shows(SecondCount, countText), $"The reticle did not show {countText}.");
        RequireOptions(stack, expected);
    }

    private void RequireOptions(PatrolInteractionStackView stack, FacilityBench expected)
    {
        string expectedLabel = PatrolInteractionLabel.For(PatrolInteractionKind.OperateBench, expected);
        string displayed = stack.Selecting ? expectedLabel :
            $"{ControlPrompt.For(InteractionAction, BindingDevice.KeyboardMouse)}  {expectedLabel}";
        Require(stack.SelectedLabel == expectedLabel && Shows(SelectedOption, displayed),
            $"The reticle showed {SelectedOption.Text}, expected {displayed}.");
    }

    private async Task WaitForNeighbors()
    {
        var stack = Player.InteractionStack;
        Require(stack.Selecting && !string.IsNullOrEmpty(stack.NextLabel) &&
            (stack.Count == FullCount) == !string.IsNullOrEmpty(stack.PreviousLabel),
            $"The stack exposed the wrong neighboring options. Received {stack}.");
        int limit = PressTicks(NeighborRevealLimitSeconds);
        for (int tick = 0; tick < limit && !NeighborsMatch(stack); tick++)
            await Ticks(1);
        Require(NeighborsMatch(stack),
            $"The adjacent options did not show '{stack.PreviousLabel}' and '{stack.NextLabel}'.");
    }

    private bool NeighborsMatch(PatrolInteractionStackView stack) =>
        (string.IsNullOrEmpty(stack.PreviousLabel) ? !PreviousOption.IsVisibleInTree() : Shows(PreviousOption, stack.PreviousLabel)) &&
        Shows(NextOption, stack.NextLabel);

    private void RequireHiddenStack()
    {
        Require(Player.InteractionStack.Count == 0 && !Player.InteractionStack.Selecting,
            "The interaction stack remained active without patrol input or an eligible target.");
        Require(!ReticleHand.IsVisibleInTree() && !FirstCount.IsVisibleInTree() && !SecondCount.IsVisibleInTree() &&
            !PreviousOption.IsVisibleInTree() && !SelectedOption.IsVisibleInTree() && !NextOption.IsVisibleInTree(),
            "The reticle still presented interaction choices.");
    }

    private static bool Shows(Label label, string text) => label.IsVisibleInTree() && label.Text == text;

    private static Label3D Readout(FacilityBench bench) => bench.GetChildren().OfType<Label3D>().Single();

    private static bool IsIdle(FacilityBench bench) => Readout(bench).Text == bench.Legend;

    private static void RequireIdle(params FacilityBench[] benches)
    {
        foreach (var bench in benches)
            Require(IsIdle(bench), $"Bench {bench.Name} operated without being confirmed.");
    }

    private static void RequireOperated(FacilityBench bench, string result) =>
        Require(Readout(bench).Text == result, $"F did not operate the confirmed bench {bench.Name}.");

    private static void PrepareCapture()
    {
        Require(DisplayServer.GetName() != "headless" && RenderingServer.GetRenderingDevice() != null,
            "--capture-stack requires graphical Forward+ rendering.");
        DisplayServer.WindowRequestHdrOutput(false);
        var status = DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(CaptureDirectory));
        Require(status == Error.Ok, $"Cannot create {CaptureDirectory}. {status}.");
    }

    private async Task CaptureStack(string state)
    {
        if (!_captureStack) return;
        var fixture = Station.GetNode<Node3D>("VerifyInteractionStack");
        foreach (var bench in fixture.GetChildren().OfType<FacilityBench>())
        {
            var label = Readout(bench);
            label.Modulate = Colors.Transparent;
            label.OutlineModulate = Colors.Transparent;
        }
        for (int frame = 0; frame < CaptureSettleFrames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string path = $"{CaptureDirectory}/{state}.png";
        using var image = SdrReferenceCapture.Read(Root);
        var status = image.SavePng(path);
        Require(status == Error.Ok, $"Cannot save {path}. {status}.");
        GD.Print($"Captured interaction stack at {path}.");
    }

    private static int PressTicks(float seconds) => Mathf.CeilToInt(seconds * Engine.PhysicsTicksPerSecond);

    private async Task Ticks(int count)
    {
        for (int tick = 0; tick < count; tick++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task WaitFor(Func<bool> condition, string message)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.Elapsed >= StateTimeout) throw new TimeoutException(message);
            await Ticks(1);
        }
    }

    private static void TapEscape()
    {
        SendKey(Key.Escape, pressed: true);
        SendKey(Key.Escape, pressed: false);
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Send(input);
    }

    private static void SendWheel(MouseButton wheel)
    {
        using var input = new InputEventMouseButton { ButtonIndex = wheel, Pressed = true };
        Send(input);
    }

    private static void Send(InputEvent input)
    {
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }
}
