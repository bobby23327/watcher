#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal sealed class BuoyBakeWater
{
    internal const float LowTide = -1.2f; // 0.9 m semidiurnal amplitude with a one-third solar allowance.
    internal const float ChannelHalfWidth = 12f;
    internal const float LaunchWaterDepth = 1.2f;
    private const float RadialSampleStep = 1f;
    private readonly Shelf[] _shelves;
    private readonly (Vector2[] Points, Rect2 Bounds)[] _shore;
    internal Rect2 Bounds { get; }

    internal BuoyBakeWater(VoyageChart chart, CoastSurveyDefinition homeSurvey)
    {
        Bounds = chart.Bounds;
        _shore = chart.Shorelines.Select(points => (points, Enclose(points))).ToArray();
        _shelves = chart.Coasts.Select(coast => new Shelf(coast, coast.Id == chart.HomeBerth.Id ? homeSurvey : null))
            .OrderBy(shelf => shelf.CoastId, StringComparer.Ordinal).ToArray();
    }

    internal float MeanDepth(Vector2 point)
    {
        foreach (var shelf in _shelves)
        {
            float depth = shelf.Depth.Sample(point);
            if (!float.IsPositiveInfinity(depth)) return depth;
        }
        return CoastalBathymetry.OffshoreDepthM;
    }

    internal bool CanCarryLaunch(Vector2 start, Vector2 end) =>
        MinimumLowDepth(start, end, ChannelHalfWidth) >= LaunchWaterDepth;

    internal float MinimumLowDepth(Vector2 start, Vector2 end, float radius)
    {
        var window = new Rect2(start.Min(end), (end - start).Abs()).Grow(radius);
        if (!Bounds.Encloses(window) || TouchesShore(start, end, radius, window)) return float.NegativeInfinity;
        float depth = CoastalBathymetry.OffshoreDepthM;
        foreach (var shelf in _shelves)
        {
            if (!shelf.Depth.Bounds.Intersects(window, includeBorders: true)) continue;
            depth = Mathf.Min(depth, shelf.Minimum(start, end, radius, window));
        }
        return depth + LowTide;
    }

    private bool TouchesShore(Vector2 start, Vector2 end, float radius, Rect2 window)
    {
        foreach (var (points, bounds) in _shore)
        {
            if (!bounds.Intersects(window, includeBorders: true)) continue;
            if (Geometry2D.IsPointInPolygon(start, points) || Geometry2D.IsPointInPolygon(end, points)) return true;
            for (int i = 0; i < points.Length; i++)
                if (SegmentDistanceSquared(start, end, points[i], points[(i + 1) % points.Length]) <= radius * radius)
                    return true;
        }
        return false;
    }

    private static float SegmentDistanceSquared(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float cross = (b - a).Cross(d - c);
        if (cross != 0f)
        {
            float t = (c - a).Cross(d - c) / cross;
            float u = (c - a).Cross(b - a) / cross;
            if (t is >= 0f and <= 1f && u is >= 0f and <= 1f) return 0f;
        }
        return Mathf.Min(Mathf.Min(DistanceSquared(a, c, d), DistanceSquared(b, c, d)),
            Mathf.Min(DistanceSquared(c, a, b), DistanceSquared(d, a, b)));
    }

    internal static float DistanceSquared(Vector2 point, Vector2 start, Vector2 end)
    {
        var edge = end - start;
        float length = edge.LengthSquared();
        float weight = length == 0f ? 0f : Mathf.Clamp((point - start).Dot(edge) / length, 0f, 1f);
        return point.DistanceSquaredTo(start + weight * edge);
    }

    internal static Rect2 Enclose(IReadOnlyList<Vector2> points)
    {
        var bounds = new Rect2(points[0], Vector2.Zero);
        foreach (var point in points) bounds = bounds.Expand(point);
        return bounds;
    }

    internal void WriteSoundings(BinaryWriter writer)
    {
        foreach (var shelf in _shelves) shelf.WriteSoundings(writer);
    }

    private sealed class Shelf
    {
        private readonly CoastSurveyGrid _grid;
        private readonly float[] _ground;
        private readonly VoyageCoastDefinition _coast;
        internal VoyageCoastDepth Depth { get; }
        internal string CoastId => _coast.Id;

        internal Shelf(VoyageCoastDefinition coast, CoastSurveyDefinition homeSurvey)
        {
            _coast = coast;
            var data = homeSurvey == null ? coast : new VoyageCoastDefinition
            {
                Id = coast.Id, Center = coast.Center, SoundingsGrid = homeSurvey.Grid, Soundings = homeSurvey.Soundings
            };
            Depth = new VoyageCoastDepth(data);
            _grid = data.SoundingsGrid;
            if (_grid != null) _ground = ReadGround(data.Soundings, _grid.Size);
        }

        private static float[] ReadGround(Image soundings, Vector2I size)
        {
            const int AlphaOffset = 3 * sizeof(ushort);
            const int PixelBytes = 4 * sizeof(ushort);
            byte[] bytes = soundings.GetData();
            var ground = new float[checked(size.X * size.Y)];
            for (int i = 0; i < ground.Length; i++)
            {
                ground[i] = -(float)BitConverter.ToHalf(bytes, i * PixelBytes + AlphaOffset);
                if (!float.IsFinite(ground[i]))
                    throw new InvalidDataException($"Invalid ground elevation at sounding texel {i}.");
            }
            return ground;
        }

        internal float Minimum(Vector2 start, Vector2 end, float radius, Rect2 window) =>
            _grid == null ? RadialMinimum(start, end, radius, window) : SurveyMinimum(start, end, radius, window);

        private float SurveyMinimum(Vector2 start, Vector2 end, float radius, Rect2 window)
        {
            // Include every corner of the bilinear sounding cells touched by the swept disk.
            float reach = radius + Mathf.Sqrt(2f) * _grid.CellMeters;
            var search = Depth.Bounds.Intersection(window.Grow(reach - radius));
            Vector2 firstCenter = Depth.Bounds.Position + Vector2.One * (_grid.CellMeters * 0.5f);
            var first = ((search.Position - firstCenter) / _grid.CellMeters).Ceil().Max(Vector2.Zero);
            var last = ((search.End - firstCenter) / _grid.CellMeters).Floor().Min(_grid.Size - Vector2I.One);
            float minimum = CoastalBathymetry.OffshoreDepthM;
            for (int row = (int)first.Y; row <= (int)last.Y; row++)
            for (int column = (int)first.X; column <= (int)last.X; column++)
            {
                var point = firstCenter + new Vector2(column, row) * _grid.CellMeters;
                if (DistanceSquared(point, start, end) > reach * reach) continue;
                minimum = Mathf.Min(minimum, SurveyDepth(column, row, point));
            }
            return minimum;
        }

        private float RadialMinimum(Vector2 start, Vector2 end, float radius, Rect2 window)
        {
            float reach = radius + RadialSampleStep;
            var search = window.Grow(RadialSampleStep).Intersection(Depth.Bounds);
            float minimum = CoastalBathymetry.OffshoreDepthM;
            for (float z = search.Position.Y; z <= search.End.Y; z += RadialSampleStep)
            for (float x = search.Position.X; x <= search.End.X; x += RadialSampleStep)
            {
                var point = new Vector2(x, z);
                if (DistanceSquared(point, start, end) > reach * reach) continue;
                minimum = Mathf.Min(minimum, Depth.Sample(point));
            }
            return minimum;
        }

        private float SurveyDepth(int column, int row, Vector2 point) =>
            Mathf.Min(Depth.Sample(point), _ground[row * _grid.Size.X + column]);

        internal void WriteSoundings(BinaryWriter writer)
        {
            writer.Write(CoastId);
            writer.Write(_grid != null);
            if (_grid == null)
            {
                BuoyBakeOutput.WritePoints(writer, _coast.DepthProfile);
                return;
            }
            writer.Write(_grid.Size.X);
            writer.Write(_grid.Size.Y);
            writer.Write(_grid.CellMeters);
            var first = Depth.Bounds.Position + Vector2.One * (_grid.CellMeters * 0.5f);
            BuoyBakeOutput.WritePoint(writer, first);
            for (int z = 0; z < _grid.Size.Y; z++)
            for (int x = 0; x < _grid.Size.X; x++)
            {
                var point = first + new Vector2(x, z) * _grid.CellMeters;
                writer.Write(Depth.Sample(point));
                writer.Write(_ground[z * _grid.Size.X + x]);
            }
        }
    }
}
#endif
