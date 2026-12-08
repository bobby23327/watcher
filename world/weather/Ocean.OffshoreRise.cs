using Godot;
using System;
using System.IO;
using Watcher.Domain.Voyage;

public partial class Ocean
{
    private VoyageOffshoreRiseCoast _voyageOffshoreRise;
    private float _publishedOffshoreRiseCeiling;

    internal float OffshoreRiseTransitionWidthMeters => OffshoreRiseField.TransitionWidthMeters(OffshoreRiseMeters);
    internal int VoyageOffshoreRiseZoneCount => _voyageOffshoreRise?.ZoneCount ?? 0;

    private void EnableOffshoreRiseForVoyage()
    {
        _voyageOffshoreRise?.Dispose();
        var chart = ResourceLoader.Load<VoyageChartDefinition>(VoyageChart.ManifestPath)
            ?? throw new InvalidDataException($"Cannot load the voyage offshore rise zones from {VoyageChart.ManifestPath}.");
        _voyageOffshoreRise = new VoyageOffshoreRiseCoast(chart);
        PublishOffshoreRiseToMaterials(zonesChanged: true);
    }

    private void ReleaseOffshoreRise()
    {
        foreach (var material in _hillMaterials)
        {
            if (!IsInstanceValid(material)) continue;
            material.SetShaderParameter(VoyageOffshoreRiseCoast.ZoneCountUniform, 0);
            material.SetShaderParameter(VoyageOffshoreRiseCoast.ZonesUniform, default(Variant));
        }
        _voyageOffshoreRise?.Dispose();
        _voyageOffshoreRise = null;
    }

    private void BindOffshoreRiseToMaterial(ShaderMaterial material)
    {
        if (_voyageOffshoreRise != null)
            _voyageOffshoreRise.Bind(material, OffshoreRiseMeters);
        else
        {
            material.SetShaderParameter(VoyageOffshoreRiseCoast.ZoneCountUniform, 0);
            material.SetShaderParameter(VoyageOffshoreRiseCoast.ProfileUniform, VoyageOffshoreRiseCoast.ProfileVector(OffshoreRiseMeters));
        }
        material.SetShaderParameter(SurfaceUniform.OffshoreRiseM, OffshoreRiseMeters);
    }

    private void PublishOffshoreRiseToMaterials(bool zonesChanged = false)
    {
        var profile = VoyageOffshoreRiseCoast.ProfileVector(OffshoreRiseMeters);
        WaterParameters.Set(VoyageOffshoreRiseCoast.ProfileUniform, profile);
        for (int i = _hillMaterials.Count - 1; i >= 0; i--)
        {
            var material = _hillMaterials[i];
            if (!IsInstanceValid(material)) { _hillMaterials.RemoveAt(i); continue; }
            if (zonesChanged && _voyageOffshoreRise != null) _voyageOffshoreRise.Bind(material, OffshoreRiseMeters);
            else material.SetShaderParameter(VoyageOffshoreRiseCoast.ProfileUniform, profile);
            material.SetShaderParameter(SurfaceUniform.OffshoreRiseM, OffshoreRiseMeters);
        }
        float ceiling = Mathf.Ceil(OffshoreRiseMeters);
        if (ceiling != _publishedOffshoreRiseCeiling)
        {
            _publishedOffshoreRiseCeiling = ceiling;
            RefreshCombinedCullingBounds();
        }
    }

    internal float OffshoreRiseHeightAt(Vector2 coastXz)
    {
        if (OffshoreRiseMeters == 0f) return 0f;
        if (!_voyageEnabled) return _localWaves.Bed.OffshoreRiseAt(coastXz, OffshoreRiseMeters);
        return _voyageOffshoreRise != null
            ? _voyageOffshoreRise.SampleHeight(HillChartPosition(coastXz), OffshoreRiseMeters)
            : OffshoreRiseMeters;
    }

    internal float OffshoreRiseAtWorld(Vector2 engineXZ) => OffshoreRiseHeightAt(ToCoastXZ(engineXZ));

    internal float OffshoreRiseAtChart(Vector2 chartXz)
    {
        if (!chartXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(chartXz));
        if (OffshoreRiseMeters == 0f) return 0f;
        if (!_voyageEnabled) return OffshoreRiseAtWorld(chartXz);
        return _voyageOffshoreRise != null
            ? _voyageOffshoreRise.SampleHeight(chartXz, OffshoreRiseMeters)
            : OffshoreRiseMeters;
    }

    internal float MeanVoyageSurfaceLevelAt(Vector2 engineXZ) =>
        _pose.Origin.Y + MeanLocalHeight(ToCoastXZ(engineXZ));

    internal float MeanVoyageSurfaceLevelAtChart(Vector2 chartXz) =>
        _pose.Origin.Y + TideLevel + OffshoreRiseAtChart(chartXz);
}
