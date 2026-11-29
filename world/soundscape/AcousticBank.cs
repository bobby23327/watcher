using Godot;
using System;
using System.Collections.Generic;

[GlobalClass]
public partial class AcousticBank : Resource
{
    [Export] public AcousticCue[] Cues { get; set; } = [];
    private Dictionary<string, AcousticCue> _index;

    internal AcousticCue Require(string id)
    {
        _index ??= Index();
        return _index.TryGetValue(id, out var cue) ? cue
            : throw new InvalidOperationException($"Audio cue '{id}' is missing in {ResourcePath}.");
    }

    private Dictionary<string, AcousticCue> Index()
    {
        var index = new Dictionary<string, AcousticCue>(Cues.Length, StringComparer.Ordinal);
        foreach (var cue in Cues)
        {
            ArgumentNullException.ThrowIfNull(cue);
            cue.Validate();
            if (!index.TryAdd(cue.Id, cue))
                throw new InvalidOperationException($"Duplicate audio cue '{cue.Id}' in {ResourcePath}.");
        }
        return index;
    }
}
