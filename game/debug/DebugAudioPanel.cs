using Godot;
using static DebugConsoleControls;

internal static class DebugAudioPanel
{
    internal static DebugPanelDefinition Register(ImmersionAudio audio) =>
        new(new DebugPanelId("Audio"), DebugPanelGroup.Environment, "声音", DebugPanelAccess.LiveWorld,
            [new("AudioVoices", "声部与预算", "实体 虚拟 声部 音频 路由"), new("AudioRoom", "声学空间", "门洞 房间 潜水")],
            body => Build(body, audio));

    private static DebugPanelView Build(VBoxContainer body, ImmersionAudio audio)
    {
        var section = AddSection(body, "监听与混音");
        var voices = AddReading(section, "AudioVoices");
        var room = AddReading(section, "AudioRoom");
        var mix = AddReading(section, "AudioMix");
        return new(body, () => Refresh(audio, voices, room, mix));
    }

    private static void Refresh(ImmersionAudio audio, Label voices, Label room, Label mix)
    {
        var pool = audio.Voices;
        var thunder = audio.GetParent().GetNode<StormThunder>("Thunder");
        voices.Text = $"声部 {pool.ActiveCount}/32  虚拟 {pool.VirtualCount}  峰值 {pool.Peak}  拒绝 {pool.Dropped}  回收 {pool.Evicted}";
        room.Text = $"空间 {audio.ListenerRoom}  门洞 {audio.PortalMix:P0}  浸没 {audio.WaterMix:P0}";
        int outside = AudioServer.GetBusIndex(audio.ExteriorBus);
        int local = AudioServer.GetBusIndex(audio.LocalBus);
        mix.Text = $"室外 {AudioServer.GetBusPeakVolumeLeftDb(outside, 0):F1} dB  近身 {AudioServer.GetBusPeakVolumeLeftDb(local, 0):F1} dB\n" +
            $"待到达雷声 {thunder.PendingCount}  监听更新 {audio.ListenerUpdateMilliseconds:F3} ms";
    }
}
