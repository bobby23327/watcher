using Godot;
using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;

public partial class FftSnapshotFailureTest : AsyncSceneTest
{
    protected override Task RunTest()
    {
        var sea = new FftSea();
        using var material = new ShaderMaterial();
        Root.AddChild(sea);
        for (int band = 0; band < FftSea.CascadeCount; band++)
        {
            sea.Setup(Vector2.Right);
            InjectForecastFailure(sea, band);
            ExpectFailure<InvalidDataException>(() => sea.UpdateField(1 / FftSea.SnapshotHz, Vector2.Zero, 1));
            ExpectFailure<InvalidOperationException>(() => sea.SampleDisplacement(Vector2.Zero, 1));
            ExpectFailure<InvalidOperationException>(() => sea.BindTo(material));
            ExpectFailure<InvalidOperationException>(() => sea.UpdateField(0, Vector2.Zero, 1));
        }
        sea.Setup(Vector2.Right);
        if (!sea.SampleDisplacement(Vector2.Zero, 1).IsFinite())
            throw new InvalidDataException("Reinitialization failed to restore a finite wave field.");
        sea.Free();
        GD.Print("All four FFT forecast failures propagated, incomplete publications rejected, reinitialization passed.");
        Quit();
        return Task.CompletedTask;
    }

    private static void InjectForecastFailure(FftSea sea, int band)
    {
        // Only the fixture needs to control an asynchronous failure between selection and publication.
        var forecastField = typeof(FftSea).GetField("_future", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(nameof(FftSea), "_future");
        var forecast = forecastField.GetValue(sea) ?? throw new InvalidOperationException("Missing forecast.");
        var tiles = forecast.GetType().GetProperty("Tiles")?.GetValue(forecast) as Array
            ?? throw new InvalidOperationException("Missing forecast tiles.");
        var tile = tiles.GetValue(band);
        var job = tile.GetType().GetProperty("Calculation") ?? throw new MissingMemberException("Calculation");
        var original = job.GetValue(tile) as Task ?? throw new InvalidOperationException("Missing forecast task.");
        original.GetAwaiter().GetResult();
        job.SetValue(tile, Task.FromException(new InvalidDataException("Injected forecast failure.")));
    }

    private static void ExpectFailure<T>(Action attempt) where T : Exception
    {
        try { attempt(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
