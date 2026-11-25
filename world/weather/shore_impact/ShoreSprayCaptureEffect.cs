using Godot;
using System;

[Tool]
public partial class ShoreSprayCaptureEffect : CompositorEffect
{
    internal ShoreSprayResolveEffect Destination { get; set; }

    public ShoreSprayCaptureEffect()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;
        AccessResolvedColor = true;
        AccessResolvedDepth = true;
    }

    public override void _RenderCallback(int stage, RenderData data)
    {
        ArgumentNullException.ThrowIfNull(Destination);
        Destination.Capture(data);
    }
}
