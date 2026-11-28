using Godot;
using System;
using System.Threading.Tasks;

// The sea and its shoreline history both advance in the regular patrol scene.
public partial class ShoreFairSwellReplay : ShoreTallImpactReplay
{
    private const float MinimumCrestM = 1.55f;
    private const float PhotoAgeS = 1.55f;
    private const int MinimumChangedPixels = 80;
    private const string CrownOpacity = "cliff_spume_opacity";
    private static readonly Vector2I PhotoSize = new(1152, 648);

    protected override async Task RunTest()
    {
        SetUpPatrol();
        try
        {
            BindPatrolSpray();
            var weather = PatrolSea.GetParent<Weather>();
            if (weather.CurrentWeather != WatchStation.SeaState.BlueHour)
                throw new InvalidOperationException("This replay requires the --fair-weather patrol preset.");
            Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
            Root.Size = new(640, 360);
            var hit = await FindFairCrest();
            await Advance(hit.Event.R + PhotoAgeS);
            Freeze(true);
            Root.Size = PhotoSize;
            await PhotographCrown(hit, weather);
        }
        finally { Freeze(false); await ReleaseGame(); }
        Quit();
    }

    private async Task<ShoreStormBreaker> FindFairCrest()
    {
        var history = PatrolSpray.SprayHistory;
        for (int sample = 0; sample < 230; sample++)
        {
            await Advance(Clock + 0.15f);
            if (Clock < 3f) continue;
            var hit = ShoreStormBreaker.Find(history, PatrolSea.ImpactCells, Clock, 0, 0.30f, MinimumCrestM);
            if (hit.HasValue) return hit.Value;
        }
        throw new InvalidOperationException($"No fair-weather rock crest above {MinimumCrestM} m reached the inner island.");
    }

    private Vector3 SetCamera(ShoreStormBreaker hit)
    {
        var p = hit.Cell.Position;
        var rock = PatrolSea.ToGlobal(new(p.X, hit.Event.G + PatrolSea.TideLevel, p.Y));
        var outward = PatrolSea.GlobalBasis * new Vector3(hit.Cell.Outward.X, 0, hit.Cell.Outward.Y);
        var aim = rock + Vector3.Up * 1.65f;
        var eye = aim + 13 * outward + 9 * Vector3.Up.Cross(outward) + 3.7f * Vector3.Up;
        PatrolEye.Fov = 49;
        PatrolEye.LookAtFromPosition(eye, aim);
        PatrolEye.ResetPhysicsInterpolation();
        return rock;
    }

    private async Task PhotographCrown(ShoreStormBreaker hit, Weather weather)
    {
        float clock = Clock;
        var rock = SetCamera(hit);
        float rain = weather.RainRateAt(rock);
        if (rain > 0.001f || weather.CurrentWeather != WatchStation.SeaState.BlueHour)
            throw new InvalidOperationException($"The selected impact must be dry. Local rain is {rain:F3}.");
        using var on = await Exposure(1);
        using var off = await Exposure(0);
        using var repeat = await Exposure(1);
        int pixels = CountCrown(on, off, repeat, rock);
        GD.Print($"Dry patrol {weather.CurrentWeather}, local rain {rain:F3}, rock {hit.Cell.Position}, " +
            $"birth {hit.Event.R:F3}s, age {Clock - hit.Event.R:F3}s, measured crest {hit.Event.A:F3}m, " +
            $"strength {hit.Event.B:F3}, crown {pixels} repeatable pixels at {on.GetSize()}.");
        if (Clock != clock || pixels < MinimumChangedPixels)
            throw new InvalidOperationException("The fair crest must show a repeatable airborne crown over the frozen rock.");
        using var pair = Image.CreateEmpty(PhotoSize.X * 2, PhotoSize.Y, false, on.GetFormat());
        var frame = new Rect2I(Vector2I.Zero, PhotoSize);
        pair.BlitRect(off, frame, Vector2I.Zero);
        pair.BlitRect(on, frame, new Vector2I(PhotoSize.X, 0));
        if (pair.SaveJpg("res://.godot/shore-dry-swell.jpg", 0.94f) != Error.Ok)
            throw new System.IO.IOException("Cannot save the fair swell comparison.");
    }

    private async Task<Image> Exposure(float opacity)
    {
        ImpactMaterial.SetShaderParameter(CrownOpacity, opacity);
        return await Still();
    }

    private int CountCrown(Image first, Image bare, Image repeat, Vector3 rock)
    {
        var foot = (Vector2I)PatrolEye.UnprojectPosition(rock);
        var top = (Vector2I)PatrolEye.UnprojectPosition(rock + Vector3.Up * 7);
        int width = Math.Abs((int)(PatrolEye.UnprojectPosition(rock + PatrolEye.GlobalBasis.X * 3).X - foot.X));
        var crop = new Rect2I(foot.X - width, top.Y, 2 * width, Math.Max(1, foot.Y - top.Y))
            .Intersection(new(Vector2I.Zero, first.GetSize()));
        int count = 0;
        for (int y = crop.Position.Y; y < crop.End.Y; y++)
        for (int x = crop.Position.X; x < crop.End.X; x++)
        {
            float b = bare.GetPixel(x, y).Luminance;
            float a = first.GetPixel(x, y).Luminance - b, c = repeat.GetPixel(x, y).Luminance - b;
            if (Math.Sign(a) == Math.Sign(c) && Math.Min(Math.Abs(a), Math.Abs(c)) > 0.020f && Math.Abs(a - c) < 0.016f)
                count++;
        }
        return count;
    }
}
