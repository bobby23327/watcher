#nullable enable

using System;
using System.Collections.Generic;
using Godot;
using Watcher.Domain.Acoustics;

internal sealed class AcousticVoices
{
    private const int VirtualCapacity = 512;
    private const int MixerBlockFrames = 512;
    private const double MicrosecondsPerSecond = 1_000_000;
    private const double StartGraceMicroseconds = 100_000;
    private const float AttenuationEpsilon = 0.00001f;

    private readonly Slot[] _slots = new Slot[AcousticVoicePolicy.Capacity];
    private readonly AcousticVoiceScore[] _scores = new AcousticVoiceScore[AcousticVoicePolicy.Capacity];
    private readonly Dictionary<Node, LoopPhase> _virtual = new(VirtualCapacity, ReferenceEqualityComparer.Instance);
    private Vector3? _listener;
    private long _sequence;

    internal int ActiveCount { get; private set; }
    internal int VirtualCount => _virtual.Count;
    internal int Dropped { get; private set; }
    internal int Evicted { get; private set; }
    internal int Peak { get; private set; }

    private struct Slot
    {
        internal Node? Owner;
        internal AudioStream? Stream;
        internal AcousticVoiceScore Score;
        internal LoopPhase? Loop;
        internal float Offset;
        internal double RetiredAt;
        internal double StartedAt;
        internal bool Paused;
    }

    private readonly record struct LoopPhase(AudioStream Stream, double Begin, double End, double Position,
        double Timestamp, float Pitch, bool Paused)
    {
        internal float At(double now)
        {
            double position = Position + (Paused ? 0 : (now - Timestamp) * Pitch / MicrosecondsPerSecond);
            return (float)(position < End ? position : Begin + (position - Begin) % (End - Begin));
        }

        internal LoopPhase WithRate(double now, float pitch, bool paused) =>
            this with { Position = At(now), Timestamp = now, Pitch = pitch, Paused = paused };
    }

    internal bool Play(AudioStreamPlayer voice, AcousticVoiceClass group, bool loop = false, float offset = 0) =>
        Admit(voice, group, loop, offset);

    internal bool Play(AudioStreamPlayer3D voice, AcousticVoiceClass group, bool loop = false, float offset = 0) =>
        Admit(voice, group, loop, offset);

    private bool Admit(Node voice, AcousticVoiceClass group, bool loop, float offset)
    {
        if (!IsLive(voice)) throw new ArgumentException("Audio playback requires a live scene node.", nameof(voice));
        if (offset < 0 || !float.IsFinite(offset)) throw new ArgumentOutOfRangeException(nameof(offset));
        var player = new Player(voice);
        var stream = player.Stream ?? throw new InvalidOperationException("Audio playback requires an assigned stream.");
        double now = Time.GetTicksUsec();
        int slot = Find(voice);
        if (slot >= 0 && ContinueExisting(slot, stream, loop, now)) return true;
        if (slot < 0 && player.Active) throw new InvalidOperationException("The player started outside this voice budget.");

        var score = new AcousticVoiceScore(group, HeardDb(voice), _sequence++);
        LoopPhase? phase = loop ? DesiredLoop(voice, player, stream, offset, now) : null;
        if (slot < 0 && score.LoudnessDb != float.NegativeInfinity) slot = SelectSlot(score);
        if (slot < 0)
        {
            if (phase is not { } continuation || !Remember(voice, continuation)) Dropped++;
            return false;
        }

        Assign(slot, voice, stream, score, phase, offset, now);
        return true;
    }

    private bool ContinueExisting(int index, AudioStream stream, bool loop, double now)
    {
        ref Slot slot = ref _slots[index];
        return ReferenceEquals(slot.Stream, stream) && (slot.RetiredAt > 0 || slot.StartedAt == 0 || loop && slot.Loop.HasValue &&
            (slot.Paused || new Player(slot.Owner!).Active || now - slot.StartedAt < StartGraceMicroseconds));
    }

    private int SelectSlot(AcousticVoiceScore score)
    {
        for (int i = 0; i < ActiveCount; i++)
            if (_slots[i].Owner == null) return i;
        return AcousticVoicePolicy.Admit(_scores.AsSpan(0, ActiveCount), score);
    }

    private void Assign(int index, Node voice, AudioStream stream, AcousticVoiceScore score, LoopPhase? phase, float offset, double now)
    {
        ref Slot slot = ref _slots[index];
        if (index == ActiveCount) ActiveCount++;
        else if (slot.Owner is { } victim)
        {
            if (!ReferenceEquals(voice, victim))
            {
                Virtualize(slot, now);
                Evicted++;
            }
            Retire(ref slot);
        }

        slot = new Slot { Owner = voice, Stream = stream, Score = score, Loop = phase, Offset = offset,
            RetiredAt = slot.RetiredAt, Paused = phase?.Paused ?? false };
        _scores[index] = score;
        _virtual.Remove(voice);
        Peak = Math.Max(Peak, ActiveCount);
        if (slot.RetiredAt == 0 && !slot.Paused) Start(ref slot, now);
    }

    internal void Update(Vector3? listener)
    {
        _listener = listener;
        double now = Time.GetTicksUsec();
        double mixedPast = double.NegativeInfinity;
        for (int i = ActiveCount - 1; i >= 0; i--)
        {
            if (_slots[i].RetiredAt > 0 && double.IsNegativeInfinity(mixedPast)) mixedPast = MixedPast(now);
            UpdateSlot(i, now, mixedPast);
        }
        foreach (var pair in _virtual)
            if (!IsLive(pair.Key)) _virtual.Remove(pair.Key);
    }

    private void UpdateSlot(int index, double now, double mixedPast)
    {
        ref Slot slot = ref _slots[index];
        if (slot.RetiredAt > mixedPast && slot.RetiredAt != 0) return;
        if (slot.Owner is not { } owner || !IsLive(owner))
        {
            if (slot.RetiredAt == 0 && slot.StartedAt > 0) Retire(ref slot);
            else Remove(index);
            return;
        }

        float loudness = HeardDb(owner);
        _scores[index] = new(slot.Score.Class, loudness, slot.Score.Sequence);
        if (ApplyInaudibility(ref slot, loudness, now)) return;
        if (slot.RetiredAt > 0 || slot.StartedAt == 0)
        {
            StartWaiting(index, now);
            return;
        }
        var player = new Player(owner);
        if (slot.Paused && !player.Paused) player.SetPaused(true);
        if (!slot.Paused && !player.Active && now - slot.StartedAt >= StartGraceMicroseconds) Remove(index);
    }

    private void StartWaiting(int index, double now)
    {
        ref Slot slot = ref _slots[index];
        var owner = slot.Owner!;
        if (!ReferenceEquals(new Player(owner).Stream, slot.Stream)) Remove(index);
        else if (!slot.Paused && owner.CanProcess()) Start(ref slot, now);
    }

    private bool ApplyInaudibility(ref Slot slot, float loudness, double now)
    {
        if (loudness != float.NegativeInfinity) return false;
        Virtualize(slot, now);
        Retire(ref slot);
        return true;
    }

    private static double MixedPast(double sampleStart)
    {
        // Stop leaves a ramp for the mixer. Allow for a block still cached by the driver after Stop.
        double latency = AudioServer.GetTimeSinceLastMix() + MixerBlockFrames / (double)AudioServer.GetMixRate();
        return sampleStart - latency * MicrosecondsPerSecond;
    }

    private static void Retire(ref Slot slot, bool stopPlayer = true)
    {
        double retiredAt = slot.RetiredAt;
        if (retiredAt == 0 && slot.StartedAt > 0)
        {
            if (stopPlayer && IsLive(slot.Owner)) new Player(slot.Owner!).Stop();
            retiredAt = Time.GetTicksUsec();
        }
        slot = new Slot { RetiredAt = retiredAt };
    }

    private static void Start(ref Slot slot, double now)
    {
        var player = new Player(slot.Owner!);
        player.Start(slot.Loop?.At(now) ?? slot.Offset);
        slot.StartedAt = now;
        slot.RetiredAt = 0;
    }

    internal void Stop(Node voice) => Release(voice, stopPlayer: true);

    // On NodeRemoved, Godot has already removed the player from its process group.
    internal void Detach(Node voice) => Release(voice, stopPlayer: false);

    private void Release(Node voice, bool stopPlayer)
    {
        _virtual.Remove(voice);
        int index = Find(voice);
        if (index < 0) return;
        Retire(ref _slots[index], stopPlayer);
        if (_slots[index].RetiredAt == 0) Remove(index);
    }

    internal void Pause(Node voice, bool paused)
    {
        if (!GodotObject.IsInstanceValid(voice)) return;
        double now = Time.GetTicksUsec();
        var player = new Player(voice);
        if (_virtual.TryGetValue(voice, out var phase)) _virtual[voice] = phase.WithRate(now, player.Pitch, paused);
        int index = Find(voice);
        if (index >= 0)
        {
            ref Slot slot = ref _slots[index];
            slot.Paused = paused;
            if (slot.Loop is { } loop) slot.Loop = loop.WithRate(now, player.Pitch, paused);
        }
        player.SetPaused(paused);
    }

    internal void Clear()
    {
        for (int i = 0; i < ActiveCount; i++)
            if (GodotObject.IsInstanceValid(_slots[i].Owner)) new Player(_slots[i].Owner!).Stop();
        Array.Clear(_slots);
        Array.Clear(_scores);
        _virtual.Clear();
        _sequence = 0;
        _listener = null;
        ActiveCount = Peak = Dropped = Evicted = 0;
    }

    private LoopPhase DesiredLoop(Node owner, Player player, AudioStream stream, float offset, double now)
    {
        if (_virtual.TryGetValue(owner, out var phase) && ReferenceEquals(phase.Stream, stream))
            return phase.WithRate(now, player.Pitch, phase.Paused);

        double length = stream.GetLength();
        (double begin, double end) = stream switch
        {
            AudioStreamWav wav when wav.LoopEnd > wav.LoopBegin =>
                ((double)wav.LoopBegin / wav.MixRate, (double)wav.LoopEnd / wav.MixRate),
            AudioStreamOggVorbis ogg when ogg.Loop => (ogg.LoopOffset, length),
            AudioStreamMP3 mp3 when mp3.Loop => (mp3.LoopOffset, length),
            _ => (0, length)
        };
        if (!(begin >= 0 && end > begin && double.IsFinite(end)))
            throw new InvalidOperationException("Virtual looping requires a finite loop interval.");
        return new(stream, begin, end, offset, now, player.Pitch, player.Paused);
    }

    private void Virtualize(in Slot slot, double now)
    {
        if (slot.Loop is not { } loop || slot.Owner is not { } owner || !IsLive(owner)) return;
        var player = new Player(owner);
        var phase = slot.StartedAt > 0 && player.Active
            ? loop with { Position = player.Position, Timestamp = now, Pitch = player.Pitch, Paused = slot.Paused || player.Paused }
            : loop.WithRate(now, player.Pitch, slot.Paused);
        if (!Remember(owner, phase)) Dropped++;
    }

    private bool Remember(Node owner, LoopPhase phase)
    {
        if (_virtual.Count == VirtualCapacity && !_virtual.ContainsKey(owner)) return false;
        _virtual[owner] = phase;
        return true;
    }

    private int Find(Node voice)
    {
        for (int i = 0; i < ActiveCount; i++)
            if (ReferenceEquals(_slots[i].Owner, voice)) return i;
        return -1;
    }

    private void Remove(int index)
    {
        int last = --ActiveCount;
        _slots[index] = _slots[last];
        _scores[index] = _scores[last];
        _slots[last] = default;
    }

    private static bool IsLive(Node? voice) => GodotObject.IsInstanceValid(voice) && voice!.IsInsideTree();

    private float HeardDb(Node voice)
    {
        if (voice is AudioStreamPlayer flat) return flat.VolumeDb;
        var player = (AudioStreamPlayer3D)voice;
        if (_listener is not { } listener) return player.VolumeDb;
        float distance = listener.DistanceTo(player.GlobalPosition);
        float limit = player.MaxDistance;
        if (limit > 0 && distance >= limit) return float.NegativeInfinity;

        float units = distance / player.UnitSize;
        float attenuation = player.AttenuationModel switch
        {
            AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance => -20 * MathF.Log10(units + AttenuationEpsilon),
            AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance => -20 * MathF.Log10(units * units + AttenuationEpsilon),
            AudioStreamPlayer3D.AttenuationModelEnum.Logarithmic => -20 * MathF.Log(units + AttenuationEpsilon),
            _ => 0
        };
        float distanceCutoff = limit > 0 ? 20 * MathF.Log10(1 - distance / limit) : 0;
        return Math.Min(player.MaxDb, player.VolumeDb + attenuation) + distanceCutoff;
    }

    private readonly record struct Player(Node Owner)
    {
        private AudioStreamPlayer? Flat => Owner as AudioStreamPlayer;
        private AudioStreamPlayer3D Spatial => (AudioStreamPlayer3D)Owner;
        internal AudioStream? Stream => Flat is { } flat ? flat.Stream : Spatial.Stream;
        internal bool Active => Flat is { } flat ? flat.Playing || flat.HasStreamPlayback() : Spatial.Playing || Spatial.HasStreamPlayback();
        internal bool Paused => Flat is { } flat ? flat.StreamPaused : Spatial.StreamPaused;
        internal float Pitch => Flat is { } flat ? flat.PitchScale : Spatial.PitchScale;
        internal float Position => Flat is { } flat ? flat.GetPlaybackPosition() : Spatial.GetPlaybackPosition();

        internal void Start(float offset)
        {
            if (Flat is { } flat)
            {
                flat.PlaybackType = AudioServer.PlaybackType.Stream;
                flat.MaxPolyphony = 1;
                flat.Play(offset);
            }
            else
            {
                Spatial.PlaybackType = AudioServer.PlaybackType.Stream;
                Spatial.MaxPolyphony = 1;
                Spatial.Play(offset);
            }
        }

        internal void SetPaused(bool paused)
        {
            if (Flat is { } flat) flat.StreamPaused = paused;
            else Spatial.StreamPaused = paused;
        }

        internal void Stop()
        {
            if (Flat is { } flat) flat.Stop();
            else Spatial.Stop();
        }
    }
}
