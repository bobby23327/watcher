using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

internal sealed class CoastalCrestSelection : IDisposable
{
    private const int BucketMeters = 32, CoastBuckets = CoastalImpactGpu.Side / BucketMeters;
    private const int ViewBuckets = 5, CrestsPerBucket = 2;
    private const int SlotsPerBucket = 2 * CrestsPerBucket, WorkgroupWidth = 32;
    private const double HandoffSeconds = 0.20, MaximumHandoffStep = 0.25;
    private const float DisjointViewDistanceM = BucketMeters * (ViewBuckets - 1);
    // The selection kernel rejects launches beyond WATER_BODY_RANGE_M.y. Allow for transform rounding at the boundary.
    private const float MaximumHorizontalRangeM = 64.01f;
    internal const int Capacity = ViewBuckets * ViewBuckets * SlotsPerBucket;
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice();
    private readonly RDShaderFile _source = GD.Load<RDShaderFile>("res://world/weather/shore_impact/select_coastal_crests.glsl")
        ?? throw new InvalidOperationException("Missing coastal water body selection kernel.");
    private readonly Texture2Drd _history;
    private readonly Rect2?[] _rockBounds = new Rect2?[CoastBuckets * CoastBuckets];
    private View? _lastView;
    internal Texture2Drd Texture { get; } = new();
    private Rid _shader, _kernel, _cells, _set, _image;

    internal CoastalCrestSelection(Texture2Drd history)
    {
        _history = history ?? throw new ArgumentNullException(nameof(history));
        RenderingServer.CallOnRenderThread(Callable.From(Initialize));
    }

    private void Initialize()
    {
        using var spirv = _source.GetSpirV();
        string error = spirv.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (error.Length > 0) throw new InvalidOperationException(error);
        _shader = _device.ShaderCreateFromSpirV(spirv);
        _kernel = _device.ComputePipelineCreate(_shader);
        using var format = new RDTextureFormat { Width = CoastBuckets * CoastBuckets * SlotsPerBucket, Height = 2,
            Format = RenderingDevice.DataFormat.R32G32B32A32Sfloat, UsageBits = RenderingDevice.TextureUsageBits.StorageBit |
                RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanCopyToBit |
                RenderingDevice.TextureUsageBits.CanCopyFromBit };
        using var view = new RDTextureView();
        _image = _device.TextureCreate(format, view);
        if (!_kernel.IsValid || !_image.IsValid || _device.TextureClear(_image, Colors.Transparent, 0, 1, 0, 1) != Error.Ok)
            throw new InvalidOperationException("Cannot initialize coastal water body selection.");
        Texture.TextureRdRid = _image;
    }

    internal void Rebuild(CoastalImpactCell[] cells)
    {
        var bins = cells.Where(c => c.Kind == CoastalImpactKind.Rock).ToLookup(c => Bucket(c.Position));
        var data = new List<Vector4>(new Vector4[CoastBuckets * CoastBuckets]);
        for (int bin = 0; bin < CoastBuckets * CoastBuckets; bin++)
        {
            int start = data.Count;
            Rect2? bounds = null;
            foreach (var cell in bins[bin])
            {
                data.Add(new(cell.Position.X, cell.Position.Y, cell.Outward.X, cell.Outward.Y));
                bounds = bounds?.Expand(cell.Position) ?? new Rect2(cell.Position, Vector2.Zero);
            }
            _rockBounds[bin] = bounds;
            data[bin] = new(start, data.Count - start, 0, 0);
        }
        var bytes = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(data)).ToArray();
        RenderingServer.CallOnRenderThread(Callable.From(() => Bind(bytes)));
    }

    private static int Bucket(Vector2 point)
    {
        var bin = BucketFor(point);
        if (!InField(bin))
            throw new ArgumentOutOfRangeException(nameof(point), point, "Rock outside the coastal history field.");
        return bin.Y * CoastBuckets + bin.X;
    }

    private static Vector2I BucketFor(Vector2 point) =>
        (Vector2I)((point + Vector2.One * (CoastalImpactGpu.Side / 2f)) / BucketMeters).Floor();

    private static bool InField(Vector2I bin) => bin.X >= 0 && bin.X < CoastBuckets && bin.Y >= 0 && bin.Y < CoastBuckets;

    internal int CopyPotentialSlots(Vector2 eye, Span<int> slots)
    {
        var viewCenter = BucketFor(eye);
        const int radius = ViewBuckets / 2;
        const float rangeSquared = MaximumHorizontalRangeM * MaximumHorizontalRangeM;
        int count = 0;
        for (int y = viewCenter.Y - radius; y <= viewCenter.Y + radius; y++)
        for (int x = viewCenter.X - radius; x <= viewCenter.X + radius; x++)
        {
            if (!InField(new(x, y))) continue;
            int index = y * CoastBuckets + x;
            if (_rockBounds[index] is not Rect2 bounds || eye.DistanceSquaredTo(eye.Clamp(bounds.Position, bounds.End)) > rangeSquared)
                continue;
            for (int slot = 0; slot < SlotsPerBucket; slot++) slots[count++] = index * SlotsPerBucket + slot;
        }
        return count;
    }

    private void Bind(byte[] data)
    {
        ReleaseSurvey();
        _cells = _device.StorageBufferCreate((uint)data.Length, data);
        using var grid = new RDUniform { Binding = 0, UniformType = RenderingDevice.UniformType.StorageBuffer };
        using var history = new RDUniform { Binding = 1, UniformType = RenderingDevice.UniformType.Image };
        using var table = new RDUniform { Binding = 2, UniformType = RenderingDevice.UniformType.Image };
        grid.AddId(_cells);
        history.AddId(_history.TextureRdRid);
        table.AddId(_image);
        _set = _device.UniformSetCreate([grid, history, table], _shader, 0);
        if (!_set.IsValid) throw new InvalidOperationException("Cannot bind coastal water body selection.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Frame(Vector4 EyeClock, float Tide, float BlendStep, int Restart, int Padding);
    private readonly record struct View(Vector3 Eye, float Clock, double DisplaySeconds);

    internal void Select(Vector3 eye, float clock, float tide, double displaySeconds)
    {
        var next = new View(eye, clock, displaySeconds);
        var previous = _lastView ?? next;
        double elapsed = displaySeconds - previous.DisplaySeconds;
        if (!double.IsFinite(elapsed) || elapsed < 0)
            throw new ArgumentOutOfRangeException(nameof(displaySeconds));
        bool reset = !_lastView.HasValue || clock < previous.Clock ||
            eye.DistanceSquaredTo(previous.Eye) >= DisjointViewDistanceM * DisjointViewDistanceM;
        float step = (float)Math.Min(elapsed / HandoffSeconds, MaximumHandoffStep);
        _lastView = next;
        var frame = new Frame(new(eye.X, eye.Y, eye.Z, clock), tide, step, reset ? 1 : 0, 0);
        RenderingServer.CallOnRenderThread(Callable.From(() => Dispatch(frame)));
    }

    internal void Suspend() => _lastView = null;

    private void Dispatch(Frame frame)
    {
        if (!_set.IsValid) return;
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref frame, 1));
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _kernel);
        _device.ComputeListBindUniformSet(list, _set, 0);
        _device.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
        const uint groups = (CoastBuckets * CoastBuckets + WorkgroupWidth - 1) / WorkgroupWidth;
        _device.ComputeListDispatch(list, groups, 1, 1);
        _device.ComputeListEnd();
    }

    private void ReleaseSurvey()
    {
        if (_set.IsValid) _device.FreeRid(_set);
        if (_cells.IsValid) _device.FreeRid(_cells);
    }

    public void Dispose() => RenderingServer.CallOnRenderThread(Callable.From(() =>
    {
        Texture.TextureRdRid = default;
        Texture.Dispose();
        ReleaseSurvey();
        _device.FreeRid(_image);
        _device.FreeRid(_kernel);
        _device.FreeRid(_shader);
    }));
}
