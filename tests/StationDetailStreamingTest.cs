using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class StationDetailStreamingTest : WatchStartupTest
{
    private const string Porch = "LighthouseSite/Lighthouse/EntryPorch";
    private const string PorchCollision = Porch + "/PorchFittings/ChairAndThreshold";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private bool _startedWithoutDetails;

    protected override async Task RunTest()
    {
        SceneChanged += InspectOpening;
        await OpenFromStartup();
        SceneChanged -= InspectOpening;
        Require(_startedWithoutDetails, "F5 must enter the patrol with collision and without the deferred model assets.");
        var models = Models(Station);
        var porch = Station.GetNode<StationDetailModel>(Porch);
        var camera = new Camera3D { Current = true };
        Game.AddChild(camera);
        camera.GlobalPosition = porch.GlobalPosition;
        await WaitForDetails(models);
        GD.Print($"F5 entered before {models.Length} detail models and streamed their geometry during the patrol.");
        await ClosePatrol();
        Quit();
    }

    private void InspectOpening()
    {
        if (CurrentScene is not Main game) return;
        var models = Models(game.Station);
        _startedWithoutDetails = game.StreamStationDetails && models.Length > 0 &&
            game.Station.GetNode<CollisionShape3D>(PorchCollision).Shape != null &&
            models.All(model => !model.IsLoaded && !ResourceLoader.HasCached(model.ModelPath));
    }

    private async Task WaitForDetails(StationDetailModel[] models)
    {
        var timer = Stopwatch.StartNew();
        int installed = models.Count(model => model.IsLoaded);
        while (installed < models.Length)
        {
            if (timer.Elapsed > Timeout) throw new TimeoutException("Station detail streaming stalled.");
            await ToSignal(this, SignalName.ProcessFrame);
            int count = models.Count(model => model.IsLoaded);
            Require(count - installed <= 1, "The station attached more than one detail model in a frame.");
            installed = count;
        }
    }

    private static StationDetailModel[] Models(WatchStation station) =>
        station.FindChildren("*", "Node3D", true, false).OfType<StationDetailModel>().ToArray();
}
