using Godot;
using System;
using System.IO;

internal sealed class VoyageSurfaceCurrentMap
{
    private const float GridMeters = 125f;
    private const float BandShoulderMeters = 250f;
    private static readonly Vector2 OpenSeaResidual = new(0.08f, 0.15f);
    private readonly record struct Harmonic(Vector2 Residual, Vector2 Cosine, Vector2 Sine)
    {
        internal Vector2 At(float cosine, float sine) => Residual + Cosine * cosine + Sine * sine;
    }

    private readonly Rect2 _bounds;
    private readonly Vector2I _last;
    private readonly Harmonic[] _grid;
    private readonly Rect2[] _stormSources;
    internal ReadOnlySpan<Rect2> StormSources => _stormSources;

    internal VoyageSurfaceCurrentMap(VoyageChart chart)
    {
        _bounds = chart.Bounds;
        var bands = chart.Hydrography.SurfaceCurrents;
        if (bands.Length < 2) throw new InvalidDataException("North Reach requires multiple surface current bands.");
        _stormSources = new Rect2[bands.Length];
        for (int i = 0; i < bands.Length; i++)
        {
            ValidateBand(bands[i]);
            _stormSources[i] = bands[i].StormSource;
        }
        _last = (Vector2I)(_bounds.Size / GridMeters).Ceil();
        _grid = Bake(bands);
    }

    private void ValidateBand(WorldSurfaceCurrentBand band)
    {
        if (band == null || !ValidBounds(band.Bounds) || !ValidBounds(band.StormSource) ||
            !_bounds.Encloses(band.Bounds) || !band.Bounds.Encloses(band.StormSource) ||
            !band.Residual.IsFinite() || !band.Flood.IsFinite() || !float.IsFinite(band.FloodLagHours))
            throw new InvalidDataException("A surface current band requires finite transport and a source within its chart bounds.");
    }

    private static bool ValidBounds(Rect2 bounds) =>
        bounds.Position.IsFinite() && bounds.Size.IsFinite() && bounds.Size.X > 0f && bounds.Size.Y > 0f;

    private Harmonic[] Bake(WorldSurfaceCurrentBand[] bands)
    {
        var coefficients = new Harmonic[bands.Length];
        Rect2 affected = bands[0].Bounds;
        for (int i = 0; i < bands.Length; i++)
        {
            var band = bands[i];
            affected = affected.Merge(band.Bounds);
            var (sine, cosine) = Math.SinCos(Ocean.SemidiurnalTidePhase(band.FloodLagHours));
            coefficients[i] = new(band.Residual, band.Flood * (float)cosine, band.Flood * (float)sine);
        }
        var grid = new Harmonic[checked((_last.X + 1) * (_last.Y + 1))];
        Array.Fill(grid, new(OpenSeaResidual, Vector2.Zero, Vector2.Zero));
        var low = (Vector2I)((affected.Position - _bounds.Position) / GridMeters).Floor();
        var high = ((Vector2I)((affected.End - _bounds.Position) / GridMeters).Ceil()).Min(_last);
        for (int z = low.Y; z <= high.Y; z++)
        for (int x = low.X; x <= high.X; x++)
            grid[Index(x, z)] = BlendBands(_bounds.Position + new Vector2(x, z) * GridMeters, bands, coefficients);
        return grid;
    }

    private static Harmonic BlendBands(Vector2 at, WorldSurfaceCurrentBand[] bands, Harmonic[] coefficients)
    {
        float weight = 0f;
        Vector2 residual = Vector2.Zero, cosine = Vector2.Zero, sine = Vector2.Zero;
        for (int i = 0; i < bands.Length; i++)
        {
            var bounds = bands[i].Bounds;
            var edge = (at - bounds.Position).Min(bounds.End - at);
            float influence = Mathf.SmoothStep(0f, BandShoulderMeters, Mathf.Min(edge.X, edge.Y));
            var coefficient = coefficients[i];
            weight += influence;
            residual += coefficient.Residual * influence;
            cosine += coefficient.Cosine * influence;
            sine += coefficient.Sine * influence;
        }
        float normalization = 1f / Mathf.Max(1f, weight);
        return new((residual + OpenSeaResidual * Mathf.Max(0f, 1f - weight)) * normalization,
            cosine * normalization, sine * normalization);
    }

    internal Vector2 Sample(Vector2 at, double phase)
    {
        var point = ((at - _bounds.Position) / GridMeters).Clamp(Vector2.Zero, _last);
        var low = ((Vector2I)point).Min(_last - Vector2I.One);
        var fraction = point - (Vector2)low;
        var (sine, cosine) = Math.SinCos(phase);
        int north = Index(low.X, low.Y), south = north + _last.X + 1;
        var near = _grid[north].At((float)cosine, (float)sine).Lerp(_grid[north + 1].At((float)cosine, (float)sine), fraction.X);
        var far = _grid[south].At((float)cosine, (float)sine).Lerp(_grid[south + 1].At((float)cosine, (float)sine), fraction.X);
        return near.Lerp(far, fraction.Y);
    }

    private int Index(int x, int z) => z * (_last.X + 1) + x;
}
