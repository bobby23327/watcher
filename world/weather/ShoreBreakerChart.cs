using Godot;
using System;
using System.Collections.Generic;
using Cell = ShoreBreakerTrain.Cell;

// Neighbouring triangles contribute adjoining strips of the same crest at its current travel time.
internal sealed class ShoreBreakerChart
{
    private const float CrestOffsetCycles = 0.035f;
    private const float MaximumDrawDistanceM = 60f;
    private const float ViewFadeM = 12f;
    private const float SurveyMarginM = 2 * WaveParticlesField.CellMeters;
    private const float RunoutM = 1.4f;
    private const float FoamFootprintWidthM = 0.85f;
    private static readonly Vector2 BreakReachM = new(20f, 37f);
    private static readonly Vector2 SetStrengthRange = new(0.50f, 1.15f);
    private static readonly Vector2 TideGradeRange = new(0.12f, 0.6f);
    private static readonly Vector2 ActivePacketSupport = new(0.035f, 0.52f);
    private readonly record struct Vertex(Cell Cell, Vector2 Position, ShoreWaveSequence.Patch Patch, float Support);
    private readonly record struct Section(Vector2 Position, float Age, float Weight);
    private readonly List<Vertex> _vertices = new();
    private readonly List<Vector3I> _triangles = new();
    private readonly float[] _cycles;
    private readonly Section[] _sections;

    internal ShoreBreakerChart(List<Cell> cells, IReadOnlyDictionary<Vector2I, ShoreWaveSequence.Patch> patches)
    {
        const int size = WaveParticlesField.GridSize;
        var survey = new Cell?[size * size];
        foreach (var cell in cells) survey[cell.Index] = cell;
        var indices = new Dictionary<(int, Vector2I), int>();
        for (int z = 0; z < size - 1; z++)
        for (int x = 0; x < size - 1; x++)
        {
            int a = z * size + x;
            AddTriangle(a, a + 1, a + size, survey, indices, patches);
            AddTriangle(a + 1, a + size + 1, a + size, survey, indices, patches);
        }
        _cycles = new float[_vertices.Count];
        _sections = new Section[_vertices.Count];
    }

    private void AddTriangle(int a, int b, int c, Cell?[] survey, Dictionary<(int, Vector2I), int> indices,
        IReadOnlyDictionary<Vector2I, ShoreWaveSequence.Patch> patches)
    {
        if (survey[a] is not Cell ca || survey[b] is not Cell cb || survey[c] is not Cell cc) return;
        if (Mathf.Max(ca.Exposure, Mathf.Max(cb.Exposure, cc.Exposure)) <= 0) return;
        Span<Vector2I> sites = stackalloc Vector2I[12];
        int count = 0;
        CollectSites(ca, sites, ref count);
        CollectSites(cb, sites, ref count);
        CollectSites(cc, sites, ref count);
        foreach (var site in sites[..count])
        {
            var patch = patches[site];
            _triangles.Add(new(VertexIndex(ca, patch, indices), VertexIndex(cb, patch, indices), VertexIndex(cc, patch, indices)));
        }
    }

    private static void CollectSites(in Cell cell, Span<Vector2I> sites, ref int count)
    {
        for (int i = 0; i < 4; i++)
        {
            var site = cell.Support.Site(i);
            if (cell.Exposure * cell.Support.Weight(site) <= 0.008f || sites[..count].Contains(site)) continue;
            sites[count++] = site;
        }
    }

    private int VertexIndex(in Cell cell, ShoreWaveSequence.Patch patch, Dictionary<(int, Vector2I), int> indices)
    {
        var key = (cell.Index, patch.Site);
        if (indices.TryGetValue(key, out int found)) return found;
        int index = _vertices.Count;
        const int size = WaveParticlesField.GridSize;
        _vertices.Add(new(cell, WaveParticlesField.CellCenter(cell.Index % size, cell.Index / size), patch, cell.Support.Weight(patch.Site)));
        indices.Add(key, index);
        return index;
    }

    internal int Draw(MultiMesh mesh, CrestFrontField foam, Vector2 eye, double seconds, float tide, float forcing, Vector2 heading)
    {
        if (mesh.InstanceCount != _triangles.Count) mesh.InstanceCount = _triangles.Count;
        if (forcing <= 0) return 0;
        for (int i = 0; i < _vertices.Count; i++) UpdateSection(i, eye, seconds, tide, forcing, heading);
        int count = 0;
        foreach (var tri in _triangles)
        {
            if (_sections[tri.X].Weight + _sections[tri.Y].Weight + _sections[tri.Z].Weight <= 0) continue;
            if (Contour(tri, out var a, out var b) && Emit(mesh, foam, count, a, b)) count++;
        }
        return count;
    }

    private void UpdateSection(int i, Vector2 eye, double seconds, float tide, float forcing, Vector2 heading)
    {
        var (cell, point, patch, support) = _vertices[i];
        float distance2 = point.DistanceSquaredTo(eye);
        const float surveyRadius = MaximumDrawDistanceM + SurveyMarginM;
        if (distance2 > surveyRadius * surveyRadius)
        {
            _sections[i] = default;
            return;
        }
        var wave = ShoreBreakerTrain.Phase(cell, patch, seconds);
        _cycles[i] = wave.Cycles + CrestOffsetCycles;
        float depth = cell.RestDepth + tide;
        float set = wave.Gain;
        forcing *= ShoreBreakerTrain.IncidentGain(cell, heading);
        float reach = Mathf.Lerp(BreakReachM.X, BreakReachM.Y, Mathf.SmoothStep(SetStrengthRange.X, SetStrengthRange.Y, set * forcing));
        float run = cell.Distance + tide / Mathf.Clamp(cell.Grade, TideGradeRange.X, TideGradeRange.Y);
        float age = Mathf.Clamp(1f - (run + RunoutM) / reach, 0f, 1f);
        age += (4 * age * (1 - age)) * wave.PeelingOffset;
        float weight = cell.Exposure * Mathf.SmoothStep(-0.10f, 0.48f, depth) * (1 - Mathf.SmoothStep(3.6f, 6f, depth));
        weight *= 1 - Mathf.SmoothStep(MaximumDrawDistanceM - ViewFadeM, MaximumDrawDistanceM, Mathf.Sqrt(distance2));
        // Overlap is an energy weight on the carrier. An active water tongue keeps a readable nose within its footprint.
        float tongue = Mathf.SmoothStep(ActivePacketSupport.X, ActivePacketSupport.Y, support) *
            Mathf.SmoothStep(0.06f, 0.60f, wave.Breaking);
        float overturn = Mathf.SmoothStep(0.18f, 0.71f, set) * Mathf.Lerp(0.84f, 1.38f, Mathf.Min(set, 1));
        _sections[i] = new(point, Mathf.Clamp(age, 0, 1), cell.Growth * weight * tongue * overturn * Mathf.Min(forcing, 1.6f));
    }

    private bool Contour(Vector3I tri, out Section a, out Section b)
    {
        a = b = default;
        int low = tri.X, middle = tri.Y, high = tri.Z;
        if (_cycles[low] > _cycles[middle]) (low, middle) = (middle, low);
        if (_cycles[middle] > _cycles[high]) (middle, high) = (high, middle);
        if (_cycles[low] > _cycles[middle]) (low, middle) = (middle, low);
        float crest = Mathf.Floor(_cycles[low]) + 1;
        if (crest > _cycles[high]) return false;
        a = Crossing(low, high, crest);
        b = crest <= _cycles[middle] ? Crossing(low, middle, crest) : Crossing(middle, high, crest);
        return true;
    }

    private Section Crossing(int low, int high, float crest)
    {
        float t = (crest - _cycles[low]) / (_cycles[high] - _cycles[low]);
        var a = _sections[low];
        var b = _sections[high];
        return new(a.Position.Lerp(b.Position, t), Mathf.Lerp(a.Age, b.Age, t), Mathf.Lerp(a.Weight, b.Weight, t));
    }

    private static bool Emit(MultiMesh mesh, CrestFrontField foam, int index, Section a, Section b)
    {
        Vector2 half = (b.Position - a.Position) * 0.5f;
        if (half.LengthSquared() < 0.000001f || Mathf.Max(a.Weight, b.Weight) < 0.01f) return false;
        Vector2 center = (a.Position + b.Position) * 0.5f;
        Vector2 across = new Vector2(-half.Y, half.X).Normalized();
        var basis = new Basis(new Vector3(half.X, 0, half.Y), Vector3.Up, new Vector3(across.X, 0, across.Y));
        mesh.SetInstanceTransform(index, new(basis, new(center.X, 0, center.Y)));
        mesh.SetInstanceCustomData(index, new(a.Weight, b.Weight, a.Age, b.Age));
        float age = (a.Age + b.Age) * 0.5f;
        float impact = Mathf.SmoothStep(0.48f, 0.68f, age) * (1 - Mathf.SmoothStep(0.74f, 0.96f, age));
        if (impact > 0) foam.Stamp(new(center, across, half.Length(), FoamFootprintWidthM,
            Mathf.Min(1f, impact * (a.Weight + b.Weight) * 0.5f), 0, 0, 1));
        return true;
    }
}
