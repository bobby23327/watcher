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
    // A contour may cross a diagonal beyond the fade radius and still needs its neighbouring phase samples.
    private const float SurveyMarginM = 3 * WaveParticlesField.CellMeters;
    private const float MinimumPhaseGradientSquared = 1e-8f;
    private const float RunoutM = 1.4f;
    private const float FoamFootprintWidthM = 0.85f;
    private const float SpentBoreDepthM = 0.42f;
    private static readonly Vector2 BreakReachM = new(20f, 37f);
    private static readonly Vector2 BreakingDepthM = new(3.1f, 5.2f);
    private static readonly Vector2 SetStrengthRange = new(0.50f, 1.15f);
    private static readonly Vector2 TideGradeRange = new(0.12f, 0.6f);
    private static readonly Vector2 ActivePacketSupport = new(0.035f, 0.52f);
    private static readonly Vector2 SpillFormationAge = new(0.18f, 0.46f);
    private static readonly Vector2 SpillDissipationAge = new(0.79f, 0.99f);
    private const int GridSide = WaveParticlesField.GridSize;
    private const float SurveyRadiusM = MaximumDrawDistanceM + SurveyMarginM;
    private readonly record struct Vertex(SurveyPoint Point, ShoreWaveSequence.Patch Patch, float TongueSupport);
    private readonly record struct GridStart(int Vertex, int Triangle);
    private readonly record struct Section(Vector2 Position, float Age, float Weight, Vector2 Travel = default,
        ShoreCrestEnds.Crossing Edge = default);
    private readonly ShoreCrestEnds _ends = new();
    private readonly record struct PhaseStencil(Vector2I AcrossX, Vector2I AcrossZ, Vector2 InverseSpan);
    private readonly GridStart[] _gridStarts = new GridStart[GridSide * GridSide + 1];
    private ulong _drawNumber;
    private readonly List<Vertex> _vertices = new();
    private readonly List<Vector3I> _triangles = new();
    [Flags]
    private enum SampleState : byte { Empty = 0, MayBreak = 1, HasPhase = 2, HasSection = 4 }
    private readonly SampleState[] _states;
    private readonly ShoreWaveSequence.Sample[] _waves;
    private readonly float[] _cycles;
    private readonly Section[] _sections;
    private readonly PhaseStencil[] _stencils;

    internal ShoreBreakerChart(List<Cell> cells, IReadOnlyDictionary<Vector2I, ShoreWaveSequence.Patch> patches)
    {
        var survey = new SurveyPoint[GridSide * GridSide];
        foreach (var cell in cells) survey[cell.Index] = new(cell);
        var indices = new Dictionary<(int, Vector2I), int>();
        BuildTopology(survey, indices, patches);
        _states = new SampleState[_vertices.Count];
        _waves = new ShoreWaveSequence.Sample[_vertices.Count];
        _cycles = new float[_vertices.Count];
        _sections = new Section[_vertices.Count];
        _stencils = new PhaseStencil[_vertices.Count];
        for (int i = 0; i < _vertices.Count; i++)
            _stencils[i] = PhaseNeighbors(i, indices);
    }

    private void BuildTopology(SurveyPoint[] survey, Dictionary<(int, Vector2I), int> indices,
        IReadOnlyDictionary<Vector2I, ShoreWaveSequence.Patch> patches)
    {
        for (int z = 0; z < GridSide; z++)
        for (int x = 0; x < GridSide; x++)
        {
            int a = z * GridSide + x;
            _gridStarts[a] = new(_vertices.Count, _triangles.Count);
            if (x == GridSide - 1 || z == GridSide - 1) continue;
            AddTriangle(a, a + 1, a + GridSide, survey, indices, patches);
            AddTriangle(a + 1, a + GridSide + 1, a + GridSide, survey, indices, patches);
        }
        _gridStarts[^1] = new(_vertices.Count, _triangles.Count);
    }

    private PhaseStencil PhaseNeighbors(int i, Dictionary<(int, Vector2I), int> indices)
    {
        var vertex = _vertices[i];
        int size = WaveParticlesField.GridSize, cell = vertex.Point.Cell.Index;
        int Sample(int offset) => indices.GetValueOrDefault((cell + offset, vertex.Patch.Site), i);
        var x = new Vector2I(cell % size > 0 ? Sample(-1) : i, cell % size < size - 1 ? Sample(1) : i);
        var z = new Vector2I(Sample(-size), Sample(size));
        static float InverseSpan(Vector2I pair, int center) => pair.X == center || pair.Y == center ? 1f : 0.5f;
        return new(x, z, new(InverseSpan(x, i), InverseSpan(z, i)));
    }

    private void AddTriangle(int a, int b, int c, SurveyPoint[] survey, Dictionary<(int, Vector2I), int> indices,
        IReadOnlyDictionary<Vector2I, ShoreWaveSequence.Patch> patches)
    {
        var ca = survey[a];
        var cb = survey[b];
        var cc = survey[c];
        if (ca == null || cb == null || cc == null) return;
        if (Mathf.Max(ca.Cell.Exposure, Mathf.Max(cb.Cell.Exposure, cc.Cell.Exposure)) <= 0) return;
        Span<Vector2I> sites = stackalloc Vector2I[12];
        int count = 0;
        CollectSites(ca.Cell, sites, ref count);
        CollectSites(cb.Cell, sites, ref count);
        CollectSites(cc.Cell, sites, ref count);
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

    private int VertexIndex(SurveyPoint point, ShoreWaveSequence.Patch patch, Dictionary<(int, Vector2I), int> indices)
    {
        var key = (point.Cell.Index, patch.Site);
        if (indices.TryGetValue(key, out int found)) return found;
        int index = _vertices.Count;
        float support = Mathf.SmoothStep(ActivePacketSupport.X, ActivePacketSupport.Y, point.Cell.Support.Weight(patch.Site));
        _vertices.Add(new(point, patch, support));
        indices.Add(key, index);
        return index;
    }

    internal int Draw(MultiMesh mesh, CrestFrontField foam, Vector2 eye, double seconds, float tide, float forcing, Vector2 heading)
    {
        if (mesh.InstanceCount != _triangles.Count) mesh.InstanceCount = _triangles.Count;
        if (forcing <= 0) return 0;
        _drawNumber++;
        // A vertex is indexed by the quad that first introduced it, up to one cell away on each axis.
        var survey = GridBounds(eye, SurveyRadiusM + WaveParticlesField.CellMeters);
        for (int z = survey.Position.Y; z < survey.End.Y; z++)
        {
            int row = z * GridSide;
            for (int i = _gridStarts[row + survey.Position.X].Vertex; i < _gridStarts[row + survey.End.X].Vertex; i++)
                PrepareVertex(i, eye, seconds, tide, forcing, heading);
        }
        return DrawContours(mesh, foam, GridBounds(eye, MaximumDrawDistanceM + WaveParticlesField.CellMeters));
    }

    private static Rect2I GridBounds(Vector2 eye, float radius)
    {
        var firstCenter = WaveParticlesField.CellCenter(0, 0);
        var low = (eye - Vector2.One * radius - firstCenter) / WaveParticlesField.CellMeters;
        var high = (eye + Vector2.One * radius - firstCenter) / WaveParticlesField.CellMeters;
        var extent = Vector2.One * GridSide;
        var start = (Vector2I)low.Floor().Clamp(Vector2.Zero, extent);
        var end = (Vector2I)(high.Ceil() + Vector2.One).Clamp(Vector2.Zero, extent);
        return new(start, end - start);
    }

    private int DrawContours(MultiMesh mesh, CrestFrontField foam, Rect2I bounds)
    {
        _ends.Begin();
        int count = 0;
        for (int z = bounds.Position.Y; z < bounds.End.Y; z++)
        {
            int row = z * GridSide;
            for (int i = _gridStarts[row + bounds.Position.X].Triangle; i < _gridStarts[row + bounds.End.X].Triangle; i++)
            {
                var tri = _triangles[i];
                if (((_states[tri.X] | _states[tri.Y] | _states[tri.Z]) & SampleState.MayBreak) == 0) continue;
                if (Contour(tri, out var a, out var b) && Emit(mesh, foam, count, a, b)) count++;
            }
        }
        _ends.Publish(mesh);
        return count;
    }

    private void PrepareVertex(int index, Vector2 eye, double seconds, float tide, float forcing, Vector2 heading)
    {
        var vertex = _vertices[index];
        var point = vertex.Point;
        point.Prepare(_drawNumber, eye, seconds, tide, forcing, heading);
        _states[index] = point.InSurvey && point.Weight > 0 && vertex.TongueSupport > 0
            ? SampleState.MayBreak : SampleState.Empty;
    }

    // A contributing vertex is inside 60 m. Its triangle and the gradient stencil fit in the larger survey disc.
    private void SamplePhase(int index)
    {
        if ((_states[index] & SampleState.HasPhase) != 0) return;
        var (point, patch, _) = _vertices[index];
        var wave = ShoreBreakerTrain.Phase(point.Cell, patch, point.GroupAngle, point.TravelSeconds);
        _waves[index] = wave;
        _cycles[index] = wave.Cycles + CrestOffsetCycles;
        _states[index] |= SampleState.HasPhase;
    }

    private void SampleSection(int index)
    {
        if ((_states[index] & SampleState.HasSection) != 0) return;
        var (point, _, support) = _vertices[index];
        var wave = _waves[index];
        float age = BreakerAge(point, wave.Gain * point.Forcing, wave.PeelingOffset);
        float tongue = support * Mathf.SmoothStep(0.06f, 0.60f, wave.Breaking);
        float overturn = Mathf.SmoothStep(0.18f, 0.71f, wave.Gain) * Mathf.Lerp(0.84f, 1.38f, Mathf.Min(wave.Gain, 1));
        _sections[index] = new(point.Position, age, point.Weight * tongue * overturn * Mathf.Min(point.Forcing, 1.6f));
        _states[index] |= SampleState.HasSection;
    }

    private sealed class SurveyPoint(Cell cell)
    {
        internal readonly Cell Cell = cell;
        internal readonly Vector2 Position = WaveParticlesField.CellCenter(cell.Index % GridSide, cell.Index / GridSide);
        private ulong _drawNumber;
        internal bool InSurvey;
        internal float GroupAngle, Weight, Forcing, Run, Depth;
        internal double TravelSeconds;

        internal void Prepare(ulong drawNumber, Vector2 eye, double seconds, float tide, float forcing, Vector2 heading)
        {
            if (_drawNumber == drawNumber) return;
            _drawNumber = drawNumber;
            float distance2 = Position.DistanceSquaredTo(eye);
            InSurvey = distance2 <= SurveyRadiusM * SurveyRadiusM;
            if (!InSurvey) return;
            GroupAngle = ShoreBreakerTrain.GroupAngle(Cell, seconds);
            TravelSeconds = seconds + Cell.TravelS;
            Forcing = forcing * ShoreBreakerTrain.IncidentGain(Cell, heading);
            Depth = Cell.RestDepth + tide;
            Run = Cell.Distance + tide / Mathf.Clamp(Cell.Grade, TideGradeRange.X, TideGradeRange.Y);
            float weight = Cell.Exposure * Mathf.SmoothStep(-0.10f, 0.48f, Depth) * (1 - Mathf.SmoothStep(3.6f, 6f, Depth));
            weight *= 1 - Mathf.SmoothStep(MaximumDrawDistanceM - ViewFadeM, MaximumDrawDistanceM, Mathf.Sqrt(distance2));
            Weight = Cell.Growth * weight;
        }
    }

    private static float BreakerAge(SurveyPoint point, float incident, float peel)
    {
        float set = Mathf.SmoothStep(SetStrengthRange.X, SetStrengthRange.Y, incident);
        float reach = Mathf.Lerp(BreakReachM.X, BreakReachM.Y, set);
        float waterAtOnset = Mathf.Lerp(BreakingDepthM.X, BreakingDepthM.Y, set);
        // On a steep beach the horizontal run can end while the crest still has enough water to pitch forward.
        float submergedRun = (point.Depth + SpentBoreDepthM) / (waterAtOnset + SpentBoreDepthM);
        float age = Mathf.Clamp(1f - Mathf.Max((point.Run + RunoutM) / reach, submergedRun), 0f, 1f);
        return Mathf.Clamp(age + 4 * age * (1 - age) * peel, 0f, 1f);
    }

    private bool Contour(Vector3I tri, out Section a, out Section b)
    {
        a = b = default;
        SamplePhase(tri.X);
        SamplePhase(tri.Y);
        SamplePhase(tri.Z);
        int low = tri.X, middle = tri.Y, high = tri.Z;
        if (_cycles[low] > _cycles[middle]) (low, middle) = (middle, low);
        if (_cycles[middle] > _cycles[high]) (middle, high) = (high, middle);
        if (_cycles[low] > _cycles[middle]) (low, middle) = (middle, low);
        int crest = Mathf.FloorToInt(_cycles[low]) + 1;
        if (crest > _cycles[high]) return false;
        SampleSection(low);
        SampleSection(middle);
        SampleSection(high);
        if (_sections[tri.X].Weight + _sections[tri.Y].Weight + _sections[tri.Z].Weight <= 0) return false;
        a = Crossing(low, high, crest);
        b = crest <= _cycles[middle] ? Crossing(low, middle, crest) : Crossing(middle, high, crest);
        return true;
    }

    private Section Crossing(int low, int high, int crest)
    {
        float t = (crest - _cycles[low]) / (_cycles[high] - _cycles[low]);
        var a = _sections[low];
        var b = _sections[high];
        // Equal-phase lines travel against the phase gradient. Adjoining faces share this edge and its heading.
        Vector2 travel = -PhaseGradient(low).Lerp(PhaseGradient(high), t);
        if (travel.LengthSquared() < MinimumPhaseGradientSquared)
            travel = -_vertices[low].Point.Cell.Seaward.Lerp(_vertices[high].Point.Cell.Seaward, t);
        var edge = new ShoreCrestEnds.Crossing(Math.Min(low, high), Math.Max(low, high), crest);
        return new(a.Position.Lerp(b.Position, t), Mathf.Lerp(a.Age, b.Age, t), Mathf.Lerp(a.Weight, b.Weight, t), travel.Normalized(), edge);
    }

    private Vector2 PhaseGradient(int index)
    {
        var (x, z, scale) = _stencils[index];
        SamplePhase(x.X);
        SamplePhase(x.Y);
        SamplePhase(z.X);
        SamplePhase(z.Y);
        return new Vector2(_cycles[x.Y] - _cycles[x.X], _cycles[z.Y] - _cycles[z.X]) * scale;
    }

    private bool Emit(MultiMesh mesh, CrestFrontField foam, int index, Section a, Section b)
    {
        Vector2 half = (b.Position - a.Position) * 0.5f;
        if (half.LengthSquared() < 0.000001f || Mathf.Max(a.Weight, b.Weight) < 0.01f) return false;
        Vector2 center = (a.Position + b.Position) * 0.5f;
        Vector2 across = new Vector2(-half.Y, half.X).Normalized();
        var basis = new Basis(new Vector3(half.X, 0, half.Y), Vector3.Up, new Vector3(across.X, 0, across.Y));
        _ends.Add(new(basis, new(center.X, 0, center.Y)), a.Edge, b.Edge);
        mesh.SetInstanceCustomData(index, new(a.Weight, b.Weight, a.Age, b.Age));
        // MultiMesh colours carry both unit headings in [0,1] alongside the four age and energy channels.
        mesh.SetInstanceColor(index, new(0.5f + 0.5f * a.Travel.X, 0.5f + 0.5f * a.Travel.Y,
            0.5f + 0.5f * b.Travel.X, 0.5f + 0.5f * b.Travel.Y));
        float age = (a.Age + b.Age) * 0.5f;
        float impact = Mathf.SmoothStep(0.48f, 0.68f, age) * (1 - Mathf.SmoothStep(0.74f, 0.96f, age));
        float breaking = Mathf.SmoothStep(SpillFormationAge.X, SpillFormationAge.Y, age)
            * (1 - Mathf.SmoothStep(SpillDissipationAge.X, SpillDissipationAge.Y, age));
        float energy = (a.Weight + b.Weight) * 0.5f;
        if (breaking > 0 || impact > 0)
            foam.Stamp(new(center, across, half.Length(), FoamFootprintWidthM, Mathf.Min(1f, energy * impact), 0, 0, 1),
                Mathf.Min(1f, energy * breaking));
        return true;
    }
}
