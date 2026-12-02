using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Acoustics;

internal sealed partial class ShoreAcoustics : Node3D, IEnvironmentPlayback
{
    private const float ClusterMeters = 16;
    private const float ClusterCooldown = 0.12f;
    private const float RemoteEnvironmentSeconds = 0.10f;
    private const float RemoteRealtimeSeconds = 0.075f;
    private const int ClusterCount = 4;
    private const int PendingCount = 16;
    private readonly record struct Hit(Vector2I Cell, Vector3 Point, float Strength, CoastalImpactKind Material);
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
    private AcousticCue _light, _heavy, _wash, _beach, _pile;
    private ScopedSceneNodes _remoteScope;
    private readonly Dictionary<Marker3D, AcousticCoastContact> _remote = new();
    private Ocean _ocean;
    private int _count, _sequence;
    private double _time;
    private bool _paused;
    private float _rate = 1, _remoteElapsed, _remoteWall;
    internal float Crowding { get; private set; }

    internal void Bind(Surf surf, ImmersionAudio audio, AcousticBank bank)
    {
        _surf = surf;
        _ocean = surf.GetParent<Ocean>();
        _audio = audio;
        _light = bank.Require("shore.rock.light");
        _heavy = bank.Require("shore.rock.heavy");
        _wash = bank.Require("shore.rock.backwash");
        _beach = bank.Require("shore.beach");
        _pile = bank.Require("shore.pile");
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
        AcousticCue cue = hit.Material switch
        {
            CoastalImpactKind.Beach => _beach,
            CoastalImpactKind.Pile => _pile,
            _ => hit.Strength >= 0.46f ? _heavy : _light
        };
        var point = ToGlobal(hit.Point);
        if (eye.DistanceTo(point) > cue.RangeMeters) return;
        (slot.Assigned, slot.Cell, slot.Next, slot.Strength) = (true, hit.Cell, _time + ClusterCooldown, hit.Strength);
        slot.BackwashAt = hit.Material == CoastalImpactKind.Rock ? _time + 0.43 : 0;
        Play(slot.Impact, cue, hit.Strength, point, hit.Material == CoastalImpactKind.Pile ? 1.42f : 1);
        if (hit.Strength >= 0.60f && cue.CaptionKey.Length > 0) _audio.CaptionKey(cue.CaptionKey, point);
    }

    private void UpdateBackwash(Cluster slot)
    {
        if (slot.BackwashAt == 0 || _time < slot.BackwashAt) return;
        slot.BackwashAt = 0;
        Play(slot.Backwash, _wash, slot.Strength, slot.Impact.GlobalPosition);
    }

    private void Play(AudioStreamPlayer3D voice, AcousticCue cue, float strength, Vector3 point, float pitch = 1)
    {
        voice.Stream = cue.Select(_sequence++);
        voice.GlobalPosition = point;
        voice.VolumeDb = cue.Level(strength);
        voice.MaxDistance = cue.RangeMeters;
        voice.PitchScale = pitch;
        _audio.Voices.Play(voice, AcousticVoiceClass.World);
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
