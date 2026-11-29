using Godot;

internal sealed partial class VoyageRuntime
{
    private VoyageBuoys _buoys;

    private void PrepareBuoys()
    {
        _buoys = new VoyageBuoys { Name = "Buoys" };
        AddChild(_buoys);
        _buoys.Configure(_chart.BuoyLayout, _station.Ocean, _station.Clock, _station.Coast.Soundscape.Bank, _station.Audio);
        VoyageBuoyLegend.AddTo(_buoys, _chart);
    }

    internal static string SavePathForLayout(string path, VoyageBuoyLayout layout)
    {
        if (layout == null || path != VoyageStorage.DefaultPath) return path;
        return $"user://voyage-{layout.Revision}.json";
    }

    internal void SetBuoysForReplay(bool enabled) => _buoys.SetEnabled(enabled);
}
