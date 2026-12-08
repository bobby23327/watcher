using Godot;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

internal enum VoyageObstacleWaterUpdates { Immediate, Streamed }

internal sealed class VoyageObstacleWaterField : IDisposable
{
    internal const int Side = 512;
    internal const float CellMeters = 2f;
    internal const float ExtentMeters = CellMeters * Side;
    internal const float EdgeFadeMeters = 32f;
    private const int ObserverStrideCells = 32;
    private const int ChannelCount = 4;
    private const int CellMask = Side - 1;
    private byte[] _pixels = new byte[Side * Side * ChannelCount * sizeof(ushort)];
    private byte[] _spare;
    private readonly VoyageObstacleWaterGeometry[] _geometry;
    private readonly Func<VoyageObstacle, Vector2, float> _reefBedElevation;
    private Rect2I[] _stamps;
    private readonly VoyageObstacleWaterUpdates _updates;
    private VoyageObstacleWaterForcing _forcing;
    private Rect2I _window;
    private Rect2 _coverage;
    private Image _image;
    private PaintJob _pending;
    private bool _disposed;
    internal ImageTexture Texture { get; private set; }
    internal bool HasCoverage => _coverage.HasArea();
    internal bool HasWaveCoverage { get; private set; }
    internal Vector4 Window => Bounds(_window);
    internal Vector4 Coverage => HasCoverage ? new(_coverage.Position.X, _coverage.Position.Y, _coverage.End.X, _coverage.End.Y) : Vector4.Zero;

    private sealed record Frame(Rect2I Window, VoyageObstacleWaterForcing Forcing, Rect2I[] Stamps, Rect2 Coverage, bool Waves);
    private sealed record PaintJob(Frame Frame, Task<byte[]> Pixels);

    internal VoyageObstacleWaterField(VoyageObstacle[] obstacles, Func<VoyageObstacle, Vector2, float> reefBedElevation,
        VoyageObstacleWaterUpdates updates = VoyageObstacleWaterUpdates.Immediate, VoyageWaterline[] shores = null)
    {
        ArgumentNullException.ThrowIfNull(obstacles);
        if (Array.Exists(obstacles, static obstacle => !obstacle.IsMegastructure))
            ArgumentNullException.ThrowIfNull(reefBedElevation);
        if (!Enum.IsDefined(updates)) throw new ArgumentOutOfRangeException(nameof(updates));
        shores ??= [];
        _geometry = new VoyageObstacleWaterGeometry[obstacles.Length + shores.Length];
        for (int i = 0; i < obstacles.Length; i++) _geometry[i] = new(obstacles[i]);
        for (int i = 0; i < shores.Length; i++) _geometry[obstacles.Length + i] = new(shores[i]);
        _reefBedElevation = reefBedElevation;
        _stamps = new Rect2I[_geometry.Length];
        _updates = updates;
    }

    internal bool Update(Vector2 eye, in VoyageObstacleWaterForcing forcing)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!eye.IsFinite()) throw new ArgumentOutOfRangeException(nameof(eye));
        if (!float.IsFinite(forcing.WaterElevation)) throw new ArgumentOutOfRangeException(nameof(forcing));
        var window = WindowAt(eye);
        bool published = PublishCompleted(window);
        if (_pending != null || (_window == window && _forcing == forcing)) return published;
        var frame = Survey(window, forcing);
        if (!frame.Coverage.HasArea()) ReleaseLanes();
        if (!frame.Coverage.HasArea() || (_forcing == forcing && _stamps.AsSpan().SequenceEqual(frame.Stamps)))
            return Publish(frame, null) || published;
        return StartPaint(frame) || published;
    }

    private Frame Survey(Rect2I window, in VoyageObstacleWaterForcing forcing)
    {
        Rect2I area = default;
        bool waves = false;
        var stamps = new Rect2I[_geometry.Length];
        for (int index = 0; index < _geometry.Length; index++)
        {
            var geometry = _geometry[index];
            Rect2 bounds = geometry.Bounds(forcing);
            if (!bounds.HasArea()) continue;
            var start = (Vector2I)(bounds.Position / CellMeters).Floor();
            var end = (Vector2I)(bounds.End / CellMeters).Ceil();
            Rect2I stamp = new Rect2I(start, end - start).Intersection(window);
            if (stamp.HasArea())
            {
                area = area.HasArea() ? area.Merge(stamp) : stamp;
                waves |= geometry.BlocksWaves && forcing.WaveBlocking > 0f;
            }
            stamps[index] = stamp;
        }
        Rect2 coverage = area.HasArea()
            ? new Rect2((Vector2)area.Position * CellMeters, (Vector2)area.Size * CellMeters).Grow(CellMeters) : default;
        return new(window, forcing, stamps, coverage, waves);
    }

    private bool StartPaint(Frame frame)
    {
        var buffer = _spare ?? new byte[_pixels.Length];
        _spare = null;
        Array.Clear(buffer);
        PaintReefs(frame, buffer);
        if (_updates == VoyageObstacleWaterUpdates.Immediate) return Publish(frame, PaintStructures(frame, buffer));
        if (!PrepareSections(frame))
        {
            ReleaseLanes();
            return Publish(frame, buffer);
        }
        // The worker owns the scratch buffer and lane caches. Godot resources stay on the scene thread.
        _pending = new(frame, Task.Run(() => PaintStructures(frame, buffer)));
        return false;
    }

    private bool PrepareSections(Frame frame)
    {
        bool present = false;
        for (int i = 0; i < _geometry.Length; i++)
        {
            if (!frame.Stamps[i].HasArea() || !_geometry[i].BlocksWaves) continue;
            _ = _geometry[i].Waterline.Section;
            present = true;
        }
        return present;
    }

    private bool PublishCompleted(Rect2I window)
    {
        if (_pending is not { Pixels.IsCompleted: true } job) return false;
        _pending = null;
        byte[] pixels = job.Pixels.GetAwaiter().GetResult();
        if (job.Frame.Window.Intersects(window)) return Publish(job.Frame, pixels);
        _spare = pixels;
        return false;
    }

    private bool Publish(Frame frame, byte[] pixels)
    {
        bool visible = HasCoverage || frame.Coverage.HasArea();
        if (pixels != null)
        {
            Upload(pixels);
            _spare = _pixels;
            _pixels = pixels;
        }
        _window = frame.Window;
        _forcing = frame.Forcing;
        _stamps = frame.Stamps;
        _coverage = frame.Coverage;
        HasWaveCoverage = frame.Waves;
        return visible;
    }

    private void PaintReefs(Frame frame, byte[] buffer)
    {
        var pixels = MemoryMarshal.Cast<byte, Half>(buffer.AsSpan());
        for (int index = 0; index < _geometry.Length; index++)
            if (!_geometry[index].BlocksWaves) PaintStamp(pixels, _geometry[index], frame.Stamps[index], frame.Forcing);
    }

    private byte[] PaintStructures(Frame frame, byte[] buffer)
    {
        var pixels = MemoryMarshal.Cast<byte, Half>(buffer.AsSpan());
        for (int index = 0; index < _geometry.Length; index++)
        {
            var geometry = _geometry[index];
            if (geometry.Waterline == null) continue;
            Rect2I stamp = frame.Stamps[index];
            if (stamp.HasArea()) PaintStamp(pixels, geometry, stamp, frame.Forcing);
            else geometry.Waterline.ReleaseLanes();
        }
        return buffer;
    }

    private void ReleaseLanes()
    {
        foreach (var geometry in _geometry) geometry.Waterline?.ReleaseLanes();
    }

    private void Upload(byte[] pixels)
    {
        if (_image == null)
        {
            _image = Image.CreateFromData(Side, Side, false, Image.Format.Rgbah, pixels);
            Texture = ImageTexture.CreateFromImage(_image);
            return;
        }
        _image.SetData(Side, Side, false, Image.Format.Rgbah, pixels);
        Texture.Update(_image);
    }

    private void PaintStamp(Span<Half> pixels, VoyageObstacleWaterGeometry geometry, Rect2I stamp, in VoyageObstacleWaterForcing forcing)
    {
        if (!stamp.HasArea()) return;
        geometry.Waterline?.Prepare(forcing);
        for (int z = stamp.Position.Y; z < stamp.End.Y; z++)
        for (int x = stamp.Position.X; x < stamp.End.X; x++)
        {
            var chart = new Vector2(x + 0.5f, z + 0.5f) * CellMeters;
            Vector4 sample = geometry.Sample(geometry.LocalPoint(chart), forcing, _reefBedElevation);
            int pixel = PixelAt(x, z);
            pixels[pixel] = (Half)Mathf.Max((float)pixels[pixel], sample.X);
            pixels[pixel + 1] = (Half)Mathf.Max((float)pixels[pixel + 1], sample.Y);
            pixels[pixel + 2] = (Half)MergeBed((float)pixels[pixel + 2], sample.Z);
            pixels[pixel + 3] = (Half)Mathf.Max((float)pixels[pixel + 3], sample.W);
        }
    }

    // Positive values keep submerged reef elevation. Emerged terrain takes precedence where footprints overlap.
    private static float MergeBed(float existing, float next) =>
        existing < 0f || next < 0f ? Mathf.Min(existing, next) : Mathf.Max(existing, next);

    internal VoyageWaterline StructureWaterline(VoyageObstacle obstacle)
    {
        foreach (var geometry in _geometry)
            if (geometry.Represents(obstacle)) return geometry.Waterline;
        throw new ArgumentException($"The sea has no structure section for '{obstacle.Id}'.", nameof(obstacle));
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
        if (_disposed) return;
        _disposed = true;
        _pending?.Pixels.ContinueWith(static task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        _pending = null;
        Texture?.Dispose();
        _image?.Dispose();
    }
}
