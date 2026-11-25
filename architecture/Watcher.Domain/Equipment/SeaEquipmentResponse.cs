using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Numerics;

namespace Watcher.Domain.Equipment;

public enum CalibrationDrive { Forward, StallThenReverse }

public readonly record struct WindMotion
{
    public float BreezeWeight { get; }
    public float GaleWeight { get; }

    public WindMotion(float breezeWeight, float galeWeight)
    {
        if (!float.IsFinite(breezeWeight) || breezeWeight < 0) throw new ArgumentOutOfRangeException(nameof(breezeWeight));
        if (!float.IsFinite(galeWeight) || galeWeight < 0) throw new ArgumentOutOfRangeException(nameof(galeWeight));
        BreezeWeight = breezeWeight;
        GaleWeight = galeWeight;
    }

    public float At(float breeze, float gale) => BreezeWeight * breeze + GaleWeight * gale;
}

public readonly record struct HarbourResponse(WindMotion Rigging, bool SaltDeposits, float ExhaustRate);
public readonly record struct NeedleResponse(WindMotion Cups, CalibrationDrive Drive, bool Corona)
{
    public bool TimesFault => Drive == CalibrationDrive.StallThenReverse || Corona;

    public (float GearRatio, bool Vibrating) GearAt(float elapsed, float pause, float reverseRatio)
    {
        if (!float.IsFinite(elapsed) || elapsed < 0) throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (!float.IsFinite(pause) || pause < 0) throw new ArgumentOutOfRangeException(nameof(pause));
        if (!float.IsFinite(reverseRatio) || reverseRatio < 0) throw new ArgumentOutOfRangeException(nameof(reverseRatio));
        if (Drive == CalibrationDrive.Forward) return (1, false);
        return (elapsed > pause ? -reverseRatio : 0, elapsed < pause);
    }
}

public sealed record SeaEquipmentResponse
{
    public HarbourResponse Harbour { get; }
    public NeedleResponse Needle { get; }
    public bool MirrorSalt { get; }
    public Vector2 Atmosphere { get; }

    public SeaEquipmentResponse(HarbourResponse harbour, NeedleResponse needle, bool mirrorSalt, Vector2 atmosphere)
    {
        if (!float.IsFinite(harbour.ExhaustRate) || harbour.ExhaustRate < 0)
            throw new ArgumentOutOfRangeException(nameof(harbour), "The exhaust playback rate must be finite and nonnegative.");
        if (!Enum.IsDefined(needle.Drive)) throw new ArgumentOutOfRangeException(nameof(needle));
        if (!(atmosphere.X is >= 0 and <= 1 && atmosphere.Y is >= 0 and <= 1))
            throw new ArgumentOutOfRangeException(nameof(atmosphere), "Atmospheric shader weights must be in [0,1].");
        Harbour = harbour;
        Needle = needle;
        MirrorSalt = mirrorSalt;
        Atmosphere = atmosphere;
    }
}

public sealed class SeaEquipmentTable<TState> where TState : struct, Enum
{
    private readonly FrozenDictionary<TState, SeaEquipmentResponse> _rows;

    public SeaEquipmentTable(IEnumerable<KeyValuePair<TState, SeaEquipmentResponse>> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        var rows = new Dictionary<TState, SeaEquipmentResponse>();
        foreach (var (state, response) in definitions)
        {
            if (!Enum.IsDefined(state)) throw new ArgumentOutOfRangeException(nameof(definitions), state, "Unknown sea state.");
            ArgumentNullException.ThrowIfNull(response);
            if (!rows.TryAdd(state, response)) throw new ArgumentException($"Duplicate equipment profile for {state}.", nameof(definitions));
        }
        foreach (var state in Enum.GetValues<TState>())
            if (!rows.ContainsKey(state)) throw new ArgumentException($"Missing equipment profile for {state}.", nameof(definitions));
        _rows = rows.ToFrozenDictionary();
    }

    public SeaEquipmentResponse For(TState state) => _rows.TryGetValue(state, out var response) ? response :
        throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown sea state.");
}
