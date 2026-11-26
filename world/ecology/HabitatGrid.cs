using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Coast;

internal sealed class HabitatGrid
{
    // The shelter solver uses this same physical domain. One-metre texels retain individual column caps.
    internal const int Side = SwellBarrierMask.GridSide * 2;
    internal const float Span = SwellBarrierMask.HalfExtentMeters * 2;
    internal const float DistanceRange = 24;
    internal const float Abyss = -CoastalBathymetry.OffshoreDepthM;
    private readonly float[] _height = new float[Side * Side];
    private readonly float[] _sdf = new float[Side * Side];
    private readonly float[] _rock = new float[Side * Side];
    private readonly float[] _cliff = new float[Side * Side];
    public readonly CoastalBathymetry Bed;
    public readonly (float[] Barrier, float[] PitDepth) Ponds;

    public HabitatGrid(HabitatGeometry geometry, CoastSurveyDefinition survey, float meanTide)
    {
        Array.Fill(_height, Abyss);
        foreach (var (host, face) in geometry.Faces)
            if (host is HabitatHost.Rock or HabitatHost.Shore) Rasterize(face, host == HabitatHost.Rock);
        if (survey == null) Bed = BuildIslandSurvey(meanTide);
        else
        {
            Bed = new(survey);
            for (int i = 0; i < _sdf.Length; i++)
                _sdf[i] = Bed.Bounds.HasPoint(Point(i)) ? Bed.ShoreProfile(Point(i), 0).Distance : DistanceRange;
        }
        Ponds = CoastalFlood.Bake(Side, Side, _height);
        BakeCliffFeet();
    }

    internal static Vector2 Point(int i) => new(i % Side + 0.5f - Span / 2, i / Side + 0.5f - Span / 2);
    internal static int Index(Vector2 p)
    {
        var cell = (Vector2I)(p + Vector2.One * (Span / 2)).Floor();
        return Mathf.Clamp(cell.Y, 0, Side - 1) * Side + Mathf.Clamp(cell.X, 0, Side - 1);
    }
    internal float Height(Vector2 p) => _height[Index(p)];
    internal float Distance(Vector2 p) => _sdf[Index(p)];
    internal float Cliff(Vector2 p) => _cliff[Index(p)];
    internal float Cavity(Vector2 p)
    {
        float bowl = (Height(p + Vector2.Right) + Height(p + Vector2.Left) + Height(p + Vector2.Up) + Height(p + Vector2.Down)) / 4 - Height(p);
        return 0.5f + 0.5f * Mathf.Clamp(bowl, -1, 1);
    }

    private void Rasterize(DetailFace f, bool stone)
    {
        var a = SiteLayout.Horizontal(f.A);
        var b = SiteLayout.Horizontal(f.B);
        var c = SiteLayout.Horizontal(f.C);
        var ab = b - a;
        var ac = c - a;
        float area = ab.Cross(ac);
        if (Mathf.Abs(area) < 0.000001f) return;
        int lo = Index(a.Min(b).Min(c)), hi = Index(a.Max(b).Max(c));
        for (int z = lo / Side; z <= hi / Side; z++)
        for (int x = lo % Side; x <= hi % Side; x++)
        {
            int i = z * Side + x;
            var d = Point(i) - a;
            float u = d.Cross(ac) / area, v = ab.Cross(d) / area;
            if (u < 0 || v < 0 || u + v > 1) continue;
            float h = f.A.Y + u * (f.B.Y - f.A.Y) + v * (f.C.Y - f.A.Y);
            if (h < _height[i]) continue;
            _height[i] = h;
            _rock[i] = stone ? 1 : 0;
        }
    }

    private CoastalBathymetry BuildIslandSurvey(float meanTide)
    {
        var shoreline = Crossings(meanTide);
        using var soundings = Image.CreateEmpty(Side, Side, false, Image.Format.Rgbah);
        using var distance = Image.CreateEmpty(Side, Side, false, Image.Format.Rh);
        for (int i = 0; i < _height.Length; i++)
        {
            var p = Point(i);
            float nearest = DistanceRange * DistanceRange;
            foreach (var edge in shoreline) nearest = Mathf.Min(nearest, p.DistanceSquaredTo(edge));
            _sdf[i] = Mathf.Sqrt(nearest) * Mathf.Sign(meanTide - _height[i]);
            float depth = Mathf.Clamp(Mathf.InverseLerp(CoastalBathymetry.MinDepthM, -Abyss, -_height[i]), 0, 1);
            soundings.SetPixel(i % Side, i / Side, new(depth, _rock[i], 0, _height[i]));
            distance.SetPixel(i % Side, i / Side, new(_sdf[i], 0, 0));
        }
        return new(new CoastSurveyDefinition { Soundings = soundings, ShoreDistance = distance,
            Grid = new CoastSurveyGrid { Size = new(Side, Side), CellMeters = Span / Side } });
    }

    private List<Vector2> Crossings(float meanTide)
    {
        var shoreline = new List<Vector2>();
        for (int i = 0; i < _height.Length - Side; i++)
        {
            if (i % Side < Side - 1) Add(i, i + 1);
            Add(i, i + Side);
        }
        if (shoreline.Count == 0) throw new InvalidOperationException("Island has no measured waterline.");
        return shoreline;
        void Add(int a, int b)
        {
            if ((_height[a] > meanTide) != (_height[b] > meanTide))
                shoreline.Add(Point(a).Lerp(Point(b), (_height[a] - meanTide) / (_height[a] - _height[b])));
        }
    }

    private void BakeCliffFeet()
    {
        const float probeM = 4, cliffRiseM = 4;
        for (int i = 0; i < _height.Length; i++)
        {
            var p = Point(i);
            for (int j = 0; j < 8; j++)
            {
                var near = p + Vector2.FromAngle(j * Mathf.Tau / 8) * probeM;
                float rise = Height(near) - _height[i];
                _cliff[i] = Mathf.Max(_cliff[i], _rock[Index(near)] * Mathf.SmoothStep(0.65f, cliffRiseM, rise));
            }
        }
    }
}
