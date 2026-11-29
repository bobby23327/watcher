using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Acoustics;
using Response = RainAudioEmitter.Response;

public partial class RainSoundscape : Node3D, IEnvironmentPlayback
{
    private sealed record Source(RainAudioEmitter Voice, float Gain, RainWater Water)
    {
        internal bool Interior;
    }
    private const float RangeToGround = 6f;
    private const float UpdateSeconds = 0.12f;
    private const float AudibleSeaRadius = 8f;
    private static readonly Vector2[] SeaProbes = [Vector2.Zero, Vector2.Left, Vector2.Right, Vector2.Up, Vector2.Down];
    [Export] public Ocean Sea { get; set; }
    [Export] public Weather WeatherSource { get; set; }
    [Export] public ExposureField Exposure { get; set; }
    [Export] public SurfaceRain Rain { get; set; }
    [Export] public ImmersionAudio Output { get; set; }
    private readonly Dictionary<RainAudioEmitter, Source> _sources = new();
    private readonly List<Node> _scopes = new();
    private RayCast3D _groundRay;
    private CharacterBody3D _excludedActor;
    private Response? _ground;
    private float _groundGain, _elapsed;
    private bool _playback, _paused;

    public float EnvironmentRate
    {
        set
        {
            _paused = value == 0;
            foreach (var voice in _sources.Keys) Output.Voices.Pause(voice, _paused);
        }
    }

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Sea);
        ArgumentNullException.ThrowIfNull(WeatherSource);
        ArgumentNullException.ThrowIfNull(Exposure);
        ArgumentNullException.ThrowIfNull(Rain);
        ArgumentNullException.ThrowIfNull(Output);
        if (_groundRay == null)
        {
            _groundRay = new RayCast3D { Enabled = false, CollisionMask = uint.MaxValue, TargetPosition = Vector3.Down * RangeToGround };
            AddChild(_groundRay);
        }
        _playback = DisplayServer.GetName() != "headless";
        TrackScope(GetParent());
        GetTree().NodeAdded += Register;
        GetTree().NodeRemoved += Unregister;
    }

    internal void TrackScope(Node root)
    {
        _scopes.Add(root);
        foreach (var node in root.FindChildren("*", "AudioStreamPlayer3D", true, false)) Register(node);
    }

    private void Register(Node node)
    {
        if (node is not RainAudioEmitter voice || _sources.ContainsKey(voice)) return;
        if (!InScope(voice)) return;
        voice.Validate();
        voice.Bus = Output.AmbienceBus;
        voice.VolumeLinear = 0;
        voice.StreamPaused = _paused;
        voice.FollowAnchor();
        var water = voice.RainResponse is Response.Pool or Response.Drip ? Rain.TrackWater(voice) : null;
        _sources.Add(voice, new(voice, Mathf.DbToLinear(voice.FullRainGainDb), water));
    }

    private bool InScope(Node node)
    {
        foreach (var root in _scopes)
            if (ScopedSceneNodes.Contains(root, node)) return true;
        return false;
    }

    private void Unregister(Node node)
    {
        // The player has already left its process group when SceneTree emits NodeRemoved.
        if (node is RainAudioEmitter voice && _sources.Remove(voice)) Output.Voices.Detach(voice);
    }

    public override void _ExitTree()
    {
        GetTree().NodeAdded -= Register;
        GetTree().NodeRemoved -= Unregister;
        foreach (var voice in _sources.Keys) Output.Voices.Stop(voice);
        _sources.Clear();
        _scopes.Clear();
        RequestReady();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_paused) return;
        if ((_elapsed += (float)delta) < UpdateSeconds) return;
        var eye = GetViewport().GetCamera3D();
        if (eye != null) Mix(eye);
        else
            foreach (var source in _sources.Values)
            {
                source.Voice.VolumeLinear = 0;
                Output.Voices.Stop(source.Voice);
            }
        _elapsed = 0;
    }

    private void Mix(Camera3D eye)
    {
        Vector3 position = eye.GlobalPosition;
        bool inside = Exposure.Sample(position).Sheltered;
        float listenerRain = WeatherSource.RainRateAt(position);
        if (listenerRain > 0 && !inside && !Output.ListenerUnderwater) SampleGround(eye);
        else _ground = null;
        var (coverage, seaPosition) = listenerRain > 0 ? LocateSea(position) : default;
        foreach (var source in _sources.Values)
        {
            source.Voice.FollowAnchor();
            if (source.Voice.RainResponse == Response.Sea && coverage > 0) source.Voice.GlobalPosition = seaPosition;
            if (!source.Voice.IsActive) { SetGain(source, 0); continue; }
            var air = WeatherSource.SampleAt(source.Voice.GlobalPosition);
            float rate = Mathf.Sqrt(air.RainRate / 100f);
            float level = source.Voice.RainResponse switch {
                Response.Stone or Response.Timber or Response.Sand => source.Voice.RainResponse == _ground ? rate * _groundGain : 0,
                Response.Pool => rate * source.Water.Pool,
                Response.Drip => source.Water.Ground * source.Water.Ground,
                Response.Sea => rate * coverage,
                Response.Glass or Response.Roof => rate * source.Voice.RainIncidence(air),
                _ => rate
            };
            bool shell = source.Voice.RainResponse is Response.Glass or Response.Roof;
            if (inside && !shell) level *= 0.25f;
            SetInterior(source, shell && (inside || Output.ListenerRoom is AcousticRoom.Stone or AcousticRoom.Wood or AcousticRoom.Glass));
            if (position.DistanceSquaredTo(source.Voice.GlobalPosition) > Mathf.Pow(source.Voice.MaxDistance, 2)) level = 0;
            SetGain(source, level);
        }
    }

    private void SetInterior(Source source, bool interior)
    {
        if (source.Interior == interior) return;
        source.Interior = interior;
        source.Voice.Bus = interior ? Output.ShelterAmbienceBus : Output.AmbienceBus;
    }

    private (float Coverage, Vector3 Point) LocateSea(Vector3 eye)
    {
        Vector2 center = new(eye.X, eye.Z);
        Vector2 weighted = Vector2.Zero;
        float total = 0;
        foreach (var probe in SeaProbes)
        {
            Vector2 point = center + probe * AudibleSeaRadius;
            float water = Mathf.SmoothStep(0, 1f, Sea.MeanDepthAt(point));
            weighted += point * water;
            total += water;
        }
        if (total == 0) return default;
        Vector2 patch = weighted / total;
        return (total / SeaProbes.Length, new Vector3(patch.X, Sea.SampleHeight(patch), patch.Y));
    }

    private void SampleGround(Camera3D eye)
    {
        var start = eye.GlobalPosition;
        SetRayExclusion(eye);
        _groundRay.GlobalTransform = new Transform3D(Basis.Identity, start);
        _groundRay.ForceRaycastUpdate();
        _ground = null;
        if (!_groundRay.IsColliding()) return;
        Vector3 point = _groundRay.GetCollisionPoint();
        if (point.Y < Sea.SampleHeight(new Vector2(point.X, point.Z))) return;
        var support = SurfaceHit.FromCollider((Node)_groundRay.GetCollider(), _groundRay.GetColliderShape());
        _ground = GroundSurface.AcousticsAt(support.MaterialSource) switch {
            SurfaceAcoustics.Wood => Response.Timber, SurfaceAcoustics.Sand => Response.Sand, SurfaceAcoustics.Stone => Response.Stone,
            _ => throw new InvalidOperationException("Unknown ground acoustics.")
        };
        _groundGain = 1f - Mathf.SmoothStep(2, RangeToGround, start.DistanceTo(point));
        foreach (var source in _sources.Values)
            if (source.Voice.RainResponse == _ground) source.Voice.GlobalPosition = point;
    }

    private void SetRayExclusion(Node eye)
    {
        var node = eye.GetParent();
        while (node != null && node is not CharacterBody3D) node = node.GetParent();
        var actor = (CharacterBody3D)node;
        if (ReferenceEquals(actor, _excludedActor)) return;
        _groundRay.ClearExceptions();
        _excludedActor = actor;
        if (actor != null) _groundRay.AddException(actor);
    }

    private void SetGain(Source source, float level)
    {
        var voice = source.Voice;
        float gain = Mathf.Lerp(voice.VolumeLinear, source.Gain * level, 1f - Mathf.Exp(-7f * _elapsed));
        voice.VolumeLinear = gain < 0.0005f ? 0 : gain;
        if (!_playback) return;
        if (voice.VolumeLinear == 0) Output.Voices.Stop(voice);
        else if (!voice.Playing)
            Output.Voices.Play(voice, AcousticVoiceClass.World, loop: true, offset: (float)(GD.Randf() * voice.Stream.GetLength()));
    }
}
