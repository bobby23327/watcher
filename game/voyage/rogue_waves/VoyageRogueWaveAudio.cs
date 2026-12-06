using Godot;
using System;
using Watcher.Domain.Acoustics;
using Watcher.Domain.Voyage;

internal sealed class VoyageRogueWaveAudio
{
    private const int SampleRate = 22050;
    private const int LoopSeconds = 2;
    private const string RoarLoopPath = "res://game/voyage/rogue_waves/audio/rogue_wave_roar_loop.wav";
    private const float RoarMinDb = -36f;
    private const float RoarMaxDb = -8.5f;
    private const float HissMinDb = -38f;
    private const float HissMaxDb = -10.5f;
    private const float FadeAttackSeconds = 0.75f;
    private const float FadeReleaseSeconds = 1.10f;
    private const float SilentEnvelope = 0.002f;

    private readonly ImmersionAudio _audio;
    private readonly AudioStreamPlayer3D _roar;
    private readonly AudioStreamPlayer3D _hiss;
    private bool _roarPlaying;
    private bool _hissPlaying;
    private float _roarEnvelope;
    private float _hissEnvelope;
    private float _roarBaseDb = RoarMinDb;
    private float _hissBaseDb = HissMinDb;

    internal VoyageRogueWaveAudio(Node3D parent, ImmersionAudio audio)
    {
        ArgumentNullException.ThrowIfNull(parent);
        _audio = audio;

        string bus = audio != null ? audio.WorldEffectsBus : "Master";
        using var roarClip = GD.Load<AudioStream>(RoarLoopPath)
            ?? throw new InvalidOperationException($"Missing rogue wave audio '{RoarLoopPath}'.");
        _roar = new AudioStreamPlayer3D
        {
            Name = "RogueWaveRoar",
            Bus = bus,
            MaxDistance = 640f,
            UnitSize = 48f,
            AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance,
            Stream = roarClip,
        };
        _hiss = new AudioStreamPlayer3D
        {
            Name = "RogueWaveCrestHiss",
            Bus = bus,
            MaxDistance = 260f,
            UnitSize = 24f,
            AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance,
            Stream = BuildHissLoop(),
        };
        parent.AddChild(_roar);
        parent.AddChild(_hiss);
    }

    internal void Update(ReadOnlySpan<RogueWaveSlot> slots, Vector2 origin, float seaLevelY, Vector3 eyePos,
        float delta = 1f / 60f, Func<Vector2, float> seaLevelAtChart = null)
    {
        if (!AcousticPlayback.Enabled)
        {
            StopAll();
            return;
        }
        if (slots.Length == 0)
        {
            FadeLayer(_roar, ref _roarPlaying, ref _roarEnvelope, 0f, _roarBaseDb, delta);
            FadeLayer(_hiss, ref _hissPlaying, ref _hissEnvelope, 0f, _hissBaseDb, delta);
            return;
        }

        Vector2 eyeChart = new Vector2(eyePos.X, eyePos.Z) + origin;
        float bestWeight = 0f;
        Vector3 bestPos = eyePos;
        float bestDist = float.PositiveInfinity;
        float bestRange = 360f;
        float bestIntensity = 0f;

        for (int i = 0; i < slots.Length; i++)
        {
            ref readonly var slot = ref slots[i];
            if (slot.Strength <= 0.02f) continue;

            // Project camera onto the active ridge segment so roaring stereo pans smoothly as the wall sweeps past.
            Vector2 offset = eyeChart - new Vector2(slot.ChartX, slot.ChartZ);
            Vector2 trans = new(-slot.DirZ, slot.DirX);
            float t = Mathf.Clamp(offset.Dot(trans), -slot.HalfLength * 0.85f, slot.HalfLength * 0.85f);
            Vector2 nearestChart = new Vector2(slot.ChartX, slot.ChartZ) + trans * t;
            float dist = nearestChart.DistanceTo(eyeChart);
            if (dist > slot.AudioRangeMeters) continue;

            float proximity = 1f - Mathf.Clamp(dist / slot.AudioRangeMeters, 0f, 1f);
            float intensity = slot.Strength * Mathf.Clamp(slot.Height / 4.8f, 0.35f, 1.35f) * proximity;
            if (intensity <= bestWeight) continue;

            bestWeight = intensity;
            bestDist = dist;
            bestRange = slot.AudioRangeMeters;
            bestIntensity = Mathf.Clamp(slot.Strength * (0.45f + 0.55f * Mathf.Clamp(slot.Height / 5.2f, 0f, 1.2f)), 0f, 1.15f);
            Vector2 local = nearestChart - origin;
            float localSeaY = seaLevelAtChart != null ? seaLevelAtChart(nearestChart) : seaLevelY;
            bestPos = new Vector3(local.X, localSeaY + slot.Height * 0.55f * slot.Strength, local.Y);
        }

        if (bestWeight <= 0.01f)
        {
            FadeLayer(_roar, ref _roarPlaying, ref _roarEnvelope, 0f, _roarBaseDb, delta);
            FadeLayer(_hiss, ref _hissPlaying, ref _hissEnvelope, 0f, _hissBaseDb, delta);
            return;
        }

        _roar.GlobalPosition = bestPos;
        _roar.MaxDistance = bestRange;
        float roarGain = Mathf.Clamp(bestIntensity * (1f - Mathf.SmoothStep(bestRange * 0.2f, bestRange, bestDist) * 0.72f), 0f, 1f);
        _roarBaseDb = Mathf.Lerp(RoarMinDb, RoarMaxDb, roarGain);
        _roar.PitchScale = Mathf.Lerp(0.84f, 1.12f, roarGain);
        FadeLayer(_roar, ref _roarPlaying, ref _roarEnvelope, 1f, _roarBaseDb, delta);

        float hissProx = 1f - Mathf.SmoothStep(18f, 220f, bestDist);
        float hissGain = Mathf.Clamp(bestIntensity * hissProx, 0f, 1f);
        if (hissGain > 0.03f)
        {
            _hiss.GlobalPosition = bestPos + Vector3.Up * 1.2f;
            _hissBaseDb = Mathf.Lerp(HissMinDb, HissMaxDb, hissGain);
            _hiss.PitchScale = Mathf.Lerp(0.88f, 1.24f, hissGain);
            FadeLayer(_hiss, ref _hissPlaying, ref _hissEnvelope, 1f, _hissBaseDb, delta);
        }
        else FadeLayer(_hiss, ref _hissPlaying, ref _hissEnvelope, 0f, _hissBaseDb, delta);
    }

    private void FadeLayer(AudioStreamPlayer3D player, ref bool playing, ref float envelope, float target, float baseDb, float delta)
    {
        float duration = target >= envelope ? FadeAttackSeconds : FadeReleaseSeconds;
        envelope = Mathf.MoveToward(envelope, target, Mathf.Max(0f, delta) / duration);
        if (envelope <= SilentEnvelope && target <= SilentEnvelope)
        {
            envelope = 0f;
            StopPlayer(player, ref playing);
            return;
        }
        player.VolumeDb = baseDb + Mathf.LinearToDb(Mathf.Max(SilentEnvelope, envelope * envelope));
        if (target > SilentEnvelope) EnsurePlaying(player, ref playing);
    }

    internal void Rebase(Vector3 shift)
    {
        if (GodotObject.IsInstanceValid(_roar)) _roar.GlobalPosition += shift;
        if (GodotObject.IsInstanceValid(_hiss)) _hiss.GlobalPosition += shift;
    }

    internal void StopAll()
    {
        _roarEnvelope = _hissEnvelope = 0f;
        StopPlayer(_roar, ref _roarPlaying);
        StopPlayer(_hiss, ref _hissPlaying);
    }

    internal void Release()
    {
        StopAll();
        FreePlayer(_roar);
        FreePlayer(_hiss);
    }

    private void EnsurePlaying(AudioStreamPlayer3D player, ref bool flag)
    {
        if (!GodotObject.IsInstanceValid(player) || player.Playing) { flag = true; return; }
        flag = true;
        if (_audio != null) _audio.Voices.Play(player, AcousticVoiceClass.World, loop: true);
        else player.Play();
    }

    private void StopPlayer(AudioStreamPlayer3D player, ref bool flag)
    {
        if (!flag && (!GodotObject.IsInstanceValid(player) || !player.Playing)) return;
        flag = false;
        if (!GodotObject.IsInstanceValid(player)) return;
        if (_audio != null) _audio.Voices.Stop(player);
        else if (player.Playing) player.Stop();
    }

    private static void FreePlayer(AudioStreamPlayer3D player)
    {
        if (!GodotObject.IsInstanceValid(player)) return;
        player.Stop();
        player.Stream = null;
        player.QueueFree();
    }

    private static AudioStreamWav BuildHissLoop()
    {
        int samples = SampleRate * LoopSeconds;
        byte[] data = new byte[samples * sizeof(short)];
        var rng = new Random(55903);
        float low = 0f, mid = 0f;
        for (int i = 0; i < samples; i++)
        {
            float white = (float)rng.NextDouble() * 2f - 1f;
            low = Mathf.Lerp(low, white, 0.045f);
            mid = Mathf.Lerp(mid, white, 0.30f);
            float foam = (mid - low) * 0.85f + low * 0.35f;
            float t = (float)i / SampleRate;
            float tumble = 0.76f + 0.24f * Mathf.Sin(Mathf.Tau * 1.0f * t + 0.7f);
            short pcm = (short)(short.MaxValue * Mathf.Clamp(foam * tumble * 1.35f, -1f, 1f));
            data[2 * i] = (byte)pcm;
            data[2 * i + 1] = (byte)(pcm >> 8);
        }
        return new AudioStreamWav
        {
            Data = data,
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = SampleRate,
            LoopMode = AudioStreamWav.LoopModeEnum.Forward,
            LoopEnd = samples,
        };
    }
}
