using Godot;
using System;

internal partial class HelmRenderProbe : CompositorEffect
{
    private readonly object _sync = new();
    private Vector3 _eye;
    private ulong _sample, _checkedSample;
    internal float MaximumError { get; private set; }

    public HelmRenderProbe() => EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;

    public override void _RenderCallback(int type, RenderData data)
    {
        lock (_sync)
        {
            _eye = data.GetRenderSceneData().GetCamTransform().Origin;
            _sample++;
        }
    }

    internal void CheckEye(Vector3 expected)
    {
        const float EyeToleranceMeters = 0.02f;
        lock (_sync)
        {
            if (_sample == _checkedSample) throw new InvalidOperationException("No fresh helm camera render sample.");
            _checkedSample = _sample;
            float error = _eye.DistanceTo(expected);
            MaximumError = Mathf.Max(MaximumError, error);
            if (error > EyeToleranceMeters)
                throw new InvalidOperationException($"Rendered camera left the cockpit by {error:F4}m. Drawn at {_eye}, expected {expected}.");
        }
    }
}
