using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class StationMemoryProbe : AsyncSceneTest
{
    private const string StationScene = "res://world/watch_station.tscn";

    protected override async Task RunTest()
    {
        var scene = GD.Load<PackedScene>(StationScene) ?? throw new InvalidOperationException($"Missing {StationScene}.");
        // Warm the shared asset cache and JIT before counting an additional resident station.
        AddStation(scene).Free();
        await Measure("empty");
        var first = AddStation(scene);
        await Measure("one");
        var second = AddStation(scene);
        await Measure("two");
        first.Free();
        first = null;
        await Measure("one_remaining");
        second.Free();
        second = null;
        await Measure("unloaded");
        Quit();
    }

    private WatchStation AddStation(PackedScene scene)
    {
        var station = scene.Instantiate<WatchStation>();
        station.ProcessMode = Node.ProcessModeEnum.Disabled;
        Root.AddChild(station);
        return station;
    }

    private async Task Measure(string phase)
    {
        // Godot services native releases queued by managed finalizers on the next main-loop turn.
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        long liveBytes = GC.GetTotalMemory(forceFullCollection: true);
        using var process = Process.GetCurrentProcess();
        GD.Print($"STATION_MEMORY {phase} managed={liveBytes} private={process.PrivateMemorySize64} working={process.WorkingSet64}");
    }
}
