using Godot;

[Tool, GlobalClass]
public partial class WeatherPreview : WeatherProcess
{
    [Export] public WeatherPreset Preset { get; set; }
}
