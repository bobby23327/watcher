using Godot;
using System.Linq;

public partial class WindowGrowthPatch : Node3D, IVisualWindReceiver
{
    [Export(PropertyHint.Range, "0,0.65,0.01,suffix:m")]
    public float GaleTravel { get; set; } = 0.23f;

    private GeometryInstance3D[] _plants;

    public void SetWind(HorizontalWind wind)
    {
        _plants ??= GetChildren().OfType<GeometryInstance3D>().ToArray();
        foreach (var plant in _plants)
            wind.Bend(plant, GaleTravel);
    }
}
