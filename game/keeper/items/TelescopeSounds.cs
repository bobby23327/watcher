using Godot;
using System;
using Watcher.Domain.Acoustics;

internal sealed class TelescopeSounds
{
    private const string DrawSample = "res://world/soundscape/rope_strain/lashing_slip.wav";
    private const string SeatSample = "res://game/keeper/hook_snap.wav";
    private const float HearingRangeMeters = 4f;
    private const float DrawVolumeDb = -19f, DrawPitch = 1.6f, SeatVolumeDb = -13f, SeatPitch = .84f;
    private readonly AudioStreamPlayer3D _draw, _seat;

    internal TelescopeSounds(Node3D scope)
    {
        _draw = AddVoice(scope, "DrawDamping", DrawSample, DrawVolumeDb, DrawPitch);
        _seat = AddVoice(scope, "SeatClick", SeatSample, SeatVolumeDb, SeatPitch);
    }

    internal void Draw(ImmersionAudio audio) => Play(_draw, audio);
    internal void Seat(ImmersionAudio audio) => Play(_seat, audio);
    internal void StopDraw(ImmersionAudio audio) => Stop(_draw, audio);
    internal void StopSeat(ImmersionAudio audio) => Stop(_seat, audio);

    private static AudioStreamPlayer3D AddVoice(Node3D scope, string name, string path, float gain, float pitch)
    {
        var voice = new AudioStreamPlayer3D
        {
            Name = name,
            Stream = GD.Load<AudioStream>(path) ?? throw new InvalidOperationException($"Missing telescope audio at {path}."),
            VolumeDb = gain,
            PitchScale = pitch,
            MaxDistance = HearingRangeMeters,
        };
        scope.AddChild(voice);
        return voice;
    }

    private static void Play(AudioStreamPlayer3D voice, ImmersionAudio audio)
    {
        if (audio == null) voice.Play();
        else
        {
            voice.Bus = audio.NearBus;
            audio.Voices.Play(voice, AcousticVoiceClass.Focus);
        }
    }

    private static void Stop(AudioStreamPlayer3D voice, ImmersionAudio audio)
    {
        if (voice.IsInsideTree())
        {
            if (audio == null) voice.Stop();
            else audio.Voices.Stop(voice);
        }
        else audio?.Voices.Detach(voice);
    }
}
