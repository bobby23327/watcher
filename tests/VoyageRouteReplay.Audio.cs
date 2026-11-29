using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private static readonly Vector2 AudioProbeBerth = new(-4f, 54f);

    private async Task RunAudioProbe()
    {
        if (AudioServer.GetDriverName() == "Dummy")
            throw new InvalidOperationException("Select a real output driver for the audio probe.");
        var mix = HasOption("night-mix") ? AudioDynamicRange.Night : AudioDynamicRange.Natural;
        AudioPreferences.Apply(AudioPreferences.Defaults with { DynamicRange = mix });
        string drawing = DisplayServer.GetName() == "headless" ? "headless" : Root.Disable3D ? "disabled" : "enabled";
        Report($"Audio probe mix {mix}, 3D drawing {drawing}.");
        await PrepareHelm();
        await SampleAudioRate(1);
        await SampleAudioRate(20);
        await SampleAudioRate(0);
        await SampleAudioRate(1, resuming: true);
    }

    private async Task SampleAudioRate(int rate, bool resuming = false)
    {
        if (_game.Station.Clock.SetRateMultiplier(rate) != Error.Ok)
            throw new InvalidOperationException($"Cannot set the audio probe clock to {rate}×.");
        string weather = HasOption("squall") ? "squall" : "breeze";
        string label = resuming ? $"audio_{weather}_resume" : $"audio_{weather}_{rate}x";
        using var pcm = new ReplayPcmCapture();
        await SampleStationaryView(label, AudioProbeBerth, Mathf.Pi, onSampling: () => StartAudioSample(pcm, rate == 1 && !resuming));
        var file = ProjectSettings.GlobalizePath(ReplayOutputPath($"{label}.wav"));
        int frames = pcm.Write(file);
        Report($"{label}: {frames} stereo frames at {AudioServer.GetMixRate()} Hz via {AudioServer.GetDriverName()} in {file}.");
    }

    private void StartAudioSample(ReplayPcmCapture pcm, bool accent)
    {
        pcm.Begin();
        if (!accent || !HasOption("squall")) return;
        var lens = _game.Player.Lens;
        var sound = _game.Station.Coast.Soundscape;
        sound.GetNode<StormThunder>("Thunder").OnDischarge(lens.GlobalPosition - 65 * lens.GlobalBasis.Z, 0);
        sound.Audio.PlayRadioSample(lens);
    }

    private sealed class ReplayPcmCapture : IDisposable
    {
        private readonly AudioEffectCapture _capture = new() { BufferLength = 32 };
        private readonly int _effect;
        private long _discarded;

        internal ReplayPcmCapture()
        {
            _effect = AudioServer.GetBusEffectCount(0);
            AudioServer.AddBusEffect(0, _capture);
        }

        internal void Begin()
        {
            _capture.ClearBuffer();
            _discarded = _capture.GetDiscardedFrames();
        }

        internal int Write(string path)
        {
            var samples = _capture.GetBuffer(_capture.GetFramesAvailable());
            if (samples.Length == 0 || _capture.GetDiscardedFrames() != _discarded)
                throw new InvalidOperationException("Incomplete master-bus PCM capture.");
            using var wav = new BinaryWriter(File.Create(path));
            WriteHeader(wav, samples.Length, (int)AudioServer.GetMixRate());
            foreach (var frame in samples)
            {
                wav.Write(frame.X);
                wav.Write(frame.Y);
            }
            return samples.Length;
        }

        private static void WriteHeader(BinaryWriter wav, int frames, int rate)
        {
            const int bytesPerFrame = 2 * sizeof(float);
            int bytes = checked(frames * bytesPerFrame);
            wav.Write("RIFF"u8);
            wav.Write(48 + bytes);
            wav.Write("WAVEfmt "u8);
            wav.Write(16);
            wav.Write((ushort)3);
            wav.Write((ushort)2);
            wav.Write(rate);
            wav.Write(rate * bytesPerFrame);
            wav.Write((ushort)bytesPerFrame);
            wav.Write((ushort)32);
            wav.Write("fact"u8);
            wav.Write(4);
            wav.Write(frames);
            wav.Write("data"u8);
            wav.Write(bytes);
        }

        public void Dispose()
        {
            AudioServer.RemoveBusEffect(0, _effect);
            _capture.Dispose();
        }
    }
}
