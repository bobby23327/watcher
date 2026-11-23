using Godot;
using System;
using System.Collections.Generic;

public sealed class ShoreRockFilm
{
    private const float GravityMps2 = 9.81f;
    private const float MaximumRockSpeedFraction = 0.93f;
    private const float DrainTailSeconds = 2.8f;
    private const float FaceNormalReach = 1.85f;
    private const float DrainOutletOffsetM = 0.32f;
    private const float RunnelHalfWidthMeters = 1.20f;
    private const float RunnelVerticalHalfSpanMeters = 0.56f;
    private const float ReturnFoamRiseSeconds = 0.32f;
    private const float WetCoreFraction = 0.64f;
    private readonly record struct Surge(int Site, Vector2 Rock, Vector2 Outward, float Birth, float ToeHeight, float Speed);
    private readonly List<Surge> _surges = new();
    public RockFilmVolume Volume { get; } = new();

    public void Strike(int site, Vector2 rock, Vector2 outward, float clock, float toeHeight, float speed)
    {
        if (site < 0 || !rock.IsFinite() || !outward.IsNormalized() || !float.IsFinite(toeHeight) ||
            !float.IsFinite(clock) || !float.IsFinite(speed) || speed <= 0)
            throw new ArgumentOutOfRangeException(nameof(speed), "A run-up needs a valid rock contact and positive launch speed.");
        _surges.Add(new Surge(site, rock, outward, clock, toeHeight, speed * MaximumRockSpeedFraction));
    }

    public void Advance(float clock, float elapsed, ReadOnlySpan<Vector2> waterlines, ShoreImpactWash wash)
    {
        Volume.Decay(elapsed);
        for (int i = _surges.Count - 1; i >= 0; i--)
        {
            var surge = _surges[i];
            float age = clock - surge.Birth;
            float apexTime = surge.Speed / GravityMps2;
            float waterline = waterlines[surge.Site].Y;
            float peak = surge.ToeHeight + 0.5f * surge.Speed * apexTime;
            float descent = Mathf.Sqrt(2.0f * Mathf.Max(0.0f, peak - waterline) / GravityMps2);
            if (age >= apexTime + descent + DrainTailSeconds)
            {
                _surges.RemoveAt(i);
                continue;
            }
            if (age <= apexTime + elapsed)
                CoatRock(surge, Mathf.Min(age, apexTime));
            if (age > apexTime)
                Drain(surge, age - apexTime, peak, waterline, descent, wash);
        }
        Volume.Publish();
    }

    private void CoatRock(Surge surge, float age)
    {
        float runUp = age * (surge.Speed - 0.5f * GravityMps2 * age);
        float width = 1.25f + 0.32f * surge.Speed;
        var center = (surge.Rock - RockFilmVolume.Origin) / RockFilmVolume.CellMeters - Vector2.One * 0.5f;
        int reach = Mathf.CeilToInt((width + FaceNormalReach) / RockFilmVolume.CellMeters);
        for (int z = Mathf.FloorToInt(center.Y) - reach; z <= Mathf.CeilToInt(center.Y) + reach; z++)
        for (int x = Mathf.FloorToInt(center.X) - reach; x <= Mathf.CeilToInt(center.X) + reach; x++)
        {
            var offset = (new Vector2(x, z) - center) * RockFilmVolume.CellMeters;
            float side = offset.Cross(surge.Outward) / width;
            float across = offset.Dot(surge.Outward) / FaceNormalReach;
            float radius = side * side + across * across;
            if (radius >= 1.0f) continue;
            float coverage = 1.0f - Mathf.SmoothStep(WetCoreFraction * WetCoreFraction, 1.0f, radius);
            float top = surge.ToeHeight + runUp * (1.0f - 0.67f * radius);
            Volume.StampColumn(x, z, top, surge.ToeHeight, coverage);
        }
    }

    private void Drain(Surge surge, float age, float peak, float waterline, float descent, ShoreImpactWash wash)
    {
        float y = Mathf.Max(waterline, peak - 0.5f * GravityMps2 * age * age);
        float afterArrival = age - descent;
        float supply = 1.0f - Mathf.SmoothStep(0.0f, DrainTailSeconds, afterArrival);
        WetDrainageBand(surge.Rock, y, supply);
        if (afterArrival <= 0.0f)
            return;
        float discharge = Mathf.SmoothStep(0.0f, ReturnFoamRiseSeconds, afterArrival) * supply;
        float flowWidth = 0.85f + 0.12f * surge.Speed;
        var outlet = surge.Rock + surge.Outward * (DrainOutletOffsetM + Mathf.Min(afterArrival, 1.5f) * 0.40f);
        wash.DepositOutflow(outlet, surge.Outward, flowWidth, discharge * Mathf.Clamp(surge.Speed / 11.0f, 0.0f, 0.70f));
    }

    private void WetDrainageBand(Vector2 outlet, float height, float supply)
    {
        var center = (outlet - RockFilmVolume.Origin) / RockFilmVolume.CellMeters - Vector2.One * 0.5f;
        float radius = RunnelHalfWidthMeters / RockFilmVolume.CellMeters;
        int reach = Mathf.CeilToInt(radius);
        for (int z = Mathf.FloorToInt(center.Y) - reach; z <= Mathf.CeilToInt(center.Y) + reach; z++)
        for (int x = Mathf.FloorToInt(center.X) - reach; x <= Mathf.CeilToInt(center.X) + reach; x++)
        {
            float offset = new Vector2(x, z).DistanceTo(center) / radius;
            float water = 0.52f * supply * (1.0f - Mathf.SmoothStep(0.20f, 1.0f, offset));
            Volume.StampColumn(x, z, height + RunnelVerticalHalfSpanMeters, height, water);
        }
    }

    public void Clear()
    {
        _surges.Clear();
        Volume.Clear();
    }
}
