using Godot;
using System;
using System.Threading.Tasks;

public partial class SeaWaveProfileTest : AsyncSceneTest
{
    protected override Task RunTest()
    {
        var ocean = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        var original = ocean.WaveProfile ?? throw new InvalidOperationException("The formal ocean lost its authored spectrum.");
        var copy = (SeaWaveProfile)original.Duplicate(true);
        ocean.Free();
        CheckSerializedBands(original, copy);
        CheckSampledProfile(copy);
        CheckInvalidWeights(copy);
        GD.Print("Four-band sea profiles preserve independent authored spectra, horizontal axes and contributions.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckSerializedBands(SeaWaveProfile original, SeaWaveProfile copy)
    {
        copy.Chop.CrossingAngleDegrees = -58;
        copy.Ripple.CrossingFetchRatio = 1.25f;
        copy.HorizontalOrbitScale = new(0.4f, 0.9f);
        copy.RepeatSeconds = 24f;
        copy.FoamCoverage = OffshoreFoamCoverage.Near;
        copy.DynamicContactFilm = false;
        if (original.Chop.CrossingAngleDegrees == -58 || original.Ripple.CrossingFetchRatio == 1.25f)
            throw new InvalidOperationException("Editing a local spectrum changed the shared resource.");
        string path = $"user://wave-profile-test-{Guid.NewGuid():N}.tres";
        if (ResourceSaver.Save(copy, path) != Error.Ok) throw new System.IO.IOException("Cannot save the authored wave profile.");
        try
        {
            var saved = ResourceLoader.Load<SeaWaveProfile>(path, cacheMode: ResourceLoader.CacheMode.Ignore);
            if (saved.Chop.Read() != copy.Chop.Read() || saved.Ripple.Read() != copy.Ripple.Read()
                || saved.HorizontalOrbitScale != copy.HorizontalOrbitScale || saved.RepeatSeconds != copy.RepeatSeconds
                || saved.FoamCoverage != OffshoreFoamCoverage.Near || saved.DynamicContactFilm)
                throw new InvalidOperationException("The wave profile did not round-trip its physical parameters.");
        }
        finally { System.IO.File.Delete(ProjectSettings.GlobalizePath(path)); }
    }

    private void CheckSampledProfile(SeaWaveProfile profile)
    {
        profile.SwellContribution = profile.WindSeaContribution = profile.ChopContribution = 0;
        profile.RippleContribution = 1;
        var sea = new FftSea();
        Root.AddChild(sea);
        try
        {
            profile.Configure(sea);
            sea.Setup(Vector2.Right);
            double power = 0;
            for (int z = 0; z < 16; z++)
            for (int x = 0; x < 16; x++)
                power += Math.Pow(sea.SampleDisplacement(new Vector2(x, z) * 0.5f, 0f).Y, 2);
            if (power <= 0.0001) throw new InvalidOperationException("The authored ripple-only profile produced a flat sea.");
            GD.Print($"Ripple-only profile height RMS {Math.Sqrt(power / 256):F6} m.");
        }
        finally { sea.Free(); }
    }

    private static void CheckInvalidWeights(SeaWaveProfile profile)
    {
        var fresh = new FftSea();
        try
        {
            profile.RippleContribution = float.NaN;
            try { profile.Configure(fresh); }
            catch (ArgumentOutOfRangeException) { return; }
            throw new InvalidOperationException("Nonfinite wave energy was accepted.");
        }
        finally { fresh.Free(); }
    }
}
