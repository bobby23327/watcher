using Godot;
using System;
using System.Runtime.CompilerServices;

internal sealed class CoastSurveyRuntime(CoastSurveyDefinition source)
{
    private const string BakedRockAtlas = "res://world/weather/rock_waterlines.res";
    private static readonly ConditionalWeakTable<CoastSurveyDefinition, RockSource> ReleasedRockSources = new();

    private sealed class RockSource(Image image)
    {
        private readonly WeakReference<Image> _image = new(image);

        internal Image Read()
        {
            if (_image.TryGetTarget(out var image) && GodotObject.IsInstanceValid(image)) return image;
            image = ResourceLoader.Load<Image>(BakedRockAtlas)
                ?? throw new InvalidOperationException($"Cannot reload the basalt waterline atlas {BakedRockAtlas}.");
            _image.SetTarget(image);
            return image;
        }
    }

    private readonly record struct GridStamp(Vector2I Size, Vector2 Center, float CellMeters)
    {
        internal static GridStamp From(CoastSurveyGrid grid) => grid == null
            ? throw new ArgumentException("A compiled coast survey requires both survey grids.", nameof(grid))
            : new(grid.Size, grid.CenterMeters, grid.CellMeters);
    }

    private readonly record struct Stamp(Image Soundings, Image Shore, Image Barriers, Image Terrain,
        ulong RockAtlasId, bool HasBakedRockAtlas, GridStamp SoundingGrid, GridStamp TidalGrid, float OffshoreElevationBlendMeters)
    {
        internal static Stamp From(CoastSurveyDefinition definition)
        {
            var atlas = definition.RockWaterlines;
            bool baked = CanRelease(definition, atlas);
            return new(definition.Soundings, definition.ShoreDistance, definition.TidalBarriers, definition.TidalTerrain,
                baked ? 0 : atlas?.GetInstanceId() ?? 0, baked, GridStamp.From(definition.Grid),
                GridStamp.From(definition.TidalGrid), definition.OffshoreElevationBlendMeters);
        }
    }

    private readonly Stamp _stamp = Stamp.From(source);
    private CoastalBathymetry _bed;
    private TidePoolSurveyMaps _pools;
    private RockWaterlineField _rocks;

    internal bool Matches(CoastSurveyDefinition definition) => _stamp == Stamp.From(definition);
    internal CoastalBathymetry Bathymetry => _bed ??= new(source);
    internal TidePoolSurveyMaps Pools
    {
        get
        {
            var pools = _pools ??= new(source);
            // The sea checks the exported atlas before binding the shared waterline field.
            if (source.RockWaterlines == null && ReleasedRockSources.TryGetValue(source, out var released))
                source.RockWaterlines = released.Read();
            return pools;
        }
    }

    internal RockWaterlineField RockWaterlines
    {
        get
        {
            var atlas = source.RockWaterlines;
            if (atlas == null && ReleasedRockSources.TryGetValue(source, out var released)) atlas = released.Read();
            _rocks ??= new(atlas, source.TidalGrid);
            if (atlas != null && CanRelease(source, atlas))
            {
                ReleasedRockSources.GetValue(source, _ => new(atlas));
                source.RockWaterlines = null;
            }
            return _rocks;
        }
    }

    private static bool CanRelease(CoastSurveyDefinition definition, Image atlas) =>
        !Engine.IsEditorHint() && definition.ResourcePath.StartsWith("res://", StringComparison.Ordinal) &&
        (atlas == null ? ReleasedRockSources.TryGetValue(definition, out _) : atlas.ResourcePath == BakedRockAtlas);
}
