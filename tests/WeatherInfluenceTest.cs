using Godot;
using System;
using System.Threading.Tasks;

public partial class WeatherInfluenceTest : AsyncSceneTest
{
    private static readonly AirConditions Background = new(350, 10, 2);
    private static readonly Vector3 Port = new(25, 3, 40);
    private static readonly WeatherArea PortArea = WeatherArea.Circle(new(25, 40), 10, 4);

    protected override Task RunTest()
    {
        CheckFootprint();
        CheckComposition();
        CheckLifecycle();
        CheckClouds();
        CheckInvalidInput();
        CheckUnload();
        GD.Print("Weather influence spatial sampling, independent channels, lifetime, replay and cloud limits passed.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckFootprint()
    {
        var set = new WeatherInfluenceSet();
        set.Add(new(PortArea, 10, wind: new(10, 0), fadeInSeconds: 0));
        Require(set.Sample(Background, Port).Wind == new HorizontalWind(10, 0), "Port wind missed the centre.");
        var edge = set.Sample(Background, Port + Vector3.Right * 8 + Vector3.Up * 500);
        Near(edge.WindFromDegrees, 0);
        Near(edge.WindSpeed, 5);
        Near(edge.RainRate, Background.RainRate);
        Require(set.Sample(Background, Port + Vector3.Right * 10) == Background, "Area leaked past its radius.");
        var other = new WeatherInfluenceSet();
        Require(!other.HasWind && other.Sample(Background, Port) == Background, "Two islands shared an event.");
    }

    private static void CheckComposition()
    {
        var set = new WeatherInfluenceSet();
        set.Add(new(WeatherArea.Global, 10, rain: RainInfluence.AtLeast(30), fadeInSeconds: 0));
        set.Add(new(PortArea, 10, rain: RainInfluence.AtLeast(40), fadeInSeconds: 0));
        set.Add(new(PortArea, 10, rain: RainInfluence.AtLeast(40), fadeInSeconds: 0));
        Near(set.Sample(Background, Port).RainRate, 40);
        Near(set.SampleGlobal(Background).RainRate, 30);
        Near(set.Sample(Background, Port + Vector3.Right * 8).RainRate, 30);
        var high = set.Add(new(WeatherArea.Global, 10, rain: RainInfluence.Override(0), priority: 9,
            fadeInSeconds: 0, fadeOutSeconds: 0));
        set.Add(new(PortArea, 10, wind: new(0, 5), rain: RainInfluence.Override(70), priority: -5, fadeInSeconds: 0));
        Near(set.Sample(Background, Port).RainRate, 0);
        Near(set.Sample(Background, Port).WindSpeed, 5);
        Near(set.SampleGlobal(Background).WindSpeed, Background.WindSpeed);
        var latest = set.Add(new(PortArea, 10, rain: RainInfluence.Override(18), priority: 9,
            fadeInSeconds: 0, fadeOutSeconds: 0));
        Near(set.Sample(Background, Port).RainRate, 18);
        latest.Cancel();
        Near(set.Sample(Background, Port).RainRate, 0);
        high.Dispose();
        Near(set.Sample(Background, Port).RainRate, 70);
    }

    private static void CheckLifecycle()
    {
        var set = new WeatherInfluenceSet();
        var spec = new WeatherInfluence(PortArea, 10, wind: new(350, 0), fadeInSeconds: 2, fadeOutSeconds: 2);
        var handle = set.Add(spec);
        Near(set.Sample(Background, Port).WindSpeed, 10);
        set.Advance(1);
        Near(set.Sample(Background, Port).WindSpeed, 5);
        handle.Cancel();
        handle.Dispose();
        set.Advance(0);
        Near(set.Sample(Background, Port).WindSpeed, 5);
        set.Advance(1);
        Near(set.Sample(Background, Port).WindSpeed, 7.5f);
        set.Advance(1);
        Require(!handle.IsActive && set.Count == 0 && !set.HasWind && !set.HasLocalAir, "Cancelled wind survived its fade.");
        var natural = set.Add(spec);
        set.Advance(9);
        Near(set.Sample(Background, Port).WindSpeed, 5);
        var split = new WeatherInfluenceSet();
        split.Add(spec);
        for (int i = 0; i < 36; i++) split.Advance(0.25);
        Require(split.Sample(Background, Port) == set.Sample(Background, Port), "Time slicing changed the result.");
        natural.Cancel();
        set.Advance(20);
        Require(!natural.IsActive && set.Sample(Background, Port) == Background, "Expired wind leaked into the next state.");
    }

    private static void CheckClouds()
    {
        var set = new WeatherInfluenceSet();
        var patches = new MammatusPatch[MammatusCoverage.MaxPatches];
        set.Add(new(WeatherArea.Global, 10, mammatus: 0.6f, fadeInSeconds: 0));
        var spec = new WeatherInfluence(PortArea, 10, mammatus: 0.8f, fadeInSeconds: 2, fadeOutSeconds: 0);
        var first = set.Add(spec);
        for (int i = 1; i < patches.Length - 1; i++) set.Add(spec);
        Throws<InvalidOperationException>(() => set.Add(spec));
        set.Advance(1);
        int count = set.GetMammatus(patches, out float global);
        Require(count == patches.Length - 1 && !set.HasLocalAir, "Cloud slot accounting failed.");
        Near(global, 0.6f);
        Require(patches[0] == new MammatusPatch(PortArea.Center, 10, 0.4f, 4), "Local shape differs from the wind footprint.");
        Require(set.Sample(Background, Port) == Background, "Cloud cover changed the background wind or rain.");
        first.Dispose();
        set.Add(spec);
        set.Advance(20);
        Require(set.GetMammatus(patches, out global) == 0 && global == 0, "Clouds outlived their event.");
    }

    private static void CheckInvalidInput()
    {
        var set = new WeatherInfluenceSet();
        Throws<ArgumentOutOfRangeException>(() => WeatherArea.Circle(Vector2.Zero, 10, 11));
        Throws<ArgumentOutOfRangeException>(() => WeatherArea.Circle(new(float.NaN, 0), 1, 0));
        Throws<ArgumentOutOfRangeException>(() => set.Add(new(PortArea, -1, wind: HorizontalWind.SeaBreeze)));
        Throws<ArgumentOutOfRangeException>(() => set.Add(new(PortArea, 1, mammatus: float.NaN)));
        Throws<ArgumentOutOfRangeException>(() => RainInfluence.AtLeast(101));
        Throws<ArgumentException>(() => set.Add(new(PortArea, 1)));
        Throws<ArgumentOutOfRangeException>(() => set.Advance(double.PositiveInfinity));
        Throws<ArgumentOutOfRangeException>(() => set.Sample(Background, new(float.NaN, 0, 0)));
        Require(set.Count == 0, "Rejected input changed the collection.");
    }

    private static void CheckUnload()
    {
        var set = new WeatherInfluenceSet();
        var handle = set.Add(new(PortArea, 50, wind: HorizontalWind.SeaBreeze, mammatus: 0.8f));
        set.Clear();
        handle.Dispose();
        Require(!handle.IsActive && set.Count == 0 && !set.HasWind && !set.HasLocalAir,
            "An unloaded island left an active weather handle.");
    }

    private static void Near(float value, float expected) =>
        Require(Mathf.IsEqualApprox(value, expected), $"Expected {expected}, observed {value}.");

    private static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
