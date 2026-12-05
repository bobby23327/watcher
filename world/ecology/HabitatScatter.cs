using Godot;
using System;
using System.Collections.Generic;

internal sealed class HabitatScatter(HabitatBakePlan plan, HabitatGrid grid, HabitatClimate climate)
{
    private const float RockSamplesPerM2 = 0.64f, BeachSamplesPerM2 = 1.6f, ContactSamplesPerM2 = 8;
    private readonly Vector2 _swell = FftSeaSpectrum.OffshoreSwellHeading(plan.PrevailingWind, 0);
    private readonly Random _random = new(plan.Seed);
    private readonly HabitatBatches _batches = new();
    private readonly HabitatExposure _exposure = new();
    private readonly List<(Vector3 Normal, Vector3 Point)> _poolSites = [], _strandSites = [];

    public HabitatMotion Build(HabitatGeometry geometry)
    {
        foreach (var (host, face) in geometry.Faces)
            if (host is HabitatHost.Rock or HabitatHost.Shore)
                _exposure.Add(face);
        foreach (var (host, face) in geometry.Faces)
        {
            if (face.Normal.Y < -0.5f || Mathf.Max(face.A.Y, Mathf.Max(face.B.Y, face.C.Y)) < -3) continue;
            float density = host switch { HabitatHost.Shore => BeachSamplesPerM2,
                HabitatHost.Contact or HabitatHost.Walkway => ContactSamplesPerM2, _ => RockSamplesPerM2 };
            int draws = Mathf.FloorToInt(face.Area * density + _random.NextSingle());
            for (int i = 0; i < draws; i++) Sow(host, face, face.Sample(_random));
        }
        SamplePoolFloors();
        DressDeposits();
        return _batches.Build();
    }

    private void Sow(HabitatHost host, DetailFace face, Vector3 p)
    {
        var xz = SiteLayout.Horizontal(p);
        if (p.Y < plan.MeanTideMeters - 2.5f) return;
        var physical = climate.Surface(xz);
        var soil = climate.Deposits(xz);
        float above = p.Y - Datum(xz);
        float reach = (physical.B - 0.5f) * 2 * HabitatGrid.DistanceRange;
        if (host is HabitatHost.Contact or HabitatHost.Walkway)
            Seam(face.Normal, p, soil.B, physical.G);
        else if (host == HabitatHost.Concrete || (host == HabitatHost.Rock && face.Normal.Y < 0.72f))
        {
            Wall(face, p, physical, above, host == HabitatHost.Concrete || Mathf.Abs(reach) < 12);
            if (host == HabitatHost.Concrete) ConcreteContact(face.Normal, p, above, physical.G);
        }
        else if (face.Normal.Y > 0.5f && p.Y >= grid.Height(xz) - 0.48f)
            Ground(face.Normal, p, above, physical, soil, reach);
    }

    private void Wall(DetailFace face, Vector3 p, Color field, float height, bool tidal)
    {
        if (!tidal) return;
        float energy = Exposure(field.R, face.Normal);
        float zone = height + plan.TideAmplitudeMeters;
        float patch = Colony(p);
        if (zone >= 0.27f && zone < 1.85f + energy * 0.45f && energy * patch > 0.23f)
        {
            for (int j = 0; j < 8; j++)
            {
                var delta = face.Sample(_random) - p;
                var anchor = p + delta.LimitLength(Range(0, 0.14f));
                float shellZone = anchor.Y - Datum(SiteLayout.Horizontal(anchor)) + plan.TideAmplitudeMeters;
                if (shellZone < 0.27f || shellZone >= 1.85f + energy * 0.45f) continue;
                bool mussel = _random.NextSingle() < 0.29f;
                Place(mussel ? HabitatSpecies.Mussel : HabitatSpecies.Barnacle, anchor, face.Normal, Range(0.025f, 0.067f));
            }
        }
        if (zone < 0.62f && zone > -1.2f && _random.NextSingle() < 0.32f * (0.35f + patch))
            Place(HabitatSpecies.Kelp, p, face.Normal, Range(0.28f, 0.72f));
    }

    private float Exposure(float transmission, Vector3 normal) =>
        transmission * (0.42f + 0.58f * Mathf.Clamp(-SiteLayout.Horizontal(normal).Dot(_swell), 0, 1));

    internal static float Colony(Vector3 p) => 0.5f + 0.5f * Mathf.Sin(p.X * 2.3f + p.Z * 1.7f +
        1.35f * Mathf.Sin(p.Z * 3.1f - p.Y * 2.2f) + p.Y * 3.4f);

    private void Ground(Vector3 n, Vector3 p, float height, Color field, Color soil, float shore)
    {
        if (soil.G > 0.05f && height < plan.TideAmplitudeMeters + 0.5f)
            return;
        float highWater = plan.TideAmplitudeMeters + 0.38f * field.R;
        if (Mathf.Abs(shore) < 18 && Mathf.Abs(height - highWater) < 0.16f && _random.NextSingle() < 0.42f)
            _strandSites.Add((n, p));
        if (soil.B <= 0.12f && soil.R > 0.05f && height < 2.6f && _random.NextSingle() < 0.31f * soil.R)
            Place(soil.R > 0.66f ? HabitatSpecies.Boulder : HabitatSpecies.Pebble, p, n, Range(0.045f, 0.08f + 0.44f * soil.R));
        if (height < 3.5f || n.Y < 0.72f || Mathf.Abs(shore) > 22 || soil.B > 0.12f) return;
        if (plan.WindObstacles != null && climate.ObstacleAbove(p) > 1.4f) return;
        if (_random.NextSingle() < Mathf.Lerp(0.55f, 0.075f, field.G)) Plant(n, p, field.G);
    }

    private void SamplePoolFloors()
    {
        var survey = climate.GroundGrid;
        var sites = new List<(Vector3 Normal, Vector3 Point)>();
        float Floor(int x, int y) => plan.Survey?.TidalTerrain.GetPixel(x, y).R ??
            grid.Height(survey.Bounds.Position + new Vector2(x + 0.5f, y + 0.5f) * survey.CellMeters);
        for (int y = 1; y < survey.Size.Y - 1; y++)
        for (int x = 1; x < survey.Size.X - 1; x++)
        {
            if (climate.Ground.GetPixel(x, y).G < 0.075f) continue;
            var xz = survey.Bounds.Position + new Vector2(x + 0.5f, y + 0.5f) * survey.CellMeters;
            float bed = Floor(x, y);
            if (bed > plan.MeanTideMeters + plan.TideAmplitudeMeters || bed < plan.MeanTideMeters - 2.5f) continue;
            var n = new Vector3(Floor(x - 1, y) - Floor(x + 1, y), 2 * survey.CellMeters, Floor(x, y - 1) - Floor(x, y + 1)).Normalized();
            if (n.Y > 0.68f) sites.Add((n, new(xz.X, bed, xz.Y)));
        }
        var shuffled = sites.ToArray();
        _random.Shuffle(shuffled);
        int budget = Math.Min(sites.Count, Math.Max(4, Mathf.CeilToInt(sites.Count * survey.CellMeters * survey.CellMeters * 1.8f)));
        foreach (var site in shuffled)
        {
            if (_poolSites.Count >= budget) break;
            if (!_poolSites.Exists(p => p.Point.DistanceSquaredTo(site.Point) < 0.28f * 0.28f)) _poolSites.Add(site);
        }
    }

    private void DressDeposits()
    {
        // Small coves still receive a representative assemblage. Shuffle sites before allocating the rare species.
        var pools = _poolSites.ToArray();
        _random.Shuffle(pools);
        for (int i = 0; i < pools.Length; i++)
        {
            var kind = (i % 14) switch { 0 or 5 or 8 => HabitatSpecies.Shell, 1 => HabitatSpecies.Starfish,
                3 => HabitatSpecies.Urchin, _ => HabitatSpecies.Pebble };
            Place(kind, pools[i].Point, pools[i].Normal, Range(0.035f, 0.11f));
        }
        var strand = _strandSites.ToArray();
        _random.Shuffle(strand);
        for (int i = 0; i < strand.Length; i++)
        {
            var kind = (i % 32) switch { 1 or 8 or 15 or 26 => HabitatSpecies.Driftwood, 3 or 21 => HabitatSpecies.Rope,
                7 => HabitatSpecies.Float, _ => HabitatSpecies.Wrack };
            Place(kind, strand[i].Point, strand[i].Normal, Range(0.085f, kind == HabitatSpecies.Driftwood ? 0.65f : 0.26f));
        }
    }

    private void ConcreteContact(Vector3 n, Vector3 p, float freeboard, float wind)
    {
        const float searchRadiusM = 0.24f, contactToleranceM = 0.18f;
        if (freeboard < plan.TideAmplitudeMeters || Mathf.Abs(n.Y) > 0.55f) return;
        var xz = SiteLayout.Horizontal(p) + SiteLayout.Horizontal(n).Normalized() * searchRadiusM;
        float bed = grid.Height(xz);
        if (Mathf.Abs(bed - p.Y) > contactToleranceM) return;
        var groundNormal = new Vector3(grid.Height(xz + Vector2.Left) - grid.Height(xz + Vector2.Right),
            2, grid.Height(xz + Vector2.Up) - grid.Height(xz + Vector2.Down)).Normalized();
        Seam(groundNormal, new(xz.X, bed, xz.Y), climate.Deposits(xz).B, wind);
    }

    private void Seam(Vector3 n, Vector3 p, float path, float wind)
    {
        if (n.Y < 0.65f || path > 0.19f) return;
        float floor = grid.Height(SiteLayout.Horizontal(p));
        if (Mathf.Abs(floor - p.Y) > 0.45f || _random.NextSingle() > 0.22f) return;
        float draw = _random.NextSingle();
        if (draw < 0.32f) Place(HabitatSpecies.Grass, p, n, Range(0.06f, 0.19f), wind);
        else Place(draw < 0.68f ? HabitatSpecies.Sand : HabitatSpecies.Pebble, p, n, Range(0.035f, 0.13f));
    }

    private void Plant(Vector3 n, Vector3 p, float wind)
    {
        float r = _random.NextSingle();
        var kind = r < 0.62f ? HabitatSpecies.Grass : r < 0.87f ? HabitatSpecies.Heather : HabitatSpecies.Shrub;
        Place(kind, p, n, Range(0.32f, 0.90f) * Mathf.Lerp(1, 0.52f, wind), wind);
    }

    private float Datum(Vector2 p) => plan.MeanTideMeters + grid.Bed.OffshoreRiseAt(p, plan.OffshoreRiseMeters);

    private float Range(float min, float max) => Mathf.Lerp(min, max, _random.NextSingle());

    private void Place(HabitatSpecies kind, Vector3 p, Vector3 normal, float size, float exposure = 0)
    {
        Vector3 reference = Mathf.Abs(normal.Y) < 0.95f ? Vector3.Down : Vector3.Back;
        var x = normal.Cross(reference).Normalized();
        if (kind != HabitatSpecies.Kelp) x = x.Rotated(normal, Range(0, Mathf.Tau));
        var basis = new Basis(x, normal, x.Cross(normal)).Scaled(Vector3.One * size);
        if (kind is (HabitatSpecies.Barnacle or HabitatSpecies.Mussel or HabitatSpecies.Kelp) &&
            !_exposure.IsExposed(p, normal)) return;
        var data = new Color(exposure, p.Y, grid.Bed.OffshoreRiseAt(SiteLayout.Horizontal(p), 1), size);
        _batches.Place(kind, new(basis, p), data);
    }
}
