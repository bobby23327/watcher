using Godot;
using System;
using System.Buffers.Binary;
using Watcher.Domain.Acoustics;

internal sealed class VoyageObstacleAudio(Node3D parent, ImmersionAudio audio)
{
    private const int SampleRate = 16_000;
    private const float ResonanceRange = 200f;
    private AudioStreamPlayer3D _resonance;
    private AudioStreamPlayer3D _warning;
    private AudioStreamPlayer3D _bell;
    private float _resonanceGain;

    internal void PresentResonance(VoyageObstacle? structure, Vector3 source, float distance, float energy, float delta)
    {
        float target = structure.HasValue ? (1f - Mathf.SmoothStep(28f, ResonanceRange, distance)) * energy * 0.6f : 0f;
        _resonanceGain = Mathf.MoveToward(_resonanceGain, target, delta * 0.56f);
        if (_resonanceGain <= 0.001f)
        {
            if (_resonance?.Playing == true) _resonance.Stop();
            return;
        }
        _resonance ??= MakePlayer("HullResonance", ResonanceRange, Sound.Resonance);
        if (structure is { } obstacle)
        {
            _resonance.GlobalPosition = source;
            _resonance.PitchScale = obstacle.Kind switch
            {
                VoyageObstacleKind.Fortress => 0.84f,
                VoyageObstacleKind.Platform => 1.12f,
                VoyageObstacleKind.Wreck => 0.9f,
                _ => 1f,
            };
        }
        _resonance.VolumeDb = Mathf.LinearToDb(_resonanceGain);
        if (!_resonance.Playing) audio.Voices.Play(_resonance, AcousticVoiceClass.World, loop: true);
    }

    internal void VentWarning(Vector3 point)
    {
        _warning ??= MakePlayer("CompressedAir", VoyageBlowhole.WarningRange, Sound.Vent);
        _warning.GlobalPosition = point;
        audio.CaptionKey("UI_CAPTION_VENT", point, AcousticCaptionPriority.Essential);
        audio.Voices.Play(_warning, AcousticVoiceClass.Focus);
    }

    internal void ShoalBell(Vector3 point)
    {
        _bell ??= MakePlayer("ShoalBell", 120f, Sound.Bell);
        _bell.GlobalPosition = point;
        audio.CaptionKey("UI_CAPTION_SHOAL_BELL", point, AcousticCaptionPriority.Essential);
        audio.Voices.Play(_bell, AcousticVoiceClass.World);
    }

    private AudioStreamPlayer3D MakePlayer(string name, float distance, Sound sound)
    {
        var player = new AudioStreamPlayer3D
        {
            Name = name, Bus = audio.WorldEffectsBus, MaxDistance = distance,
            UnitSize = distance * 0.28f, Stream = BuildSound(sound), MaxPolyphony = 1,
        };
        parent.AddChild(player);
        return player;
    }

    private enum Sound { Resonance, Vent, Bell }

    private static AudioStreamWav BuildSound(Sound sound)
    {
        bool loop = sound == Sound.Resonance;
        int samples = SampleRate * (loop ? 4 : 2);
        byte[] bytes = new byte[samples * sizeof(short)];
        for (int i = 0; i < samples; ++i)
        {
            float time = i / (float)SampleRate;
            float value = SoundValue(sound, time);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * sizeof(short), sizeof(short)), (short)(value * short.MaxValue));
        }
        return new AudioStreamWav
        {
            Data = bytes, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = SampleRate,
            LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled,
            LoopEnd = samples,
        };
    }

    private static float SoundValue(Sound sound, float time) => sound switch
    {
        Sound.Resonance => (0.15f * Tone(time, 56f) + 0.09f * Tone(time, 81f) + 0.035f * Tone(time, 167f))
            * (0.72f + 0.28f * Tone(time, 0.5f)),
        Sound.Vent => (0.42f * Tone(time, 45f + 6f * time) + 0.18f * Tone(time, 105f) + 0.06f * Tone(time, 263f))
            * Mathf.Sin(Mathf.Pi * time / 2f) * Mathf.SmoothStep(0f, 0.45f, time),
        _ => (0.21f * Tone(time, 279f) + 0.13f * Tone(time, 414f) + 0.1f * Tone(time, 572f))
            * Mathf.Exp(-2.9f * time) * Mathf.SmoothStep(0f, 0.02f, time),
    };

    private static float Tone(float seconds, float frequency) => Mathf.Sin(Mathf.Tau * seconds * frequency);
}
