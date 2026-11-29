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
    private const float StressUpdateSeconds = 0.32f;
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
    private Rid _groundCollider;
    private int _groundShape;
    private GroundSurface _groundMaterial;
    private Response? _ground;
    private float _groundGain, _elapsed, _updateInterval = UpdateSeconds;
    private bool _playback, _paused;

    public float EnvironmentRate
    {
        set
        {
            _paused = value == 0;
            _updateInterval = value >= AcousticPlayback.StressRate ? StressUpdateSeconds : UpdateSeconds;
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
        _playback = AcousticPlayback.Enabled;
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
        _groundCollider = default;
        _groundMaterial = null;
        RequestReady();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_paused) return;
        if ((_elapsed += (float)delta) < _updateInterval) return;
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
        var listenerWeather = WeatherSource.SampleAt(position);
        float offshoreAccess = Exposure.OffshoreRainAccess(position, listenerWeather);
        float listenerRain = listenerWeather.RainRate;
        if (listenerRain > 0 && !inside && !Output.ListenerUnderwater) SampleGround(eye);
        else _ground = null;
        var (coverage, seaPosition) = listenerRain > 0 ? LocateSea(position) : default;
        float blend = 1f - Mathf.Exp(-7f * _elapsed);
        foreach (var source in _sources.Values)
            MixSource(source, position, inside, coverage, seaPosition, blend, offshoreAccess);
    }

    private void MixSource(Source source, Vector3 listener, bool inside, float coverage, Vector3 sea, float blend, float offshoreAccess)
    {
        var voice = source.Voice;
        voice.FollowAnchor();
        if (voice.RainResponse == Response.Sea && coverage > 0) voice.GlobalPosition = sea;
        var position = voice.GlobalPosition;
        float range = voice.MaxDistance;
        if (listener.DistanceSquaredTo(position) > range * range || !voice.IsActive)
        {
            SetGain(source, 0, blend);
            return;
        }
        var air = WeatherSource.SampleAt(position);
        float level = SourceLevel(source, air, coverage);
        bool shell = voice.RainResponse is Response.Glass or Response.Roof;
        if (!shell) level *= inside ? 0.25f : Mathf.Lerp(0.2f, 1f, offshoreAccess);
        SetInterior(source, shell && (inside || Output.ListenerRoom is AcousticRoom.Stone or AcousticRoom.Wood or AcousticRoom.Glass));
        SetGain(source, level, blend);
    }

    private float SourceLevel(Source source, AirConditions air, float coverage)
    {
        var voice = source.Voice;
        float rate = Mathf.Sqrt(air.RainRate / 100f);
        return voice.RainResponse switch
        {
            Response.Stone or Response.Timber or Response.Sand => voice.RainResponse == _ground ? rate * _groundGain : 0,
            Response.Pool => rate * source.Water.Pool,
            Response.Drip => source.Water.Ground * source.Water.Ground,
            Response.Sea => rate * coverage,
            Response.Glass or Response.Roof => rate * voice.RainIncidence(air),
            _ => rate
        };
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
        _ground = SampleGroundMaterial() switch {
            SurfaceAcoustics.Wood => Response.Timber, SurfaceAcoustics.Sand => Response.Sand, SurfaceAcoustics.Stone => Response.Stone,
            _ => throw new InvalidOperationException("Unknown ground acoustics.")
        };
        _groundGain = 1f - Mathf.SmoothStep(2, RangeToGround, start.DistanceTo(point));
        foreach (var source in _sources.Values)
            if (source.Voice.RainResponse == _ground) source.Voice.GlobalPosition = point;
    }

    private SurfaceAcoustics SampleGroundMaterial()
    {
        Rid collider = _groundRay.GetColliderRid();
        int shape = _groundRay.GetColliderShape();
        if (collider != _groundCollider || shape != _groundShape)
        {
            // Authored material metadata needs a Variant walk only when the probe changes support.
            var support = SurfaceHit.FromCollider((Node)_groundRay.GetCollider(), shape);
            _groundMaterial = GroundSurface.MaterialAt(support.MaterialSource);
            (_groundCollider, _groundShape) = (collider, shape);
        }
        return _groundMaterial?.Acoustics ?? SurfaceAcoustics.Stone;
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

    private void SetGain(Source source, float level, float blend)
    {
        var voice = source.Voice;
        float prior = voice.VolumeLinear;
        float gain = Mathf.Lerp(prior, source.Gain * level, blend);
        if (gain < 0.0005f) gain = 0;
        if (gain != prior) voice.VolumeLinear = gain;
        if (!_playback) return;
        if (gain == 0) Output.Voices.Stop(voice);
        else if (!voice.Playing)
            Output.Voices.Play(voice, AcousticVoiceClass.World, loop: true, offset: (float)(GD.Randf() * voice.Stream.GetLength()));
    }
}
