using System;
using System.Collections.Generic;

namespace Watcher.Domain.Environment;

public enum GullClip { Glide, Flap, Land, Settle, Perch, Turn, Takeoff }

public sealed class GullFlightProfile
{
    private readonly double[] _durations;
    public double ToeOff { get; }
    public double PowerStart { get; }
    public double PowerEnd { get; }
    public double Duration(GullClip clip) => _durations[(int)clip];

    public GullFlightProfile(IReadOnlyList<double> durations, double toeOff, double powerStart, double powerEnd)
    {
        ArgumentNullException.ThrowIfNull(durations);
        if (durations.Count != Enum.GetValues<GullClip>().Length)
            throw new ArgumentException("Every gull motion needs a duration.", nameof(durations));
        _durations = new double[durations.Count];
        for (int i = 0; i < durations.Count; i++)
            _durations[i] = durations[i] > 0 && double.IsFinite(durations[i]) ? durations[i]
                : throw new ArgumentOutOfRangeException(nameof(durations));
        ToeOff = Marker(toeOff, GullClip.Takeoff);
        PowerStart = Marker(powerStart, GullClip.Flap);
        PowerEnd = Marker(powerEnd, GullClip.Flap);
        if (PowerEnd <= PowerStart) throw new ArgumentOutOfRangeException(nameof(powerEnd));
    }

    private double Marker(double value, GullClip clip) =>
        value >= 0 && value <= Duration(clip) ? value : throw new ArgumentOutOfRangeException(nameof(value));
}

public sealed class GullFlightCycle(GullFlightProfile profile)
{
    private readonly GullFlightProfile _profile = profile ?? throw new ArgumentNullException(nameof(profile));
    public GullClip Clip { get; private set; } = GullClip.Glide;
    public double Time { get; private set; }
    public long Revision { get; private set; }
    public bool Finished => Time >= Duration(Clip);
    public double Duration(GullClip clip) => _profile.Duration(clip);
    public float PlantedSeconds(float dt) => Math.Clamp((float)(_profile.ToeOff - (Clip == GullClip.Takeoff ? Time : 0)), 0, dt);

    public void Advance(GullClip clip, double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!Enum.IsDefined(clip)) throw new ArgumentOutOfRangeException(nameof(clip));
        if (Clip != clip) { Clip = clip; Time = 0; Revision++; }
        Time += seconds;
    }

    public void Approach(float completedFraction)
    {
        Advance(GullClip.Land, 0);
        double target = Math.Clamp(completedFraction, 0, 1) * Duration(GullClip.Land);
        Advance(GullClip.Land, Math.Max(0, target - Time));
    }

    public float StrokeLift()
    {
        if (Clip != GullClip.Flap) return 0;
        double phase = Time % Duration(GullClip.Flap);
        if (phase <= _profile.PowerStart || phase >= _profile.PowerEnd) return 0;
        return (float)Math.Sin(Math.PI * (phase - _profile.PowerStart) / (_profile.PowerEnd - _profile.PowerStart));
    }
}
