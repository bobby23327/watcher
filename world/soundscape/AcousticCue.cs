using Godot;
using System;

[GlobalClass]
public partial class AcousticCue : Resource
{
    [Export] public string Id { get; set; }
    [Export] public AudioStream[] Clips { get; set; } = [];
    [Export] public float MinimumGainDb { get; set; } = -24;
    [Export] public float MaximumGainDb { get; set; } = -8;
    [Export] public float RangeMeters { get; set; } = 40;
    [Export] public string CaptionKey { get; set; } = "";

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || Clips.Length == 0 || Array.Exists(Clips, clip => clip == null)
            || !float.IsFinite(MinimumGainDb) || !float.IsFinite(MaximumGainDb) || MinimumGainDb > MaximumGainDb
            || !float.IsFinite(RangeMeters) || RangeMeters < 0)
            throw new InvalidOperationException($"Invalid audio cue '{Id}'.");
    }

    internal AudioStream Select(int sequence) => Clips[(uint)sequence % (uint)Clips.Length];
    internal float Level(float strength) => Mathf.Lerp(MinimumGainDb, MaximumGainDb, Mathf.Clamp(strength, 0, 1));
}
