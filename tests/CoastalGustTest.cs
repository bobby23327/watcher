using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class CoastalGustTest : AsyncSceneTest
{
    private readonly record struct Burst(float Gap, float Duration, float Peak);
    private const float StepSeconds = 0.05f;
    private const float PerceptibleLoad = 0.03f;

    protected override Task RunTest()
    {
        var calm = Observe(0);
        var breeze = Observe(HorizontalWind.FairSpeed);
        var gale = Observe(HorizontalWind.GaleSpeed);
        Require(calm.Count == 0 && breeze.Count > 0 && gale.Count > breeze.Count, "Stronger wind failed to produce more fronts.");
        Require(gale.Average(b => b.Duration) > breeze.Average(b => b.Duration)
            && gale.Average(b => b.Peak) > breeze.Average(b => b.Peak), "Gust duration or strength ignored the wind speed.");
        Require(gale.Max(b => b.Duration) - gale.Min(b => b.Duration) > 2
            && gale.Max(b => b.Peak) - gale.Min(b => b.Peak) > 0.35f
            && gale.Max(b => b.Gap) - gale.Min(b => b.Gap) > 4, "Gusts retained a uniform beat.");
        GD.Print($"At 18 m/s over 6 minutes: {gale.Count} gusts, gaps {gale.Min(b => b.Gap):F1}–{gale.Max(b => b.Gap):F1}s, "
            + $"durations {gale.Min(b => b.Duration):F1}–{gale.Max(b => b.Duration):F1}s, peaks {gale.Min(b => b.Peak):F2}–{gale.Max(b => b.Peak):F2}.");
        Quit();
        return Task.CompletedTask;
    }

    private static List<Burst> Observe(float speed)
    {
        var wind = new HorizontalWind(270, speed);
        var bursts = new List<Burst>();
        float peak = 0, started = 0, previousEnd = 0;
        for (int i = 0; i < 7200; i++)
        {
            float time = i * StepSeconds;
            float gust = wind.GustAt(Vector3.Zero, time);
            Require(gust is >= 0 and <= 1, "Wind load is outside the normalized range.");
            if (gust > PerceptibleLoad)
            {
                if (peak == 0) started = time;
                peak = Mathf.Max(peak, gust);
            }
            else if (peak > 0)
            {
                bursts.Add(new(started - previousEnd, time - started, peak));
                previousEnd = time;
                peak = 0;
            }
        }
        return bursts;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
