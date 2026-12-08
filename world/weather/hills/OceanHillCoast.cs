using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

internal sealed class OceanHillCoast : IDisposable
{
    internal static readonly string[] ShaderInputs = ["hill_coast_shapes", "hill_coast_count"];
    internal const float ProtectedDepthMeters = 20f;
    // Keep a saturated coastal wall below the angle cap even after lattice sampling and floating-point differencing.
    internal const float PropagationSlopeGain = 0.999f;
    private const float ShoreMarginMeters = 24f;
    private const float CoastJoinMeters = 8f;
    private const float PeakFadeDerivative = 1.875f;
    private readonly Vector4[] _shapes;
    private ImageTexture _texture;

    internal OceanHillCoast(VoyageChartDefinition chart, CoastSurveyDefinition homeSurvey = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        if (chart.Coasts.Length == 0) throw new InvalidDataException("An ocean hill chart needs coast coverage.");
        _shapes = new Vector4[chart.Coasts.Length];
        for (int i = 0; i < chart.Coasts.Length; i++)
        {
            var coast = chart.Coasts[i] ?? throw new InvalidDataException("Missing ocean hill coast definition.");
            bool isHome = coast.Id == chart.HomeId;
            if (!isHome && VoyageChart.TryGetInstalledHillShape(chart, coast.Id, out var cached))
            {
                _shapes[i] = cached;
                continue;
            }
            var shape = ComputeCoastShape(coast, isHome ? homeSurvey : null);
            if (!isHome) VoyageChart.CacheInstalledHillShape(chart, coast.Id, shape);
            _shapes[i] = shape;
        }
    }

    internal OceanHillCoast(Rect2 standaloneSurveyBounds)
    {
        var corners = new List<Vector2>(4);
        AddBounds(corners, standaloneSurveyBounds);
        _shapes = [Enclose(corners, ShoreMarginMeters)];
    }

    internal Vector3 Sample(Vector2 chartXz, float fadeRadius)
    {
        if (!chartXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(chartXz));
        if (!float.IsFinite(fadeRadius) || fadeRadius <= 0f) throw new ArgumentOutOfRangeException(nameof(fadeRadius));
        var total = Vector3.Right;
        foreach (var shape in _shapes)
        {
            Vector2 outside = CapsuleOffset(chartXz, shape);
            float square = outside.LengthSquared(), reach = shape.W + fadeRadius;
            if (square <= shape.W * shape.W) return Vector3.Zero;
            if (square >= reach * reach) continue;
            float radius = Mathf.Sqrt(square);
            float t = (radius - shape.W) / fadeRadius;
            float weight = ShoreWeight(t);
            float edge = t * (1f - t);
            Vector2 gradient = outside * (30f * edge * edge / (fadeRadius * radius));
            total = weight * total + new Vector3(0f, gradient.X, gradient.Y) * total.X;
        }
        return total;
    }

    private static Vector2 CapsuleOffset(Vector2 chart, Vector4 shape)
    {
        Vector2 local = chart - new Vector2(shape.X, shape.Y);
        Vector2 extent = new(Mathf.Max(shape.Z, 0f), Mathf.Max(-shape.Z, 0f));
        return local - local.Clamp(-extent, extent);
    }

    internal Vector3 Boundary(Vector2 chartXz, float reach)
    {
        if (!chartXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(chartXz));
        if (!float.IsFinite(reach) || reach <= 0f) throw new ArgumentOutOfRangeException(nameof(reach));
        Vector3 boundary = new(reach + 2f * CoastJoinMeters, 0f, 0f);
        foreach (var shape in _shapes)
        {
            Vector2 offset = CapsuleOffset(chartXz, shape);
            float square = offset.LengthSquared();
            if (square <= shape.W * shape.W) return Vector3.Zero;
            float radius = shape.W + boundary.X + CoastJoinMeters;
            if (square >= radius * radius) continue;
            float length = Mathf.Sqrt(square);
            Vector3 candidate = new(length - shape.W, offset.X / length, offset.Y / length);
            if (candidate.X <= boundary.X - CoastJoinMeters) { boundary = candidate; continue; }
            float blend = Mathf.Clamp(0.5f + (boundary.X - candidate.X) / (2f * CoastJoinMeters), 0f, 1f);
            // The smooth minimum's derivative is this convex combination of unit distance gradients.
            boundary = boundary.Lerp(candidate, blend) - Vector3.Right * (CoastJoinMeters * blend * (1f - blend));
            if (boundary.X <= 0f) return Vector3.Zero;
        }
        return boundary.X >= reach ? new(reach, 0f, 0f) : boundary;
    }

    internal static Vector4 Compose(Vector4 physical, Vector3 edge, float fade, Vector2 slopes)
    {
        if (edge.X <= 0f) return Vector4.Zero;
        var r = ShoreResponse(edge.X, physical.X, fade, slopes);
        return new(r.X, r.Y * physical.Y + r.Z * edge.Y, r.Y * physical.Z + r.Z * edge.Z, physical.W * r.W);
    }

    // The unmodified shoreline blend can use the spare slope budget up to 'linearHeight'. Beyond it, integrate
    // the same fade over the rise needed at the source slope. The two gradient coefficients then share one budget.
    internal static Vector4 ShoreResponse(float distance, float height, float fade, Vector2 slopes)
    {
        if (distance <= 0f) return Vector4.Zero;
        float t = distance / fade, magnitude = Mathf.Abs(height);
        float linearHeight = Mathf.Max(0f, slopes.Y - slopes.X) * fade / PeakFadeDerivative;
        float w = ShoreWeight(t), unit = Mathf.Clamp(t, 0f, 1f);
        float parabola = unit * (1f - unit), dw = 30f * parabola * parabola / fade;
        if (magnitude <= linearHeight) return new(height * w, w, height * dw, w);
        float riseSlope = PropagationSlopeGain * slopes.X, span = riseSlope * fade;
        if (span <= 0f) throw new ArgumentOutOfRangeException(nameof(slopes), "A varying macro height needs a positive source slope bound.");
        float excess = magnitude - linearHeight, delta = excess / span, inner = t - delta;
        if (inner >= 1f) return new(height, 1f, 0f, 1f);
        float lower = ShoreWeight(inner), sign = Mathf.Sign(height);
        float integral = delta < 0.001f ? excess * NarrowAverage(t, inner, delta) : span * (ShoreIntegral(t) - ShoreIntegral(inner));
        float reduced = linearHeight * w + integral;
        float edgeSlope = sign * (linearHeight * dw + riseSlope * (w - lower));
        return new(sign * reduced, lower, edgeSlope, reduced / magnitude);
    }

    private static float ShoreWeight(float t)
    {
        t = Mathf.Clamp(t, 0f, 1f);
        float u = Mathf.Min(t, 1f - t);
        float weight = u * u * u * (10f + u * (6f * u - 15f));
        return t <= 0.5f ? weight : 1f - weight;
    }

    private static float ShoreIntegral(float t)
    {
        if (t <= 0f) return 0f;
        if (t >= 1f) return t - 0.5f;
        float u = Mathf.Min(t, 1f - t), u2 = u * u;
        float area = u2 * u2 * (2.5f + u * (u - 3f));
        return t <= 0.5f ? area : t - 0.5f + area;
    }

    // Close height endpoints would cancel in I(t) - I(inner). Three Gauss points integrate a quintic exactly.
    private static float NarrowAverage(float t, float inner, float delta)
    {
        if (inner < 0f) return ShoreIntegral(t) / delta;
        if (t > 1f) return 1f - ShoreIntegral(1f - inner) / delta;
        float mid = t - 0.5f * delta, offset = 0.387298335f * delta;
        return (5f * (ShoreWeight(mid - offset) + ShoreWeight(mid + offset)) + 8f * ShoreWeight(mid)) / 18f;
    }

    internal void Bind(ShaderMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (_texture == null)
        {
            var bytes = MemoryMarshal.AsBytes(_shapes.AsSpan()).ToArray();
            using var image = Image.CreateFromData(_shapes.Length, 1, false, Image.Format.Rgbaf, bytes);
            _texture = ImageTexture.CreateFromImage(image);
        }
        material.SetShaderParameter(ShaderInputs[0], _texture);
        material.SetShaderParameter(ShaderInputs[1], _shapes.Length);
    }

    public void Dispose() => _texture?.Dispose();

    internal static Vector4 ComputeCoastShape(VoyageCoastDefinition coast, CoastSurveyDefinition home)
    {
        List<Vector2> points = [new(coast.Landing.X, coast.Landing.Z), new(coast.Mooring.X, coast.Mooring.Z)];
        foreach (var p in coast.Shoreline) points.Add(coast.Center + p);
        foreach (var p in coast.SecondaryShoreline) points.Add(coast.Center + p);
        var soundings = home == null ? coast.Soundings : home.Soundings;
        var grid = home == null ? coast.SoundingsGrid : home.Grid;
        float guard = ShoreMarginMeters;
        if (home != null || soundings != null || grid != null)
        {
            AddShallowSoundings(points, coast.Center, soundings, grid);
            // Bilinear soundings near a contour can cross it one cell diagonal from a shallow sample.
            guard += Mathf.Sqrt(2f) * grid.CellMeters;
        }
        else if (coast.DepthProfile.Length > 0)
        {
            float scale = ShallowRadius(coast.DepthProfile);
            foreach (var vertex in coast.Shoreline) points.Add(coast.Center + vertex * scale);
        }
        else AddBounds(points, coast.CoastalBounds);
        return Enclose(points, guard);
    }

    private static void AddShallowSoundings(List<Vector2> points, Vector2 center, Image soundings, CoastSurveyGrid grid)
    {
        if (soundings == null || grid == null) throw new InvalidDataException("A coast sounding raster requires its grid.");
        grid.Validate();
        if (soundings.GetSize() != grid.Size || soundings.GetFormat() != Image.Format.Rgbah || soundings.HasMipmaps())
            throw new InvalidDataException("Ocean hill coast soundings must use the surveyed RGBAh grid.");
        byte[] bytes = soundings.GetData();
        var origin = center + grid.Bounds.Position + 0.5f * grid.CellMeters * Vector2.One;
        for (int y = 0; y < grid.Size.Y; y++)
        {
            var span = ShallowRow(bytes, y, grid.Size.X);
            if (span.X > span.Y) continue;
            points.Add(origin + new Vector2(span.X, y) * grid.CellMeters);
            points.Add(origin + new Vector2(span.Y, y) * grid.CellMeters);
        }
    }

    private static Vector2I ShallowRow(byte[] bytes, int row, int width)
    {
        const float threshold = (ProtectedDepthMeters - CoastalBathymetry.MinDepthM) /
            (CoastalBathymetry.OffshoreDepthM - CoastalBathymetry.MinDepthM);
        int first = width, last = -1;
        for (int x = 0; x < width; x++)
        {
            float depth = (float)BitConverter.ToHalf(bytes, (row * width + x) * 4 * sizeof(ushort));
            if (!float.IsFinite(depth) || depth < 0f || depth > 1f) throw new InvalidDataException("Invalid coast sounding.");
            if (depth > threshold) continue;
            first = Math.Min(first, x);
            last = x;
        }
        return new(first, last);
    }

    private static float ShallowRadius(Vector2[] profile)
    {
        float outer = 1f;
        for (int i = 0; i < profile.Length; i++)
        {
            var point = profile[i];
            if (!point.IsFinite() || point.X <= (i > 0 ? profile[i - 1].X : 0f))
                throw new InvalidDataException("Coast depth profile needs finite points in increasing radius order.");
            if (point.Y <= ProtectedDepthMeters) outer = Mathf.Max(outer, point.X);
            else if (i > 0 && profile[i - 1].Y < ProtectedDepthMeters)
            {
                var previous = profile[i - 1];
                float weight = (ProtectedDepthMeters - previous.Y) / (point.Y - previous.Y);
                outer = Mathf.Max(outer, Mathf.Lerp(previous.X, point.X, weight));
            }
        }
        return outer;
    }

    private static void AddBounds(List<Vector2> points, Rect2 bounds)
    {
        if (!bounds.Position.IsFinite() || !bounds.End.IsFinite() || bounds.Size.X <= 0f || bounds.Size.Y <= 0f)
            throw new InvalidDataException("Ocean hill coast bounds must be finite and have positive area.");
        points.Add(bounds.Position);
        points.Add(bounds.End);
        points.Add(new(bounds.Position.X, bounds.End.Y));
        points.Add(new(bounds.End.X, bounds.Position.Y));
    }

    private static Vector4 Enclose(List<Vector2> points, float guard)
    {
        Rect2 bounds = new(points[0], Vector2.Zero);
        foreach (var p in points)
        {
            if (!p.IsFinite()) throw new InvalidDataException("A coast contains nonfinite chart coordinates.");
            bounds = bounds.Expand(p);
        }
        bool alongX = bounds.Size.X >= bounds.Size.Y;
        float minorCenter = alongX ? bounds.GetCenter().Y : bounds.GetCenter().X;
        float radius = 0.5f * Mathf.Min(bounds.Size.X, bounds.Size.Y);
        float a = float.PositiveInfinity, b = float.NegativeInfinity;
        // Intersect the admissible end-cap intervals for the shortest capsule enclosing every protected point.
        foreach (var p in points)
        {
            float side = (alongX ? p.Y : p.X) - minorCenter, axis = alongX ? p.X : p.Y;
            float cap = Mathf.Sqrt(Mathf.Max(0f, radius * radius - side * side));
            a = Mathf.Min(a, axis + cap);
            b = Mathf.Max(b, axis - cap);
        }
        float center = 0.5f * (a + b), half = 0.5f * Mathf.Max(0f, b - a);
        return alongX ? new(center, minorCenter, half, radius + guard) : new(minorCenter, center, -half, radius + guard);
    }
}
