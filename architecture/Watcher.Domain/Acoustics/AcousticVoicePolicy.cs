using System;

namespace Watcher.Domain.Acoustics;

public enum AcousticVoiceClass { Bed, World, Focus }

public readonly record struct AcousticVoiceScore(AcousticVoiceClass Class, float LoudnessDb, long Sequence)
{
    public AcousticVoiceClass Class { get; } = (uint)Class <= (uint)AcousticVoiceClass.Focus
        ? Class : throw new ArgumentOutOfRangeException(nameof(Class));

    public float LoudnessDb { get; } = !float.IsNaN(LoudnessDb) && LoudnessDb != float.PositiveInfinity
        ? LoudnessDb : throw new ArgumentOutOfRangeException(nameof(LoudnessDb));
}

public static class AcousticVoicePolicy
{
    private const int BedReservation = 8;
    private const int WorldReservation = 16;
    private const int FocusReservation = 8;
    private const int ClassCount = (int)AcousticVoiceClass.Focus + 1;
    public const int Capacity = BedReservation + WorldReservation + FocusReservation;

    // The caller appends at current.Length, replaces a slot at a smaller index, or declines on -1.
    public static int Admit(ReadOnlySpan<AcousticVoiceScore> current, AcousticVoiceScore incoming)
    {
        if (current.Length > Capacity) throw new ArgumentOutOfRangeException(nameof(current));
        if (current.Length < Capacity) return current.Length;

        Span<int> counts = stackalloc int[ClassCount];
        counts.Clear();
        foreach (var voice in current) counts[(int)voice.Class]++;
        bool reclaim = counts[(int)incoming.Class] < Reservation(incoming.Class);
        int victim = WeakestSlot(current, counts, incoming.Class, reclaim);
        return victim >= 0 && (reclaim || Stronger(incoming, current[victim])) ? victim : -1;
    }

    private static int WeakestSlot(ReadOnlySpan<AcousticVoiceScore> current, ReadOnlySpan<int> counts,
        AcousticVoiceClass incoming, bool reclaim)
    {
        int victim = -1;
        for (int i = 0; i < current.Length; i++)
        {
            var candidate = current[i];
            bool borrowed = counts[(int)candidate.Class] > Reservation(candidate.Class);
            // Reclaiming a reservation must reduce a different class's occupancy.
            if (!borrowed && (reclaim || candidate.Class != incoming)) continue;
            if (victim < 0 || Stronger(current[victim], candidate)) victim = i;
        }
        return victim;
    }

    private static bool Stronger(AcousticVoiceScore first, AcousticVoiceScore second) =>
        first.LoudnessDb > second.LoudnessDb || first.LoudnessDb == second.LoudnessDb && first.Sequence < second.Sequence;

    private static int Reservation(AcousticVoiceClass voiceClass) => voiceClass switch
    {
        AcousticVoiceClass.Bed => BedReservation,
        AcousticVoiceClass.World => WorldReservation,
        AcousticVoiceClass.Focus => FocusReservation,
        _ => throw new ArgumentOutOfRangeException(nameof(voiceClass))
    };
}
