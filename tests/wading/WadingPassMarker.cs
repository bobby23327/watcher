using Godot;

internal partial class WadingPassMarker : CompositorEffect
{
    private string _label;

    public void Configure(string pass, bool begin)
    {
        EffectCallbackType = begin ? EffectCallbackTypeEnum.PreTransparent : EffectCallbackTypeEnum.PostTransparent;
        _label = "wading." + pass + (begin ? ".begin" : ".end");
    }

    public override void _RenderCallback(int stage, RenderData data) =>
        RenderingServer.GetRenderingDevice().CaptureTimestamp(_label);
}
