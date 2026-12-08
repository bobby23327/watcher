using Godot;
using System.Collections.Generic;
using Watcher.Domain.Acoustics;

internal sealed partial class ShoreAcoustics : Node3D, IEnvironmentPlayback
{
    private const float ClusterMeters = 16;
    private const float ClusterCooldown = 0.12f;
    private const float RemoteEnvironmentSeconds = 0.10f;
    private const float RemoteRealtimeSeconds = 0.075f;
    private const float HeavyImpactStrength = 0.46f;
    private const float PitchVariation = 0.06f;
    private const uint PitchStepPairs = 128;
    private const int ClusterCount = 4;
    private const int PendingCount = 16;
    private readonly record struct Hit(Vector2I Cell, Vector3 Point, float Strength, CoastalImpactKind Material);
    private struct CuePlayback(AcousticCue cue)
    {
        internal readonly AcousticCue Cue = cue;
        private int _clipSequence;

        internal AudioStream NextClip() => Cue.Select(unchecked(_clipSequence++));
    }

    private sealed class Cluster(AudioStreamPlayer3D impact, AudioStreamPlayer3D backwash)
    {
        internal readonly AudioStreamPlayer3D Impact = impact, Backwash = backwash;
        internal Vector2I Cell;
        internal bool Assigned;
        internal double Next, BackwashAt;
        internal float Strength;
    }

    private readonly Hit[] _hits = new Hit[PendingCount];
    private readonly Cluster[] _voices = new Cluster[ClusterCount];
    private Surf _surf;
    private ImmersionAudio _audio;
    private CuePlayback _light, _heavy, _wash, _beach, _pile;
    private ScopedSceneNodes _remoteScope;
    private readonly Dictionary<Marker3D, AcousticCoastContact> _remote = new();
    private Ocean _ocean;
    private int _count;
    private uint _sequence;
    private double _time;
    private bool _paused;
    private float _rate = 1, _remoteElapsed, _remoteWall;
    internal float Crowding { get; private set; }

    internal void Bind(Surf surf, ImmersionAudio audio, AcousticBank bank)
    {
        _surf = surf;
        _ocean = surf.GetParent<Ocean>();
        _audio = audio;
        _light = new(bank.Require("shore.rock.light"));
        _heavy = new(bank.Require("shore.rock.heavy"));
        _wash = new(bank.Require("shore.rock.backwash"));
        _beach = new(bank.Require("shore.beach"));
        _pile = new(bank.Require("shore.pile"));
        for (int i = 0; i < _voices.Length; i++) _voices[i] = new Cluster(CreateVoice(), CreateVoice());
        _surf.ShoreSoundContact += Record;
    }

    internal void TrackRemote(Node root) => _remoteScope = new(root,
        node => node is Marker3D && node.HasMeta(AcousticCoastContact.MaterialKey), RegisterRemote,
        node => _remote.Remove((Marker3D)node));

    private void RegisterRemote(Node node)
    {
        var marker = (Marker3D)node;
        _remote.Add(marker, AcousticCoastContact.Read(marker));
    }

    public override void _EnterTree()
    {
        if (_surf != null) _surf.ShoreSoundContact += Record;
    }

    private AudioStreamPlayer3D CreateVoice()
    {
        var voice = new AudioStreamPlayer3D { Bus = _audio.WorldEffectsBus, UnitSize = 12, MaxDb = 0, MaxPolyphony = 1 };
        AddChild(voice);
        return voice;
    }

    public float EnvironmentRate
    {
        set
        {
            _rate = value;
            _paused = value == 0;
            if (_paused) _count = 0;
            foreach (var voice in _voices)
            {
                if (voice == null) continue;
                _audio.Voices.Pause(voice.Impact, _paused);
                _audio.Voices.Pause(voice.Backwash, _paused);
            }
        }
    }

    internal void Record(Vector3 point, float speed, CoastalImpactKind material)
    {
        if (_paused) return;
        point = ToLocal(point);
        var cell = new Vector2I(Mathf.FloorToInt(point.X / ClusterMeters), Mathf.FloorToInt(point.Z / ClusterMeters));
        var hit = new Hit(cell, point, Mathf.SmoothStep(3.4f, 9f, speed), material);
        int weakest = 0;
        for (int i = 0; i < _count; i++)
        {
            if (_hits[i].Cell == cell) { KeepStronger(i, hit); return; }
            if (_hits[i].Strength < _hits[weakest].Strength) weakest = i;
        }
        if (_count < _hits.Length) _hits[_count++] = hit;
        else KeepStronger(weakest, hit);
    }

    private void KeepStronger(int index, Hit hit)
    {
        Crowding = Mathf.Min(1, Crowding + Mathf.Min(hit.Strength, _hits[index].Strength) * 0.08f);
        if (hit.Strength > _hits[index].Strength) _hits[index] = hit;
    }

    public override void _Process(double delta)
    {
        if (_paused) return;
        _time += delta;
        Crowding *= Mathf.Exp(-2f * (float)delta);
        var eye = GetViewport().GetCamera3D();
        if (eye != null)
        {
            var position = eye.GetCameraTransform().Origin;
            SampleRemote((float)delta, position);
            Dispatch(position);
        }
        _count = 0;
        foreach (var cluster in _voices) UpdateBackwash(cluster);
    }

    private void SampleRemote(float delta, Vector3 eye)
    {
        if (_remoteScope == null) return;
        _remoteElapsed += delta * _rate;
        _remoteWall += delta;
        if (_remoteElapsed < RemoteEnvironmentSeconds || _remoteWall < RemoteRealtimeSeconds) return;
        _remoteScope.Flush();
        foreach (var contact in _remote.Values) contact.Sample(_ocean, this, eye, _remoteElapsed);
        _remoteElapsed = _remoteWall = 0;
    }

    private void Dispatch(Vector3 eye)
    {
        for (int i = 0; i < ClusterCount && _count > 0; i++)
        {
            int best = 0;
            for (int n = 1; n < _count; n++)
                if (Score(_hits[n], eye) > Score(_hits[best], eye)) best = n;
            var hit = _hits[best];
            _hits[best] = _hits[--_count];
            var slot = FindSlot(hit.Cell);
            if (slot != null) PlayImpact(slot, hit, eye);
            else Crowding = Mathf.Min(1, Crowding + hit.Strength * 0.10f);
        }
    }

    private float Score(Hit hit, Vector3 eye) => hit.Strength / (1 + ToGlobal(hit.Point).DistanceSquaredTo(eye) / 400);

    private Cluster FindSlot(Vector2I cell)
    {
        Cluster free = null;
        foreach (var slot in _voices)
        {
            bool available = _time >= slot.Next && slot.BackwashAt == 0 && !slot.Impact.Playing && !slot.Backwash.Playing;
            if (slot.Assigned && slot.Cell == cell) return available ? slot : null;
            if (free == null && available) free = slot;
        }
        return free;
    }

    private void PlayImpact(Cluster slot, Hit hit, Vector3 eye)
    {
        ref var playback = ref ImpactCue(hit);
        var cue = playback.Cue;
        var point = ToGlobal(hit.Point);
        if (eye.DistanceTo(point) > cue.RangeMeters || !Play(slot.Impact, ref playback, hit.Strength, point, hit.Cell)) return;
        (slot.Assigned, slot.Cell, slot.Next, slot.Strength) = (true, hit.Cell, _time + ClusterCooldown, hit.Strength);
        slot.BackwashAt = hit.Material == CoastalImpactKind.Rock ? _time + 0.43 : 0;
        if (hit.Strength >= 0.60f && cue.CaptionKey.Length > 0) _audio.CaptionKey(cue.CaptionKey, point);
    }

    private ref CuePlayback ImpactCue(Hit hit)
    {
        if (hit.Material == CoastalImpactKind.Beach) return ref _beach;
        if (hit.Material == CoastalImpactKind.Pile) return ref _pile;
        if (hit.Strength >= HeavyImpactStrength) return ref _heavy;
        return ref _light;
    }

    private void UpdateBackwash(Cluster slot)
    {
        if (slot.BackwashAt == 0 || _time < slot.BackwashAt) return;
        slot.BackwashAt = 0;
        Play(slot.Backwash, ref _wash, slot.Strength, slot.Impact.GlobalPosition, slot.Cell);
    }

    private bool Play(AudioStreamPlayer3D voice, ref CuePlayback playback, float strength, Vector3 point, Vector2I cell, float pitch = 1f)
    {
        var cue = playback.Cue;
        voice.Stream = playback.NextClip();
        voice.GlobalPosition = point;
        voice.VolumeDb = cue.Level(strength);
        voice.MaxDistance = cue.RangeMeters;
        voice.PitchScale = VaryPitch(pitch, cell);
        return _audio.Voices.Play(voice, AcousticVoiceClass.World);
    }

    private float VaryPitch(float pitch, Vector2I cell)
    {
        uint sequence = unchecked(_sequence++);
        uint hash = unchecked(sequence ^ (uint)cell.X * 0x9e3779b1u ^ (uint)cell.Y * 0x85ebca77u);
        hash = unchecked((hash ^ (hash >> 16)) * 0x7feb352du);
        hash = unchecked((hash ^ (hash >> 15)) * 0x846ca68bu);
        hash ^= hash >> 16;
        // Interleave the pitch steps so adjacent events with the same base pitch cannot select the same step.
        uint step = (hash % PitchStepPairs) * 2 + (sequence & 1u);
        float offset = (2f * step + 1f) / (PitchStepPairs * 2) - 1f;
        return pitch * (1f + PitchVariation * offset);
    }

    public override void _ExitTree()
    {
        _remoteScope?.Dispose();
        _remoteScope = null;
        _remote.Clear();
        _count = 0;
        _remoteElapsed = _remoteWall = Crowding = 0;
        foreach (var cluster in _voices)
            if (cluster != null) cluster.BackwashAt = cluster.Next = 0;
        if (_surf != null) _surf.ShoreSoundContact -= Record;
    }
}
