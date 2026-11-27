using Godot;
using static DebugConsoleControls;

internal static class DebugShorePanel
{
    internal static readonly DebugPanelId Id = new("Shore");

    internal static DebugPanelDefinition Register(Ocean sea) =>
        new(Id, DebugPanelGroup.Environment, "岸浪", DebugPanelAccess.LiveWorld,
        [
            new("ShoreWaveEnvelope", "近岸浪包络", "潮位 涨潮 波浪岸线 envelope"),
            new("ShoreWaveRms", "海谱 RMS", "均方根 浪高 spectrum"),
            new("ShoreWaterDepth", "镜头下方平均水深", "地形 底深 测深 depth")
        ], body => Build(sea, body));

    private static DebugPanelView Build(Ocean sea, VBoxContainer body)
    {
        var section = AddSection(body, "岸浪读数");
        var envelope = AddReading(section, "ShoreWaveEnvelope", variant: "Label");
        var rms = AddReading(section, "ShoreWaveRms", variant: "Label");
        var depth = AddReading(section, "ShoreWaterDepth", variant: "Label");
        return new(body, () =>
        {
            SetLabel(envelope, $"近岸浪包络标高  {sea.WaveEnvelope:0.00} m");
            SetLabel(rms, $"海谱 RMS  {sea.WaveRmsMeters:0.00} m");
            SetLabel(depth, DepthText(sea));
        });
    }

    private static string DepthText(Ocean sea)
    {
        if (sea.GetViewport().GetCamera3D() is not Camera3D eye) return "镜头下方平均水深  —";
        var position = eye.GlobalPosition;
        return $"镜头下方平均水深  {sea.MeanDepthAt(new(position.X, position.Z)):0.00} m";
    }
}
