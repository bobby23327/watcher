using Godot;
using System;

internal sealed class CrestSurveySites(CoastalBathymetry bed)
{
    private const float InnerSurveyFraction = 0.48f;
    private const int FieldSide = 6;
    internal const int FieldSamples = FieldSide * FieldSide;
    private const int SectorSide = 7;
    private const int SitesPerSectorSide = 4;
    private const int LatticeSide = SectorSide * SitesPerSectorSide;
    private const int SectorCount = SectorSide * SectorSide;
    private const float Radius = CrestFrontTracker.SurveyRadiusM - CrestSegment.MaximumRollingHalfLengthM;
    private const float Spacing = 2 * Radius / LatticeSide;
    private readonly Vector3[] _wave = new Vector3[FieldSamples];
    private readonly Vector2[] _sites = new Vector2[LatticeSide * LatticeSide];
    private readonly Vector2[] _soundings = new Vector2[LatticeSide * LatticeSide];
    private readonly Proposal[] _ranked = new Proposal[SectorCount];
    private Vector2 _center;
    private bool _hasSoundings;
    private Func<Vector2, float> _voyageDepthAt;
    private Func<Vector2, float> _voyageRiseHeightAt;

    internal void EnableVoyageSoundings(Func<Vector2, float> depthAt, Func<Vector2, float> riseHeightAt = null)
    {
        _voyageDepthAt = depthAt ?? throw new ArgumentNullException(nameof(depthAt));
        _voyageRiseHeightAt = riseHeightAt;
        _hasSoundings = false;
    }

    private readonly record struct Proposal(Vector2 Site, float Priority) : IComparable<Proposal>
    {
        public int CompareTo(Proposal other) => other.Priority.CompareTo(Priority);
    }

    public static Vector2 Regular(Vector2 eye, int sequence)
    {
        float across = (float)((sequence * 0.7548776662466927) % 1.0) * 2.0f - 1.0f;
        float along = (float)((sequence * 0.5698402909980532) % 1.0) * 2.0f - 1.0f;
        float reach = sequence % 2 == 0 ? CrestFrontTracker.SurveyRadiusM : CrestFrontTracker.SurveyRadiusM * InnerSurveyFraction;
        return eye + new Vector2(across, along) * reach;
    }

    public void Locate(Vector2 eye, float tide, float rise, float rms, float steepness, Func<Vector2, float, Vector3> surface)
    {
        var center = (eye / Spacing).Round() * Spacing;
        if (!_hasSoundings || center != _center) CacheSoundings(center);
        for (int z = 0; z < FieldSide; z++)
            for (int x = 0; x < FieldSide; x++)
            {
                var point = center - Vector2.One * Radius + new Vector2(x, z) * (2 * Radius / (FieldSide - 1));
                _wave[z * FieldSide + x] = surface(point, CrestFrontTracker.ProbeGridSpanM);
            }
        RankSectors(tide, rise, rms, steepness);
    }

    private void CacheSoundings(Vector2 center)
    {
        _center = center;
        for (int z = 0; z < LatticeSide; z++)
            for (int x = 0; x < LatticeSide; x++)
            {
                int i = z * LatticeSide + x;
                var p = center + (new Vector2(x + 0.5f, z + 0.5f) - Vector2.One * (LatticeSide * 0.5f)) * Spacing;
                _sites[i] = p;
                _soundings[i] = _voyageDepthAt is null
                    ? new(bed.ShoreProfile(p, 0).Depth, bed.OffshoreRiseAt(p, 1))
                    : new(_voyageDepthAt(p), 0f);
            }
        _hasSoundings = true;
    }

    private void RankSectors(float tide, float rise, float rms, float steepness)
    {
        Array.Fill(_ranked, new Proposal(default, float.NegativeInfinity));
        for (int z = 0; z < LatticeSide; z++)
            for (int x = 0; x < LatticeSide; x++)
            {
                int i = z * LatticeSide + x;
                var grid = new Vector2(x + 0.5f, z + 0.5f) * ((FieldSide - 1f) / LatticeSide);
                var wave = Estimate(grid);
                float depth = EstimatedDepth(x, z, wave, steepness) + tide;
                float priority = BreakingPotential(wave.Y, depth, rms);
                int sector = z / SitesPerSectorSide * SectorSide + x / SitesPerSectorSide;
                if (priority > _ranked[sector].Priority) _ranked[sector] = new(_sites[i], priority);
            }
        Array.Sort(_ranked);

        float EstimatedDepth(int x, int z, Vector3 wave, float orbital)
        {
            int sx = Mathf.Clamp(Mathf.RoundToInt(x + wave.X * orbital / Spacing), 0, LatticeSide - 1);
            int sz = Mathf.Clamp(Mathf.RoundToInt(z + wave.Z * orbital / Spacing), 0, LatticeSide - 1);
            int idx = sz * LatticeSide + sx;
            var bedSample = _soundings[idx];
            float localRise = _voyageRiseHeightAt != null
                ? (rise > 0f ? _voyageRiseHeightAt(_sites[idx]) : 0f)
                : rise * bedSample.Y;
            return bedSample.X + localRise;
        }
    }

    private Vector3 Estimate(Vector2 grid)
    {
        var cell = (Vector2I)grid.Floor();
        var uv = grid - (Vector2)cell;
        int i = cell.Y * FieldSide + cell.X;
        return _wave[i].Lerp(_wave[i + 1], uv.X).Lerp(_wave[i + FieldSide].Lerp(_wave[i + FieldSide + 1], uv.X), uv.Y);
    }

    private static float BreakingPotential(float height, float depth, float rms)
    {
        // The coarse field ranks sectors only. Every birth still requires the measured fine-scale slope and water column.
        if (height <= 0 || depth + height <= 0) return height + Mathf.Min(depth + height, 0);
        float wet = Mathf.Clamp((depth + height) / FiniteDepthWave.MinNavigableDepthM, 0, 1);
        float ratio = 2 * height / Mathf.Max(depth, FiniteDepthWave.MinNavigableDepthM);
        return wet * (height / Mathf.Max(rms, FiniteDepthWave.MinNavigableDepthM)
            + CoastalBathymetry.ShoalingWeight(depth) * Mathf.Min(ratio, 2));
    }

    public Vector2 Ranked(int index) => _ranked[index % SectorCount].Site;
}
