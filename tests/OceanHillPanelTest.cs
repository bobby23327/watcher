using Godot;
using System;
using System.Threading.Tasks;

public partial class OceanHillPanelTest : AsyncSceneTest
{
    protected override async Task RunTest()
    {
        using var log = new RuntimeDebugLog();
        var visit = StationCameraFixture.Create();
        Root.AddChild(visit);
        var sea = visit.Station.Ocean.Sea;
        visit.Station.Clock.SetRateMultiplier(0);
        var console = StationConsoleFixture.AddTo(visit, log);
        console.ShowPanel(DebugSeaPanel.Id);
        var original = sea.HillConfig ?? throw new InvalidOperationException("Station sea is missing its authored hills.");
        float waveTime = sea.VoyageWaveSeconds;
        int authoredSeed = original.Seed;
        if (!sea.HillFieldRunning) StationConsoleFixture.Press(console, "EnableHills");
        await DragHeterogeneity(console, sea);
        VerifyNumericControls(console, sea);
        VerifyViewsAndSeed(console, sea, authoredSeed);
        VerifyInjection(visit, console, sea);
        Require(original.Seed == authoredSeed && original != sea.HillConfig,
            "Editing the panel mutated the authored resource.");
        Require(sea.VoyageWaveSeconds == waveTime, "Editing a frozen sea advanced its wave clock.");
        visit.QueueFree();
        await ToSignal(visit, Node.SignalName.TreeExited);
        GD.Print("Ocean hill panel passed live dragging, range bounds, six views, local seed edits and frozen wave time.");
        Quit();
    }

    private async Task DragHeterogeneity(RuntimeDebugConsole console, Ocean sea)
    {
        var slider = StationConsoleFixture.Widget<HSlider>(console, "Hill_HeterogeneitySlider");
        console.RevealControl(slider.Name);
        await StationConsoleFixture.Reveal(this, slider);
        Require(slider.IsVisibleInTree(), "Search failed to open the hill controls.");
        var rect = slider.GetGlobalRect();
        var left = new Vector2(rect.Position.X + 1, rect.GetCenter().Y);
        SendClick(left, true);
        Require(sea.HillConfig.Heterogeneity == 0f, "Hill slider did not apply its minimum.");
        var middle = rect.GetCenter();
        using var motion = new InputEventMouseMotion { ButtonMask = MouseButtonMask.Left,
            Position = middle, GlobalPosition = middle };
        Root.PushInput(motion, true);
        Require(sea.HillConfig.Heterogeneity is > 0f and < 1f, "Hill heterogeneity only applied on release.");
        SendClick(middle, false);
    }

    private void SendClick(Vector2 point, bool pressed)
    {
        using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed,
            ButtonMask = pressed ? MouseButtonMask.Left : 0, Position = point, GlobalPosition = point };
        Root.PushInput(click, true);
    }

    private static void VerifyNumericControls(RuntimeDebugConsole console, Ocean sea)
    {
        var count = StationConsoleFixture.Widget<SpinBox>(console, "Hill_HillCount");
        var slope = StationConsoleFixture.Widget<SpinBox>(console, "Hill_MaximumSlopeLimitDegrees");
        Require(count.MinValue == 8 && count.MaxValue == 64 && count.Step == 1,
            "The hill count control does not use the authored integer range.");
        count.Value = count.MinValue;
        slope.Value = slope.MinValue;
        Require(sea.HillConfig.HillCount == count.Value && sea.HillConfig.MaximumSlopeLimitDegrees == slope.Value,
            "Hill count or slope did not reach the active ocean.");
    }

    private static void VerifyInjection(StationCameraFixture visit, RuntimeDebugConsole console, Ocean sea)
    {
        visit.Camera.LookAtFromPosition(new(0f, 6f, 750f), new(0f, 2f, 900f));
        console._Process(StationConsoleFixture.RefreshSeconds);
        var button = StationConsoleFixture.Widget<Button>(console, "HillEvent");
        Require(!button.Disabled, "Offshore event button is unavailable.");
        int previous = sea.CaptureVoyageHills()?.Events.Length ?? 0;
        StationConsoleFixture.Press(console, "HillEvent");
        Require(sea.CaptureVoyageHills().Events.Length == previous + 1,
            "The temporary hill action did not reach the voyage field.");
    }

    private static void VerifyViewsAndSeed(RuntimeDebugConsole console, Ocean sea, int authoredSeed)
    {
        var selector = StationConsoleFixture.Widget<OptionButton>(console, "HillView");
        foreach (var view in Enum.GetValues<OceanHillView>())
        {
            int index = selector.GetItemIndex((int)view);
            Require(index >= 0, $"Sea panel is missing {view}.");
            selector.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index);
            console._Process(StationConsoleFixture.RefreshSeconds);
            Require(sea.HillConfig.ViewMode == view && selector.GetSelectedId() == (int)view,
                $"Sea panel lost the {view} selection.");
            if (view == OceanHillView.WavesOnly)
                Require(StationConsoleFixture.Widget<Button>(console, "HillEvent").Disabled,
                    "The isolated FFT view offered a hidden hill event.");
        }
        StationConsoleFixture.Press(console, "HillReroll");
        var seed = StationConsoleFixture.Widget<SpinBox>(console, "HillSeed");
        Require(sea.HillConfig.Seed != authoredSeed && seed.Value == sea.HillConfig.Seed,
            "Reroll did not display its reproducible seed.");
        seed.Value = authoredSeed;
        Require(sea.HillConfig.Seed == authoredSeed, "Entering a prior seed failed to restore it.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
