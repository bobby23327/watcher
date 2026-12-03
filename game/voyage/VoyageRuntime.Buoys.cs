using Godot;
using System;

internal sealed partial class VoyageRuntime
{
    private VoyageBuoys _buoys;

    private void PrepareBuoys(ResourcePreloader opening)
    {
        const string AssetPath = "res://game/voyage/buoys/voyage_buoy_assets.tres";
        var assets = opening == null ? GD.Load<VoyageBuoyAssets>(AssetPath) : VoyageOpeningPlan.Require<VoyageBuoyAssets>(opening, "VoyageBuoys");
        if (assets == null) throw new InvalidOperationException($"Cannot load {AssetPath}.");
        assets.Validate();
        _buoys = new VoyageBuoys { Name = "Buoys" };
        AddChild(_buoys);
        _buoys.Configure(_chart.BuoyLayout, assets, _station.Ocean, _station.Clock, _station.Coast.Soundscape.Bank, _station.Audio);
        VoyageBuoyLegend.AddTo(_buoys, _chart);
    }

    internal static string SavePathForLayout(string path, VoyageBuoyLayout layout, string obstacleRevision = null)
    {
        if (layout == null || path != VoyageStorage.DefaultPath) return path;
        string revision = obstacleRevision == null ? layout.Revision : $"{layout.Revision}-{obstacleRevision}";
        return $"user://voyage-anchor-{revision}.json";
    }

    internal void SetBuoysForReplay(bool enabled) => _buoys.SetEnabled(enabled);
}
