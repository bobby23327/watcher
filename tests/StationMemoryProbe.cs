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
        CheckSurveySharing(first.Ocean.Sea, second.Ocean.Sea);
        first.Free();
        first = null;
        await Measure("one_remaining");
        second.Free();
        second = null;
        await Measure("unloaded");
        Quit();
    }

    private static void CheckSurveySharing(Ocean first, Ocean second)
    {
        if (!ReferenceEquals(first.TerrainSurvey, second.TerrainSurvey))
            throw new InvalidOperationException("The same baked bathymetry was prepared more than once.");
        var a = (ShaderMaterial)first.MaterialOverride;
        var b = (ShaderMaterial)second.MaterialOverride;
        foreach (string name in new[] { "u_BarrierMap", "u_TidalTerrain", "u_PitWaveSupport", "rock_waterlines" })
        {
            using var firstMap = a.GetShaderParameter(name);
            using var secondMap = b.GetShaderParameter(name);
            if (firstMap.AsGodotObject() == null || firstMap.AsGodotObject() != secondMap.AsGodotObject())
                throw new InvalidOperationException($"The stations must share the baked {name} map.");
        }
        using var firstState = a.GetShaderParameter("u_PoolStateMap");
        using var secondState = b.GetShaderParameter("u_PoolStateMap");
        if (firstState.AsGodotObject() == null || secondState.AsGodotObject() == null || firstState.AsGodotObject() == secondState.AsGodotObject())
            throw new InvalidOperationException("Each station requires its own live tide-state map.");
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
