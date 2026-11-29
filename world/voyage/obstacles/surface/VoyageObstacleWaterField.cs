using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed class VoyageObstacleWaterField : IDisposable
{
    internal const int Side = 512;
    internal const float CellMeters = 2f;
    internal const float ExtentMeters = CellMeters * Side;
    internal const float EdgeFadeMeters = 32f;
    private const int ObserverStrideCells = 32;
    private const int ChannelCount = 4;
    private const int CellMask = Side - 1;
    private readonly byte[] _pixels = new byte[Side * Side * ChannelCount * sizeof(ushort)];
    private readonly VoyageObstacleWaterGeometry[] _geometry;
    private readonly Func<VoyageObstacle, Vector2, float> _reefBedElevation;
    private readonly Rect2I[] _stamps;
    private VoyageObstacleWaterForcing _forcing;
    private Rect2I _window;
    private Rect2 _coverage;
    private Image _image;
    internal ImageTexture Texture { get; private set; }
    internal bool HasCoverage => _coverage.HasArea();
    internal bool HasWaveCoverage { get; private set; }
    internal Vector4 Window => Bounds(_window);
    internal Vector4 Coverage => HasCoverage ? new(_coverage.Position.X, _coverage.Position.Y, _coverage.End.X, _coverage.End.Y) : Vector4.Zero;

    internal VoyageObstacleWaterField(VoyageObstacle[] obstacles, Func<VoyageObstacle, Vector2, float> reefBedElevation)
    {
        _geometry = Array.ConvertAll(obstacles, static obstacle => new VoyageObstacleWaterGeometry(obstacle));
        _reefBedElevation = reefBedElevation;
        _stamps = new Rect2I[obstacles.Length];
    }

    internal bool Update(Vector2 eye, in VoyageObstacleWaterForcing forcing)
    {
        var window = WindowAt(eye);
        bool moved = _window != window, forced = _forcing != forcing;
        if (!moved && !forced) return false;
        Rect2I area = default;
        bool redrawn = UpdateStamps(window, forcing, ref area);
        bool previouslyCovered = HasCoverage;
        _window = window;
        _forcing = forcing;
        _coverage = area.HasArea() ? new Rect2((Vector2)area.Position * CellMeters, (Vector2)area.Size * CellMeters).Grow(CellMeters) : default;
        if (!HasCoverage) return previouslyCovered;
        if (redrawn || forced) Paint();
        return true;
    }

    private bool UpdateStamps(Rect2I window, in VoyageObstacleWaterForcing forcing, ref Rect2I area)
    {
        bool redrawn = false;
        HasWaveCoverage = false;
        for (int index = 0; index < _geometry.Length; index++)
        {
            var geometry = _geometry[index];
            Rect2 bounds = geometry.Bounds(forcing);
            var start = (Vector2I)(bounds.Position / CellMeters).Floor();
            var end = (Vector2I)(bounds.End / CellMeters).Ceil();
            Rect2I stamp = new Rect2I(start, end - start).Intersection(window);
            if (stamp.HasArea())
            {
                area = area.HasArea() ? area.Merge(stamp) : stamp;
                HasWaveCoverage |= geometry.BlocksWaves && forcing.WaveBlocking > 0f;
            }
            redrawn |= _stamps[index] != stamp;
            _stamps[index] = stamp;
        }
        return redrawn;
    }

    private void Paint()
    {
        _pixels.AsSpan().Clear();
        var pixels = MemoryMarshal.Cast<byte, Half>(_pixels.AsSpan());
        for (int index = 0; index < _geometry.Length; index++)
            PaintStamp(pixels, _geometry[index], _stamps[index]);
        if (_image == null)
        {
            _image = Image.CreateFromData(Side, Side, false, Image.Format.Rgbah, _pixels);
            Texture = ImageTexture.CreateFromImage(_image);
            return;
        }
        _image.SetData(Side, Side, false, Image.Format.Rgbah, _pixels);
        Texture.Update(_image);
    }

    private void PaintStamp(Span<Half> pixels, VoyageObstacleWaterGeometry geometry, Rect2I stamp)
    {
        if (!stamp.HasArea()) return;
        Vector2 primary = geometry.LocalDirection(_forcing.Primary), secondary = geometry.LocalDirection(_forcing.Secondary);
        for (int z = stamp.Position.Y; z < stamp.End.Y; z++)
        for (int x = stamp.Position.X; x < stamp.End.X; x++)
        {
            var chart = new Vector2(x + 0.5f, z + 0.5f) * CellMeters;
            Vector4 sample = geometry.Sample(geometry.LocalPoint(chart), _forcing, primary, secondary, _reefBedElevation);
            int pixel = PixelAt(x, z);
            pixels[pixel] = (Half)Mathf.Max((float)pixels[pixel], sample.X);
            pixels[pixel + 1] = (Half)Mathf.Max((float)pixels[pixel + 1], sample.Y);
            pixels[pixel + 2] = (Half)Mathf.Max((float)pixels[pixel + 2], sample.Z);
            pixels[pixel + 3] = (Half)Mathf.Max((float)pixels[pixel + 3], sample.W);
        }
    }

    internal Vector2 SampleMotion(Vector2 chart)
    {
        if (!HasWaveCoverage) return Vector2.Zero;
        float weight = WindowWeight(chart);
        if (weight <= 0f) return Vector2.Zero;
        Coordinate(chart, out Vector2I point, out Vector2 fraction);
        var values = MemoryMarshal.Cast<byte, Half>(_pixels.AsSpan());
        Vector2 near = MotionAt(values, point.X, point.Y).Lerp(MotionAt(values, point.X + 1, point.Y), fraction.X);
        Vector2 far = MotionAt(values, point.X, point.Y + 1).Lerp(MotionAt(values, point.X + 1, point.Y + 1), fraction.X);
        return near.Lerp(far, fraction.Y) * weight;
    }

    internal Vector4 Sample(Vector2 chart)
    {
        float weight = WindowWeight(chart);
        if (weight <= 0f) return Vector4.Zero;
        Coordinate(chart, out Vector2I point, out Vector2 fraction);
        var values = MemoryMarshal.Cast<byte, Half>(_pixels.AsSpan());
        Vector4 near = WaterAt(values, point.X, point.Y).Lerp(WaterAt(values, point.X + 1, point.Y), fraction.X);
        Vector4 far = WaterAt(values, point.X, point.Y + 1).Lerp(WaterAt(values, point.X + 1, point.Y + 1), fraction.X);
        return near.Lerp(far, fraction.Y) * weight;
    }

    private float WindowWeight(Vector2 chart)
    {
        if (!_coverage.HasPoint(chart)) return 0f;
        Vector2 minimum = (Vector2)_window.Position * CellMeters;
        Vector2 maximum = (Vector2)_window.End * CellMeters;
        Vector2 edge = (chart - minimum).Min(maximum - chart);
        return Mathf.SmoothStep(0f, EdgeFadeMeters, Mathf.Min(edge.X, edge.Y));
    }

    private static void Coordinate(Vector2 chart, out Vector2I point, out Vector2 fraction)
    {
        Vector2 texel = chart / CellMeters - Vector2.One * 0.5f;
        point = (Vector2I)texel.Floor();
        fraction = texel - (Vector2)point;
    }

    private static int PixelAt(int x, int z) => ((z & CellMask) * Side + (x & CellMask)) * ChannelCount;

    private static Vector2 MotionAt(ReadOnlySpan<Half> values, int x, int z)
    {
        int pixel = PixelAt(x, z);
        return new((float)values[pixel], (float)values[pixel + 3]);
    }

    private static Vector4 WaterAt(ReadOnlySpan<Half> values, int x, int z)
    {
        int pixel = PixelAt(x, z);
        return new((float)values[pixel], (float)values[pixel + 1], (float)values[pixel + 2], (float)values[pixel + 3]);
    }

    private static Vector4 Bounds(Rect2I region)
    {
        return new Vector4(region.Position.X, region.Position.Y, region.End.X, region.End.Y) * CellMeters;
    }

    private static Rect2I WindowAt(Vector2 eye)
    {
        var center = (Vector2I)(eye / (CellMeters * ObserverStrideCells)).Round() * ObserverStrideCells;
        return new(center - Vector2I.One * (Side / 2), Vector2I.One * Side);
    }

    public void Dispose()
    {
        Texture?.Dispose();
        _image?.Dispose();
    }
}
