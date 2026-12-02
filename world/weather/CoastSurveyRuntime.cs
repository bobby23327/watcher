using Godot;
using System;

internal sealed class CoastSurveyRuntime(CoastSurveyDefinition source)
{
    private readonly record struct GridStamp(Vector2I Size, Vector2 Center, float CellMeters)
    {
        internal static GridStamp From(CoastSurveyGrid grid) => grid == null
            ? throw new ArgumentException("A compiled coast survey requires both survey grids.", nameof(grid))
            : new(grid.Size, grid.CenterMeters, grid.CellMeters);
    }

    private readonly record struct Stamp(Image Soundings, Image Shore, Image Barriers, Image Terrain,
        Image RockAtlas, GridStamp SoundingGrid, GridStamp TidalGrid, float OffshoreElevationBlendMeters)
    {
        internal static Stamp From(CoastSurveyDefinition definition) => new(definition.Soundings, definition.ShoreDistance,
            definition.TidalBarriers, definition.TidalTerrain, definition.RockWaterlines,
            GridStamp.From(definition.Grid), GridStamp.From(definition.TidalGrid), definition.OffshoreElevationBlendMeters);
    }

    private readonly Stamp _stamp = Stamp.From(source);
    private CoastalBathymetry _bed;
    private TidePoolSurveyMaps _pools;
    private RockWaterlineField _rocks;

    internal bool Matches(CoastSurveyDefinition definition) => _stamp == Stamp.From(definition);
    internal CoastalBathymetry Bathymetry => _bed ??= new(source);
    internal TidePoolSurveyMaps Pools => _pools ??= new(source);
    internal RockWaterlineField RockWaterlines => _rocks ??= new(source.RockWaterlines, source.TidalGrid);
}
