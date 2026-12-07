using Godot;
using System;

internal sealed partial class CloudResolveWarmup : CompositorEffect
{
    internal readonly record struct Prepared(CloudTracePipeline Resources, long Format);

    private readonly object _gate = new();
    private CloudShaderPrograms _programs;
    private StringName _version;
    private bool _msaa, _taken, _closed;
    private Prepared? _prepared;
    private Exception _failure;

    internal static CloudResolveWarmup Create(CloudShaderPrograms programs, bool compact, Viewport source, out SubViewport view)
    {
        bool msaa = source.Msaa3D != Viewport.Msaa.Disabled;
        var effect = new CloudResolveWarmup
        {
            _programs = programs, _version = CloudShaderPrograms.Version(trace: false, msaa, compact), _msaa = msaa,
            EffectCallbackType = EffectCallbackTypeEnum.PreOpaque,
        };
        // Use the renderer's attachments to obtain the exact framebuffer format for the current graphics settings.
        view = new SubViewport { Name = "CloudResolveWarmup", OwnWorld3D = true, Msaa3D = source.Msaa3D,
            Size = Vector2I.One * 8, RenderTargetUpdateMode = SubViewport.UpdateMode.Once, TransparentBg = source.TransparentBg };
        view.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment(), Compositor = new Compositor { CompositorEffects = [effect] },
        });
        view.AddChild(new Camera3D { Current = true });
        return effect;
    }

    public override void _RenderCallback(int stage, RenderData data)
    {
        lock (_gate)
        {
            if (_closed || _prepared.HasValue || _failure != null) return;
            try { _prepared = Prepare(data); }
            catch (Exception failure) { _failure = failure; }
        }
    }

    private Prepared Prepare(RenderData data)
    {
        using var buffers = data.GetRenderSceneBuffers() as RenderSceneBuffersRD;
        var target = buffers?.GetColorLayer(0, _msaa) ?? default;
        if (!target.IsValid) throw new InvalidOperationException("Cloud resolve warmup requires a scene color attachment.");
        var device = RenderingServer.GetRenderingDevice();
        long format = CloudRenderGpu.ColorFramebufferFormat(device, target);
        var shader = _programs.CreateShader(device, _version, CloudPipelinePhase.Loading);
        bool transferred = false;
        try
        {
            var pipeline = CloudRenderGpu.CreateResolvePipeline(device, shader, target, format, _version, CloudPipelinePhase.Loading);
            transferred = true;
            return new(new(shader, pipeline), format);
        }
        finally { if (!transferred) device.FreeRid(shader); }
    }

    internal bool IsReady()
    {
        lock (_gate)
        {
            if (_failure != null) throw new InvalidOperationException("Cloud resolve warmup failed.", _failure);
            return _prepared.HasValue;
        }
    }

    internal bool TryTake(StringName version, out Prepared pipeline)
    {
        lock (_gate)
        {
            pipeline = default;
            if (_closed || _taken || _version != version || _prepared is not { } prepared) return false;
            _taken = true;
            pipeline = prepared;
            return true;
        }
    }

    internal void Release(RenderingDevice device)
    {
        lock (_gate)
        {
            _closed = true;
            if (!_taken && _prepared is { } prepared) prepared.Resources.ReleaseOnRenderThread(device);
            _prepared = null;
        }
    }
}
