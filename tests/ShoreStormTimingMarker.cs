using Godot;

internal partial class ShoreStormTimingMarker : CompositorEffect
{
    internal ShoreStormTimingQueries Queries;

    public override void _RenderCallback(int stage, RenderData data)
    {
        if (EffectCallbackType == EffectCallbackTypeEnum.PreTransparent) Queries.BeginFull();
        else Queries.EndFull();
    }
}
