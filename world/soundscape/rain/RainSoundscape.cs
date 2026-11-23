using Godot;
using System;
using System.Collections.Generic;

public partial class RainSoundscape : Node3D, IEnvironmentPlayback
{
    private enum Sound { Stone, Timber, Sand, Canvas, Needles, Puddle, Drip, Glass, Gutter }
    private sealed record Source(AudioStreamPlayer3D Voice, Sound Sound, float Gain);
    private const float RangeToGround = 6f;
    private const float UpdateSeconds = 0.12f;
    private readonly List<Source> _sources = new();
    private WatchStation _station;
    private SurfaceRain _rain;
    private ImmersionAudio _mix;
    private Sound? _ground;
    private float _groundGain;
    private float _elapsed;
    private bool _playback;
    private bool _paused;
    public float EnvironmentRate
    {
        set
        {
            _paused = value == 0;
            foreach (var source in _sources) source.Voice.StreamPaused = _paused;
        }
    }

    public override void _Ready()
    {
        _station = GetParent<WatchStation>();
        _mix = _station.GetNode<ImmersionAudio>("Soundscape/Immersion");
        _rain = _station.GetNode<SurfaceRain>("SurfaceRain");
        _playback = DisplayServer.GetName() != "headless";
        foreach (var sound in new[] { Sound.Stone, Sound.Timber, Sound.Sand })
            AddVoice(sound, Vector3.Zero, -8, 9);
        SiteVoice(Sound.Gutter, "Harbour/DieselStation", new Vector3(2.9f, 2.75f, 0), -14, 18);
        SiteVoice(Sound.Canvas, "Harbour/DieselStation/Clothesline", new Vector3(-3.9f, 0.55f, -0.6f), -6, 7);
        SiteVoice(Sound.Glass, "LighthouseSite/Lighthouse", new Vector3(0, 14.1f, 3.36f), -12, 9);
        foreach (var path in new[] { "LighthouseSite/PorchPuddle", "OuterLandingPuddle" })
            SiteVoice(Sound.Puddle, path, Vector3.Zero, -8, 6);
        foreach (Node3D site in _station.GetNode("BasaltIsland/Woodland/PineSites").GetChildren())
        {
            var pine = site.GetNode<Node3D>("Pine");
            if (!pine.Visible) continue;
            AddVoice(Sound.Needles, pine.ToGlobal(Vector3.Up * 2.5f), -9, 10);
            AddVoice(Sound.Drip, pine.ToGlobal(Vector3.Up), -10, 6);
        }
    }

    private void SiteVoice(Sound sound, NodePath path, Vector3 offset, float gainDb, float range)
        => AddVoice(sound, _station.GetNode<Node3D>(path).ToGlobal(offset), gainDb, range);

    private void AddVoice(Sound sound, Vector3 world, float gainDb, float range)
    {
        string name = sound.ToString().ToLowerInvariant();
        string extension = sound == Sound.Gutter ? "mp3" : "wav";
        var clip = GD.Load<AudioStream>($"res://world/soundscape/rain/{name}.{extension}")
            ?? throw new InvalidOperationException($"Missing rain recording for {sound}.");
        var voice = new AudioStreamPlayer3D { Name = sound.ToString(), Stream = clip, Bus = _mix.ExteriorBus,
            UnitSize = 2, MaxDistance = range, VolumeLinear = 0 };
        AddChild(voice, true);
        voice.GlobalPosition = world;
        _sources.Add(new Source(voice, sound, Mathf.DbToLinear(gainDb)));
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_paused) return;
        if ((_elapsed += (float)delta) < UpdateSeconds) return;
        var eye = GetViewport().GetCamera3D();
        if (eye != null) Mix(eye);
        else
            foreach (var source in _sources)
            {
                source.Voice.VolumeLinear = 0;
                source.Voice.Stop();
            }
        _elapsed = 0;
    }

    private void Mix(Camera3D eye)
    {
        var air = _station.Ocean.Conditions;
        float rate = Mathf.Sqrt(air.RainRate / 100f);
        Vector3 position = eye.GlobalPosition;
        bool inside = _station.Shelter.Encloses(position);
        if (rate > 0 && !inside && !_mix.ListenerUnderwater) SampleGround(eye);
        else _ground = null;
        foreach (var source in _sources)
        {
            float level = source.Sound switch {
                Sound.Stone or Sound.Timber or Sound.Sand => source.Sound == _ground ? rate * _groundGain : 0,
                Sound.Puddle => rate * _rain.Water.Pool,
                Sound.Drip => _rain.Water.Ground * _rain.Water.Ground,
                Sound.Glass => rate * (0.28f + 0.72f * Mathf.Clamp(air.WindSpeed / 18f, 0, 1)),
                _ => rate
            };
            if (inside && source.Sound != Sound.Glass) level *= 0.25f;
            if (position.DistanceSquaredTo(source.Voice.GlobalPosition) > Mathf.Pow(source.Voice.MaxDistance, 2)) level = 0;
            SetGain(source, level);
        }
    }

    private void SampleGround(Camera3D eye)
    {
        var start = eye.GlobalPosition;
        var query = PhysicsRayQueryParameters3D.Create(start, start + Vector3.Down * RangeToGround);
        for (Node node = eye.GetParent(); node != null; node = node.GetParent())
            if (node is CharacterBody3D actor) { query.Exclude = new() { actor.GetRid() }; break; }
        var hit = eye.GetWorld3D().DirectSpaceState.IntersectRay(query);
        _ground = null;
        if (hit.Count == 0) return;
        Vector3 point = (Vector3)hit["position"];
        if (point.Y < _station.SeaHeightAt(new Vector2(point.X, point.Z))) return;
        _ground = Footsteps.Classify((Node)hit["collider"]) switch {
            Footsteps.Surface.Wood => Sound.Timber, Footsteps.Surface.Sand => Sound.Sand, _ => Sound.Stone
        };
        _groundGain = 1f - Mathf.SmoothStep(2, RangeToGround, start.DistanceTo(point));
        foreach (var source in _sources)
            if (source.Sound == _ground) source.Voice.GlobalPosition = point;
    }

    private void SetGain(Source source, float level)
    {
        var voice = source.Voice;
        float gain = Mathf.Lerp(voice.VolumeLinear, source.Gain * level, 1f - Mathf.Exp(-7f * _elapsed));
        voice.VolumeLinear = gain < 0.0005f ? 0 : gain;
        if (!_playback) return;
        if (voice.VolumeLinear == 0) { if (voice.Playing) voice.Stop(); }
        else if (!voice.Playing)
            voice.Play((float)(GD.Randf() * voice.Stream.GetLength()));
    }
}
