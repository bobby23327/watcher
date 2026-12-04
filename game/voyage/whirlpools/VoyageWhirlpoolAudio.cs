using Godot;
using System;
using Watcher.Domain.Acoustics;
using Watcher.Domain.Voyage;

internal sealed class VoyageWhirlpoolAudio
{
    private const int WorldVoiceCount = 3;
    private const float HydrophoneRangeMeters = 1400f;
    private const string RoarPath = "res://game/voyage/whirlpools/audio/whirlpool_roar.wav";
    private const string PulsePath = "res://game/voyage/whirlpools/audio/whirlpool_deep_pulse.wav";

    private readonly ImmersionAudio _audio;
    private readonly AudioStreamPlayer3D[] _worldVoices = new AudioStreamPlayer3D[WorldVoiceCount];
    private readonly AudioStreamPlayer3D _hydrophoneVoice;
    private readonly int[] _ranked = new int[WorldVoiceCount];
    private readonly float[] _rankedScore = new float[WorldVoiceCount];

    internal VoyageWhirlpoolAudio(Node3D parent, ImmersionAudio audio)
    {
        ArgumentNullException.ThrowIfNull(parent);
        _audio = audio ?? throw new ArgumentNullException(nameof(audio));

        var roar = LoadLooping(RoarPath);
        var pulse = LoadLooping(PulsePath);

        for (int i = 0; i < WorldVoiceCount; i++)
        {
            var voice = new AudioStreamPlayer3D
            {
                Name = $"WhirlpoolRoar{i}",
                Stream = roar,
                Bus = audio.WorldEffectsBus,
                AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance,
                MaxDistance = 950f,
                UnitSize = 48f,
                VolumeDb = -40f,
            };
            parent.AddChild(voice);
            _worldVoices[i] = voice;
        }

        _hydrophoneVoice = new AudioStreamPlayer3D
        {
            Name = "WhirlpoolHydrophonePulse",
            Stream = pulse,
            Bus = audio.WaterEffectsBus,
            AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance,
            MaxDistance = HydrophoneRangeMeters,
            UnitSize = 180f,
            VolumeDb = -40f,
        };
        parent.AddChild(_hydrophoneVoice);
    }

    internal void Update(ReadOnlySpan<WhirlpoolSlot> slots, Vector2 origin, float seaLevelY, Vector3 listenerPos, bool hydrophoneDeployed)
    {
        if (slots.Length == 0)
        {
            StopAll();
            return;
        }

        UpdateWorldVoices(slots, origin, seaLevelY, listenerPos);
        UpdateHydrophone(slots, origin, seaLevelY, listenerPos, hydrophoneDeployed);
    }

    internal void Rebase(Vector3 shift)
    {
        foreach (var voice in _worldVoices)
            if (voice.Playing) voice.GlobalPosition += shift;
        if (_hydrophoneVoice.Playing) _hydrophoneVoice.GlobalPosition += shift;
    }

    internal void StopAll()
    {
        foreach (var voice in _worldVoices) _audio.Voices.Stop(voice);
        _audio.Voices.Stop(_hydrophoneVoice);
    }

    internal void Release()
    {
        StopAll();
        foreach (var voice in _worldVoices)
            if (GodotObject.IsInstanceValid(voice)) voice.QueueFree();
        if (GodotObject.IsInstanceValid(_hydrophoneVoice)) _hydrophoneVoice.QueueFree();
    }

    private void UpdateWorldVoices(ReadOnlySpan<WhirlpoolSlot> slots, Vector2 origin, float seaLevelY, Vector3 listenerPos)
    {
        for (int k = 0; k < WorldVoiceCount; k++)
        {
            _ranked[k] = -1;
            _rankedScore[k] = 0f;
        }

        Vector2 listenerXz = new(listenerPos.X, listenerPos.Z);
        for (int i = 0; i < slots.Length; i++)
        {
            ref readonly var slot = ref slots[i];
            if (slot.Strength <= 0.02f || slot.AudioRangeMeters <= 0f) continue;
            Vector2 local = new Vector2(slot.ChartX, slot.ChartZ) - origin;
            float dist = local.DistanceTo(listenerXz);
            if (dist >= slot.AudioRangeMeters) continue;

            float score = slot.Strength * (1f - dist / slot.AudioRangeMeters) * (0.55f + 0.45f * (int)slot.Tier);
            InsertRanked(i, score);
        }

        for (int k = 0; k < WorldVoiceCount; k++)
        {
            var voice = _worldVoices[k];
            int idx = _ranked[k];
            if (idx < 0)
            {
                _audio.Voices.Stop(voice);
                continue;
            }
            ref readonly var slot = ref slots[idx];
            Vector2 local = new Vector2(slot.ChartX, slot.ChartZ) - origin;
            voice.GlobalPosition = new Vector3(local.X, seaLevelY - slot.Depth * slot.Strength * 0.25f, local.Y);
            voice.MaxDistance = slot.AudioRangeMeters;
            voice.UnitSize = Mathf.Max(18f, slot.OuterRadius * 1.15f);
            float baseDb = slot.Tier switch
            {
                WhirlpoolTier.Small => -18f,
                WhirlpoolTier.Medium => -13f,
                WhirlpoolTier.Large => -8.5f,
                _ => -5f,
            };
            voice.VolumeDb = baseDb + Mathf.LinearToDb(Mathf.Max(0.02f, slot.Strength));
            voice.PitchScale = slot.Tier switch
            {
                WhirlpoolTier.Small => 1.18f,
                WhirlpoolTier.Medium => 1.0f,
                WhirlpoolTier.Large => 0.84f,
                _ => 0.70f,
            };
            if (!voice.Playing) _audio.Voices.Play(voice, AcousticVoiceClass.World, loop: true);
        }
    }

    private void UpdateHydrophone(ReadOnlySpan<WhirlpoolSlot> slots, Vector2 origin, float seaLevelY, Vector3 listenerPos, bool deployed)
    {
        if (!deployed)
        {
            _audio.Voices.Stop(_hydrophoneVoice);
            return;
        }

        int bestIdx = -1;
        float bestScore = 0f;
        Vector2 listenerXz = new(listenerPos.X, listenerPos.Z);
        for (int i = 0; i < slots.Length; i++)
        {
            ref readonly var slot = ref slots[i];
            if (slot.Tier == WhirlpoolTier.Small || slot.Strength <= 0.05f) continue;
            Vector2 local = new Vector2(slot.ChartX, slot.ChartZ) - origin;
            float dist = local.DistanceTo(listenerXz);
            if (dist >= HydrophoneRangeMeters) continue;
            float score = slot.Strength * (1f - dist / HydrophoneRangeMeters) * (1f + 0.5f * (int)slot.Tier);
            if (score > bestScore)
            {
                bestScore = score;
                bestIdx = i;
            }
        }

        if (bestIdx < 0)
        {
            _audio.Voices.Stop(_hydrophoneVoice);
            return;
        }
        ref readonly var target = ref slots[bestIdx];
        Vector2 pos = new Vector2(target.ChartX, target.ChartZ) - origin;
        _hydrophoneVoice.GlobalPosition = new Vector3(pos.X, seaLevelY - 4f, pos.Y);
        _hydrophoneVoice.VolumeDb = Mathf.Lerp(-18f, -7f, Mathf.Clamp(bestScore, 0f, 1f));
        _hydrophoneVoice.PitchScale = target.Tier == WhirlpoolTier.ExtraLarge ? 0.78f : 0.96f;
        if (!_hydrophoneVoice.Playing) _audio.Voices.Play(_hydrophoneVoice, AcousticVoiceClass.Focus, loop: true);
    }

    private void InsertRanked(int slotIndex, float score)
    {
        for (int k = 0; k < WorldVoiceCount; k++)
        {
            if (score <= _rankedScore[k]) continue;
            for (int shift = WorldVoiceCount - 1; shift > k; shift--)
            {
                _ranked[shift] = _ranked[shift - 1];
                _rankedScore[shift] = _rankedScore[shift - 1];
            }
            _ranked[k] = slotIndex;
            _rankedScore[k] = score;
            return;
        }
    }

    private static AudioStream LoadLooping(string path)
    {
        var stream = GD.Load<AudioStream>(path) ?? throw new InvalidOperationException($"Missing whirlpool audio '{path}'.");
        if (stream is AudioStreamWav wav && wav.LoopMode != AudioStreamWav.LoopModeEnum.Forward)
        {
            wav = (AudioStreamWav)wav.Duplicate();
            wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
            wav.LoopBegin = 0;
            wav.LoopEnd = wav.Data.Length / 2;
            return wav;
        }
        return stream;
    }
}
