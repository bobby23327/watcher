using Godot;
using System;

internal sealed class VoyageBioluminescenceModule : IVoyageSeaModule
{
    internal const string ModuleId = "bioluminescence";

    private VoyageSeaModuleContext _ctx;
    private VoyageBioluminescenceDirector _director;
    private bool _enabled;

    internal VoyageBioluminescenceModule(bool enabled = true) => _enabled = enabled;

    public string Id => ModuleId;
    internal VoyageBioluminescenceDirector Director => _director;

    public bool Enabled
    {
        get => _director?.Enabled ?? _enabled;
        set
        {
            _enabled = value;
            if (_director != null) _director.Enabled = value;
        }
    }

    public void Initialize(VoyageSeaModuleContext context)
    {
        _ctx = context ?? throw new ArgumentNullException(nameof(context));
        _director = new VoyageBioluminescenceDirector(context, _enabled);
        context.Sea.BioluminescenceController = _director;
    }

    public void StepPhysics(float delta, float envDelta, in VoyageSeaModuleFrame frame)
    {
        _director?.Step(delta, in frame);
    }

    public void Present(float delta, Camera3D camera, in VoyageSeaModuleFrame frame)
    {
    }

    public void Rebase(Vector3 shift)
    {
    }

    public void Reset() => _director?.Reset();

    public void Release()
    {
        if (_ctx != null && GodotObject.IsInstanceValid(_ctx.Sea) && ReferenceEquals(_ctx.Sea.BioluminescenceController, _director))
            _ctx.Sea.BioluminescenceController = null;
        _director?.Release();
        _director = null;
        _ctx = null;
    }
}
