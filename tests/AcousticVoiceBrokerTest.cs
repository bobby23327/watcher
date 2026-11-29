using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Godot;
using Watcher.Domain.Acoustics;

public partial class AcousticVoiceBrokerTest : AsyncSceneTest
{
    private const int Emitters = 120;
    private const int SampleRate = 8000;
    private const int Samples = SampleRate * 4;
    private readonly AcousticVoices _voices = new();

    protected override async Task RunTest()
    {
        using AudioStreamWav clip = new()
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = SampleRate,
            Data = new byte[Samples * sizeof(short)], LoopMode = AudioStreamWav.LoopModeEnum.Forward,
            LoopEnd = Samples
        };
        await CheckCapacity(clip);
        await CheckVirtualPhase(clip);
        await CheckRemovedVoice(clip);
        GD.Print("Acoustic voice broker passed the 120-emitter, fade retirement, pause and resume checks.");
        Quit();
    }

    private async Task CheckCapacity(AudioStream clip)
    {
        AudioStreamPlayer[] world = new AudioStreamPlayer[Emitters];
        for (int i = 0; i < world.Length; i++)
        {
            world[i] = new AudioStreamPlayer { Stream = clip, VolumeDb = -60 };
            Root.AddChild(world[i]);
            bool admitted = _voices.Play(world[i], AcousticVoiceClass.World);
            Require(admitted == (i < AcousticVoicePolicy.Capacity), "The broker admitted a request outside its budget.");
        }
        _voices.Update(Vector3.Zero);
        Require(_voices.ActiveCount == 32 && _voices.Peak == 32, "First-tick voices lost their reservations.");
        Require(_voices.Dropped == Emitters - 32, "Transient rejection accounting disagrees with the budget.");
        CheckAllocations(world);

        var focus = new AudioStreamPlayer { Stream = clip, VolumeDb = -80, MaxPolyphony = 4 };
        Root.AddChild(focus);
        Require(_voices.Play(focus, AcousticVoiceClass.Focus), "A quiet focus cue failed to reclaim a borrowed reservation.");
        Require(!focus.Playing && _voices.ActiveCount == 32 && _voices.Evicted == 1, "Replacement started before the old fade could retire.");
        await WaitForPlayback(focus);
        Require(focus.MaxPolyphony == 1 && focus.PlaybackType == AudioServer.PlaybackType.Stream, "Playback escaped the broker's single stream policy.");
        _voices.Pause(focus, true);
        await Task.Delay(120);
        _voices.Update(Vector3.Zero);
        Require(focus.StreamPaused && _voices.ActiveCount == 32, "A paused stream lost its occupied slot.");
        _voices.Clear();
        foreach (var emitter in world) emitter.Free();
        focus.Free();
    }

    private void CheckAllocations(AudioStreamPlayer[] world)
    {
        var elapsed = new double[100];
        SweepRejected(world);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < elapsed.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            SweepRejected(world);
            elapsed[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(allocated == 0, $"The warmed broker allocated {allocated} managed bytes.");
        Array.Sort(elapsed);
        GD.Print($"120-emitter broker sweep: P95 {elapsed[94]:F3} ms, P99 {elapsed[98]:F3} ms, max {elapsed[^1]:F3} ms, {allocated} B measured.");
    }

    private async Task CheckRemovedVoice(AudioStream clip)
    {
        var voice = new AudioStreamPlayer3D { Stream = clip };
        Root.AddChild(voice);
        Require(_voices.Play(voice, AcousticVoiceClass.Bed, loop: true), "The removable emitter failed to start.");
        Root.RemoveChild(voice);
        _voices.Detach(voice);
        voice.Free();
        await Task.Delay(120);
        _voices.Update(Vector3.Zero);
        Require(_voices.ActiveCount == 0 && _voices.VirtualCount == 0, "An unloaded player kept its slot or phase.");
    }

    private void SweepRejected(AudioStreamPlayer[] world)
    {
        _voices.Update(Vector3.Zero);
        for (int i = AcousticVoicePolicy.Capacity; i < world.Length; i++)
            _voices.Play(world[i], AcousticVoiceClass.World, loop: true);
    }

    private async Task CheckVirtualPhase(AudioStream clip)
    {
        var camera = new Camera3D();
        Root.AddChild(camera);
        camera.MakeCurrent();
        Root.AudioListenerEnable3D = true;
        var loop = new AudioStreamPlayer3D { Stream = clip, Position = Vector3.Right * 100, MaxDistance = 20 };
        Root.AddChild(loop);
        _voices.Update(Vector3.Zero);
        Require(!_voices.Play(loop, AcousticVoiceClass.Bed, loop: true, offset: 0.75f) && _voices.VirtualCount == 1,
            "An out-of-range continuous source failed to virtualize.");
        _voices.Pause(loop, true);
        await Task.Delay(160);
        loop.Position = Vector3.Right;
        Require(_voices.Play(loop, AcousticVoiceClass.Bed, loop: true) && !loop.Playing, "A paused virtual source started during promotion.");
        _voices.Pause(loop, false);
        _voices.Update(Vector3.Zero);
        Require(loop.Playing && loop.GetPlaybackPosition() is >= 0.74f and < 0.81f,
            "The promoted source failed to preserve its paused loop phase.");
        loop.Position = Vector3.Right * 100;
        _voices.Update(Vector3.Zero);
        Require(_voices.VirtualCount == 1 && !loop.Playing, "A departing loop failed to release its player.");
        await CheckReturningLoop(loop);
        loop.Position = Vector3.Right * 100;
        _voices.Update(Vector3.Zero);
        loop.Free();
        _voices.Update(Vector3.Zero);
        Require(_voices.VirtualCount == 0, "An unloaded emitter retained virtual state.");
        _voices.Clear();
        camera.Free();
    }

    private async Task CheckReturningLoop(AudioStreamPlayer3D voice)
    {
        await Task.Delay(100);
        voice.Position = Vector3.Right;
        Require(_voices.Play(voice, AcousticVoiceClass.Bed, loop: true), "A returning loop failed to reacquire its slot.");
        _voices.Update(Vector3.Zero);
        Require(voice.Playing && voice.GetPlaybackPosition() is > 0.84f and < 1.25f,
            "A virtualized loop reset its phase while it was out of range.");
    }

    private async Task WaitForPlayback(AudioStreamPlayer voice)
    {
        for (int i = 0; i < 40 && !voice.Playing; i++)
        {
            await Task.Delay(10);
            _voices.Update(Vector3.Zero);
        }
        Require(voice.Playing && _voices.ActiveCount <= 32, "A retired slot failed to activate its replacement.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
