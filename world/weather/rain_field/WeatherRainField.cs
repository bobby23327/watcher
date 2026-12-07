using Godot;
using System;
using Watcher.Domain.Weather;

internal readonly record struct RainFieldSample(float RainRateMmPerHour, float ExtinctionPerMetre);

internal readonly record struct RainFieldInfluence(Vector2 Centre, float Radius, float Feather, float Strength,
    RainInfluence Rain)
{
    internal float WeightAt(Vector2 point) =>
        RainFieldMath.InfluenceWeight(Centre.DistanceSquaredTo(point), Radius, Feather, Strength);

    internal bool CanReach(Vector3 point, float reach) => Rain.Rate > 0f &&
        (Radius == 0f || Centre.DistanceSquaredTo(new(point.X, point.Z)) < (Radius + reach) * (Radius + reach));
}

internal sealed class WeatherRainField
{
    internal const int MaxCells = Weather.MaxEventStorms + 1;
    private readonly RainFieldCell[] _cells = new RainFieldCell[MaxCells];
    private RainFieldInfluence[] _influences = Array.Empty<RainFieldInfluence>();
    private int _cellCount, _influenceCount;
    internal ReadOnlySpan<RainFieldCell> Cells => _cells.AsSpan(0, _cellCount);
    internal ReadOnlySpan<RainFieldInfluence> Influences => _influences.AsSpan(0, _influenceCount);
    internal float BackgroundRate { get; private set; }
    internal float SeaLevelMeters { get; private set; }
    internal RainFrontSnapshot Front { get; private set; }
    internal Vector4 Whiteout { get; set; }

    internal bool HasRain
    {
        get
        {
            if (BackgroundRate > 0f || Front.Strength > 0f || !Cells.IsEmpty) return true;
            foreach (var influence in Influences)
                if (influence.Rain.Rate > 0f) return true;
            return false;
        }
    }

    internal bool Matches(WeatherRainField other) =>
        BackgroundRate == other.BackgroundRate && SeaLevelMeters == other.SeaLevelMeters && Front == other.Front && Whiteout == other.Whiteout &&
        Cells.SequenceEqual(other.Cells) && Influences.SequenceEqual(other.Influences);

    internal void Begin(float rainRate, RainFrontSnapshot front, float seaLevelMeters = 0f)
    {
        if (!float.IsFinite(rainRate) || rainRate is < 0f or > 100f)
            throw new ArgumentOutOfRangeException(nameof(rainRate));
        if (!float.IsFinite(seaLevelMeters)) throw new ArgumentOutOfRangeException(nameof(seaLevelMeters));
        BackgroundRate = rainRate;
        SeaLevelMeters = seaLevelMeters;
        Front = front;
        (_cellCount, _influenceCount) = (0, 0);
    }

    internal void Add(RainFieldCell cell)
    {
        if (cell.Peak <= 0f) return;
        if (_cellCount >= MaxCells) throw new InvalidOperationException("The rain field has more cells than the weather system supports.");
        _cells[_cellCount++] = cell;
    }

    internal void Add(RainFieldInfluence influence)
    {
        if (_influenceCount == _influences.Length)
            Array.Resize(ref _influences, Math.Max(4, checked(_influences.Length * 2)));
        _influences[_influenceCount++] = influence;
    }

    internal RainFieldSample Sample(Vector3 point)
    {
        if (!point.IsFinite()) throw new ArgumentOutOfRangeException(nameof(point));
        float rate = RateAt(point);
        if (point.Y < SeaLevelMeters) return new(rate, 0f);
        var pulsePosition = new Vector3(Whiteout.X, Whiteout.Y, Whiteout.Z);
        float pulse = RainFieldMath.WhiteoutExtinction(rate, pulsePosition.DistanceSquaredTo(point), Whiteout.W);
        return new(rate, RainFieldMath.Extinction(rate, point.Y) + pulse);
    }

    internal float RateAt(Vector3 point)
    {
        float rate = BackgroundRate;
        foreach (var cell in Cells) rate = Mathf.Max(rate, cell.RateAt(point));
        if (Front.Strength > 0f) rate = Mathf.Max(rate, Front.RateAt(point.X, point.Z));
        var horizontal = new Vector2(point.X, point.Z);
        foreach (var influence in Influences)
            rate = RainFieldMath.ApplyInfluence(rate, influence.Rain.Rate, influence.WeightAt(horizontal),
                influence.Rain.Composition == RainInfluence.Mode.AtLeast);
        return Mathf.Clamp(rate, 0f, 100f);
    }

    internal bool CanReach(Vector3 point, float radius)
    {
        if (BackgroundRate > 0f) return true;
        float flatDepth = Front.PlaneMetres - RainFieldMath.Axis(point.X, point.Z, Front.East, Front.South);
        if (Front.Strength > 0f && flatDepth + radius + RainFieldMath.WallBendReach() > RainFieldMath.WallRainStart())
            return true;
        foreach (var cell in Cells)
            if (cell.CanReach(point, radius)) return true;
        foreach (var influence in Influences)
            if (influence.CanReach(point, radius)) return true;
        return false;
    }
}
