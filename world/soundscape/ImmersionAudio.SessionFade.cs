#nullable enable
using Godot;
using System;
using System.Collections.Generic;

public partial class ImmersionAudio
{
    private const float SessionFadeSilenceDb = -80f;
    internal const float PauseFadeOutSeconds = 0.42f;
    internal const float PauseFadeInSeconds = 0.28f;
    internal const float DeathFadeOutSeconds = PauseFadeOutSeconds;
    internal const float WakeFadeInSeconds = 0.55f;

    private readonly AudioEffectAmplify _worldFade = new();
    private readonly AudioEffectAmplify _musicFade = new();
    private SessionAudioFader? _sessionFade;

    internal StringName WorldMixBus { get; private set; } = null!;
    internal SessionAudioFader SessionFade => _sessionFade ??= CreateSessionFader();

    private void CreateSessionFadeBuses()
    {
        _worldFade.VolumeDb = 0f;
        _musicFade.VolumeDb = 0f;
        WorldMixBus = AddBus("WorldMix", OutputBus, _worldFade);
    }

    private void AttachMusicSessionFade()
    {
        int musicIndex = AudioServer.GetBusIndex(MusicBus);
        if (musicIndex >= 0) AudioServer.AddBusEffect(musicIndex, _musicFade);
    }

    internal void BindSessionScope(Node scope) => SessionFade.BindScope(scope);

    private SessionAudioFader CreateSessionFader()
    {
        var fader = new SessionAudioFader { Name = "SessionAudioFader" };
        fader.Configure(this, _worldFade, _musicFade);
        AddChild(fader);
        return fader;
    }

    private void ReleaseSessionFade()
    {
        _sessionFade?.ReleaseScope();
        _worldFade.VolumeDb = 0f;
        _musicFade.VolumeDb = 0f;
        int worldMixIndex = WorldMixBus != null ? AudioServer.GetBusIndex(WorldMixBus) : -1;
        if (worldMixIndex >= 0) AudioServer.SetBusMute(worldMixIndex, false);
    }
}

internal sealed partial class SessionAudioFader : Node
{
    private const float SilenceDb = -80f;
    private const float MinLinearGain = 0.0001f;
    private const float LevelEpsilon = 0.0001f;

    private readonly record struct HeldPlayer(Node Player, ProcessModeEnum PreviousMode);

    private readonly HashSet<Node> _trackedPlayers = new(64, ReferenceEqualityComparer.Instance);
    private readonly List<HeldPlayer> _heldForFade = new(32);

    private ImmersionAudio _mix = null!;
    private AudioEffectAmplify _worldFade = null!;
    private AudioEffectAmplify _musicFade = null!;
    private Node? _scope;
    private SceneTree? _tree;
    private bool _treePaused;
    private bool _treePauseFadeNotified;
    private bool _defeatWorldMuted;
    private float _worldLevel = 1f;
    private float _musicLevel = 1f;
    private float _worldTarget = 1f;
    private float _musicTarget = 1f;
    private float _worldFadeSeconds = ImmersionAudio.PauseFadeOutSeconds;
    private float _musicFadeSeconds = ImmersionAudio.PauseFadeOutSeconds;

    internal event Action? TreePauseFadeCompleted;

    internal float WorldLevel => _worldLevel;
    internal float MusicLevel => _musicLevel;
    internal float WorldVolumeDb => _worldFade.VolumeDb;
    internal float MusicVolumeDb => _musicFade.VolumeDb;
    internal bool IsHoldingPausedPlayers => _heldForFade.Count > 0;
    internal bool IsTreePauseFading => _treePaused && (_worldLevel > 0f || _musicLevel > 0f);

    internal void Configure(ImmersionAudio mix, AudioEffectAmplify worldFade, AudioEffectAmplify musicFade)
    {
        _mix = mix ?? throw new ArgumentNullException(nameof(mix));
        _worldFade = worldFade ?? throw new ArgumentNullException(nameof(worldFade));
        _musicFade = musicFade ?? throw new ArgumentNullException(nameof(musicFade));
        ProcessMode = ProcessModeEnum.Always;
        SetProcess(false);
    }

    internal void BindScope(Node scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (!scope.IsInsideTree()) throw new InvalidOperationException("Session audio scope must be inside the scene tree.");
        ReleaseScope();
        _scope = scope;
        _tree = scope.GetTree();
        ScanInitialPlayers(scope);
        _tree.NodeAdded += OnNodeAdded;
        _tree.NodeRemoved += OnNodeRemoved;
    }

    internal void ReleaseScope()
    {
        RestoreHeldPlayers();
        if (_tree != null)
        {
            _tree.NodeAdded -= OnNodeAdded;
            _tree.NodeRemoved -= OnNodeRemoved;
            _tree = null;
        }
        _scope = null;
        _trackedPlayers.Clear();
        _treePaused = false;
        _treePauseFadeNotified = false;
        _defeatWorldMuted = false;
        _worldLevel = _worldTarget = 1f;
        _musicLevel = _musicTarget = 1f;
        ApplyBusGains();
        SetProcess(false);
    }

    /// <summary>
    /// Must be called immediately BEFORE SceneTree.Paused transitions false -> true so currently playing
    /// audio streams stay alive during the smooth fade-out and are paused cleanly once silent.
    /// </summary>
    internal void BeginTreePause()
    {
        if (_treePaused) return;
        _treePaused = true;
        _treePauseFadeNotified = false;
        HoldActivePlayersForFade();
        RefreshTargets(
            worldSeconds: ImmersionAudio.PauseFadeOutSeconds,
            musicSeconds: ImmersionAudio.PauseFadeOutSeconds);
        TryFinishTreePauseFade();
    }

    /// <summary>
    /// Must be called immediately AFTER SceneTree.Paused transitions true -> false so restoring
    /// ProcessMode on any mid-fade held players never triggers a spurious pause notification.
    /// </summary>
    internal void EndTreePause()
    {
        if (!_treePaused) return;
        _treePaused = false;
        _treePauseFadeNotified = false;
        RestoreHeldPlayers();
        RefreshTargets(
            worldSeconds: ImmersionAudio.PauseFadeInSeconds,
            musicSeconds: ImmersionAudio.PauseFadeInSeconds);
    }

    internal void SetDefeatWorldMuted(bool muted, float fadeSeconds)
    {
        if (!float.IsFinite(fadeSeconds) || fadeSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(fadeSeconds), fadeSeconds, "Fade duration must be finite and nonnegative.");
        if (_defeatWorldMuted == muted && !_treePaused) return;
        _defeatWorldMuted = muted;
        RefreshTargets(worldSeconds: fadeSeconds, musicSeconds: ImmersionAudio.PauseFadeInSeconds);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (dt <= 0f) return;
        _worldLevel = StepLevel(_worldLevel, _worldTarget, dt, _worldFadeSeconds);
        _musicLevel = StepLevel(_musicLevel, _musicTarget, dt, _musicFadeSeconds);
        ApplyBusGains();
        if (_treePaused) TryFinishTreePauseFade();
        UpdateProcessing();
    }

    private void RefreshTargets(float worldSeconds, float musicSeconds)
    {
        float nextWorld = (_treePaused || _defeatWorldMuted) ? 0f : 1f;
        float nextMusic = _treePaused ? 0f : 1f;
        if (nextWorld != _worldTarget || nextWorld != _worldLevel) _worldFadeSeconds = worldSeconds;
        if (nextMusic != _musicTarget || nextMusic != _musicLevel) _musicFadeSeconds = musicSeconds;
        _worldTarget = nextWorld;
        _musicTarget = nextMusic;
        if (_worldFadeSeconds <= 0f) _worldLevel = _worldTarget;
        if (_musicFadeSeconds <= 0f) _musicLevel = _musicTarget;
        ApplyBusGains();
        UpdateProcessing();
    }

    private void TryFinishTreePauseFade()
    {
        if (!_treePaused || _treePauseFadeNotified || _worldLevel > 0f || _musicLevel > 0f) return;
        _treePauseFadeNotified = true;
        RestoreHeldPlayers();
        TreePauseFadeCompleted?.Invoke();
    }

    private void HoldActivePlayersForFade()
    {
        if (_heldForFade.Count > 0) return;
        foreach (var node in _trackedPlayers)
        {
            if (!IsEligibleForHold(node)) continue;
            var previous = node.ProcessMode;
            node.ProcessMode = ProcessModeEnum.Always;
            _heldForFade.Add(new(node, previous));
        }
    }

    private void RestoreHeldPlayers()
    {
        for (int i = 0; i < _heldForFade.Count; i++)
        {
            var entry = _heldForFade[i];
            if (GodotObject.IsInstanceValid(entry.Player))
                entry.Player.ProcessMode = entry.PreviousMode;
        }
        _heldForFade.Clear();
    }

    private void ApplyBusGains()
    {
        _worldFade.VolumeDb = LevelToDb(_worldLevel);
        _musicFade.VolumeDb = LevelToDb(_musicLevel);
        int worldMixIndex = _mix.WorldMixBus != null ? AudioServer.GetBusIndex(_mix.WorldMixBus) : -1;
        if (worldMixIndex >= 0) AudioServer.SetBusMute(worldMixIndex, _worldLevel <= 0f && _worldTarget <= 0f);
    }

    private void UpdateProcessing()
    {
        bool moving = _worldLevel != _worldTarget || _musicLevel != _musicTarget;
        SetProcess(moving);
    }

    private static float StepLevel(float current, float target, float dt, float duration)
    {
        if (current == target) return target;
        if (duration <= 0f) return target;
        float next = Mathf.MoveToward(current, target, dt / duration);
        return Mathf.Abs(next - target) <= LevelEpsilon ? target : next;
    }

    private static float LevelToDb(float level)
    {
        if (level <= 0f) return SilenceDb;
        if (level >= 1f) return 0f;
        // Quadratic amplitude ramp drops smoothly across perceptual decibels (-12 dB at midpoint, -40 dB at 10%).
        return Mathf.Max(SilenceDb, Mathf.LinearToDb(Mathf.Max(MinLinearGain, level * level)));
    }

    private void ScanInitialPlayers(Node root)
    {
        if (IsAudioPlayer(root)) _trackedPlayers.Add(root);
        int count = root.GetChildCount();
        for (int i = 0; i < count; i++) ScanInitialPlayers(root.GetChild(i));
    }

    private void OnNodeAdded(Node node)
    {
        if (!IsAudioPlayer(node) || _scope == null || !IsDescendantOf(_scope, node)) return;
        _trackedPlayers.Add(node);
    }

    private void OnNodeRemoved(Node node)
    {
        if (!IsAudioPlayer(node)) return;
        _trackedPlayers.Remove(node);
    }

    private static bool IsAudioPlayer(Node node) => node is AudioStreamPlayer or AudioStreamPlayer3D;

    private static bool IsDescendantOf(Node root, Node node)
    {
        for (var current = node; current != null; current = current.GetParent())
            if (ReferenceEquals(current, root)) return true;
        return false;
    }

    private static bool IsEligibleForHold(Node node)
    {
        if (!GodotObject.IsInstanceValid(node) || !node.IsInsideTree()) return false;
        if (node.ProcessMode == ProcessModeEnum.Always || node.GetChildCount() > 0) return false;
        return node switch
        {
            AudioStreamPlayer flat => flat.Playing && !flat.StreamPaused,
            AudioStreamPlayer3D spatial => spatial.Playing && !spatial.StreamPaused,
            _ => false,
        };
    }

    public override void _ExitTree()
    {
        TreePauseFadeCompleted = null;
        ReleaseScope();
    }
}
