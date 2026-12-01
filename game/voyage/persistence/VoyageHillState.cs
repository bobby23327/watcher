#nullable enable
using System;
using System.IO;
using System.Text.Json.Serialization;

public readonly record struct VoyageHillEvent(
    [property: JsonRequired] int Id,
    [property: JsonRequired] float ChartX,
    [property: JsonRequired] float ChartZ,
    [property: JsonRequired] OceanHillArchetype Archetype,
    [property: JsonRequired] double StartSeconds,
    [property: JsonRequired] float LifetimeSeconds,
    [property: JsonRequired] int Slot,
    [property: JsonRequired] double BirthDrift)
{
    internal static VoyageHillEvent From(OceanHillEvent hill) =>
        new(hill.Id, hill.Center.X, hill.Center.Y, hill.Archetype, hill.StartSeconds, hill.LifetimeSeconds, hill.Slot, hill.BirthDrift);

    internal OceanHillEvent ToEvent() => new(Id, new(ChartX, ChartZ), Archetype, StartSeconds, LifetimeSeconds, Slot, BirthDrift);
}

public sealed record VoyageHillState(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageHillSettings? Settings,
    [property: JsonRequired] VoyageHillEvent[] Events,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageHillSwellState? Swell = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] float? WeatherStrength = null)
{
    public bool Equals(VoyageHillState? other) =>
        other != null && Settings == other.Settings && Swell == other.Swell &&
        Nullable.Equals(WeatherStrength, other.WeatherStrength) && Events.AsSpan().SequenceEqual(other.Events);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Settings);
        hash.Add(Swell);
        hash.Add(WeatherStrength);
        if (Events != null)
            foreach (var entry in Events) hash.Add(entry);
        return hash.ToHashCode();
    }

    internal OceanHillEvent[] ToEvents() => Array.ConvertAll(Events, entry => entry.ToEvent());

    internal void Validate(double waveSeconds)
    {
        if (Events == null || Events.Length > OceanHillSystem.MaximumLocalEvents ||
            (Events.Length == 0 && Settings == null && Swell == null && WeatherStrength == null))
            throw new InvalidDataException("The saved ocean hill state is empty or exceeds the event limit.");
        if (WeatherStrength is { } strength && (!float.IsFinite(strength) || strength is < 0f or > 1f || Swell != null))
            throw new InvalidDataException("The saved ocean hill weather strength must be between zero and one and cannot accompany legacy swell.");
        try
        {
            Settings?.Validate();
            Swell?.Validate();
            OceanHillSystem.ValidateEvents(ToEvents(), waveSeconds);
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("The saved ocean hill parameters or event geometry are invalid.", error);
        }
    }
}

public readonly record struct VoyageHillSwellState(
    [property: JsonRequired] float StartRmsMeters,
    [property: JsonRequired] float TargetRmsMeters,
    [property: JsonRequired] double ElapsedSeconds)
{
    private const double LegacyTransitionSeconds = 24d;

    internal void Validate()
    {
        if (!float.IsFinite(StartRmsMeters) || StartRmsMeters < 0f ||
            !float.IsFinite(TargetRmsMeters) || TargetRmsMeters < 0f ||
            !double.IsFinite(ElapsedSeconds) || ElapsedSeconds is < 0d or > LegacyTransitionSeconds)
            throw new ArgumentOutOfRangeException(nameof(VoyageHillSwellState));
    }
}
