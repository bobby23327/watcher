using Godot;
using System;
using System.Linq;

[Tool, GlobalClass]
public partial class WeatherPreviewCatalog : Resource
{
    [Export] public Godot.Collections.Array<WeatherPreview> Entries { get; set; } = new();

    internal static WeatherPreviewCatalog Standard =>
        GD.Load<WeatherPreviewCatalog>("res://world/weather/processes/previews/standard.tres");

    internal WatchStation.SeaState InitialSea(WeatherPreset preset)
    {
        if (!Enum.IsDefined(preset)) throw new ArgumentOutOfRangeException(nameof(preset));
        var preview = Entries.Single(entry => entry != null && entry.Preset == preset);
        if (preview.Stages.Count == 0 || preview.Stages[0] == null)
            throw new InvalidOperationException($"{preview.ResourcePath} needs an opening stage.");
        return preview.Stages[0].Sea;
    }
}
