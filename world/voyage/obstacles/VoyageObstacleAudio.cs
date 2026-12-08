using Godot;
using System;
using Watcher.Domain.Acoustics;

internal sealed class VoyageObstacleAudio(Node3D parent, ImmersionAudio audio)
{
    private const float ResonanceRange = 200f;
    private const float ResonanceLevelOffsetDb = -4f;
    private const string ResonancePath = "res://world/voyage/obstacles/audio/obstacle_resonance_loop.wav";
    private const string VentPath = "res://world/voyage/obstacles/audio/vent_warning.wav";
    private const string BellPath = "res://world/voyage/obstacles/audio/shoal_bell.wav";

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
            if (_resonance?.Playing == true) audio.Voices.Stop(_resonance);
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
        _resonance.VolumeDb = Mathf.LinearToDb(_resonanceGain) + ResonanceLevelOffsetDb;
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
        string path = sound switch
        {
            Sound.Resonance => ResonancePath,
            Sound.Vent => VentPath,
            _ => BellPath,
        };
        using var clip = GD.Load<AudioStream>(path)
            ?? throw new InvalidOperationException($"Missing obstacle audio '{path}'.");
        var player = new AudioStreamPlayer3D
        {
            Name = name, Bus = audio.WorldEffectsBus, MaxDistance = distance,
            UnitSize = distance * 0.28f, Stream = clip, MaxPolyphony = 1,
        };
        parent.AddChild(player);
        return player;
    }

    private enum Sound { Resonance, Vent, Bell }
}
