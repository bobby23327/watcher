#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using FileAccess = Godot.FileAccess;

internal sealed partial class KeeperVocalSfx : Node
{
    internal const string ManifestPath = "res://game/narrative/data/keeper_vocal_sfx.json";
    private const float BreathIdleDb = -26f;
    private const float BreathTenseDb = -18f;
    private const float BreathInjuredDb = -16f;
    private const float BreathFadeRate = 2.5f;
    private const float SilentDb = -80f;
    private const float CriticalHealth = 25f;
    private const float HighTension = 0.65f;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record ManifestJson(int SchemaVersion, EntryJson[] Entries);
    private sealed record EntryJson(string Id, string Mood, bool Loop, double CooldownSeconds, string Status, string[] WavPaths);

    private sealed class EntryState(EntryJson spec)
    {
        internal readonly EntryJson Spec = spec;
        internal double ReadyAt;
        internal int NextVariant;
    }

    private readonly Dictionary<string, EntryState> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AudioStream?> _cache = new(StringComparer.Ordinal);
    private AudioStreamPlayer? _breath;
    private AudioStreamPlayer? _effort;
    private double _elapsed;
    private string? _activeBreathId;
    private float _breathDb = SilentDb;
    private bool _paused;
    private bool _streamsPaused;

    internal int EntryCount => _entries.Count;
    internal int TriggeredCount { get; private set; }
    internal string? LastTriggeredId { get; private set; }

    internal void Bind(ImmersionAudio mix)
    {
        ArgumentNullException.ThrowIfNull(mix);
        if (_breath != null) throw new InvalidOperationException("KeeperVocalSfx is already bound.");
        LoadManifest();
        _breath = new AudioStreamPlayer { Name = "KeeperBreathLoop", Bus = mix.KeeperEffortBus, MaxPolyphony = 1, VolumeDb = SilentDb };
        _effort = new AudioStreamPlayer { Name = "KeeperEffortVoice", Bus = mix.KeeperEffortBus, MaxPolyphony = 1 };
        AddChild(_breath);
        AddChild(_effort);
    }

    internal void SetPaused(bool paused, bool deferStreamPause = false)
    {
        bool targetStreamsPaused = paused && !deferStreamPause;
        if (_paused == paused && _streamsPaused == targetStreamsPaused) return;
        _paused = paused;
        if (!paused || !deferStreamPause) ApplyStreamsPaused(targetStreamsPaused);
    }

    internal void CommitDeferredStreamPause()
    {
        if (_paused && !_streamsPaused) ApplyStreamsPaused(true);
    }

    private void ApplyStreamsPaused(bool paused)
    {
        if (_streamsPaused == paused) return;
        _streamsPaused = paused;
        if (_breath != null) _breath.StreamPaused = paused;
        if (_effort != null) _effort.StreamPaused = paused;
    }

    internal void StepBreathing(float delta, float tensionLevel, float health, bool sheltered)
    {
        if (_paused || _breath == null) return;
        _elapsed += delta;
        string? targetId = SelectBreathLoop(tensionLevel, health, sheltered, out float targetDb);
        if (targetId != _activeBreathId) SwitchBreathLoop(targetId);
        if (_activeBreathId == null || _breath.Stream == null)
        {
            if (_breath.Playing) _breath.Stop();
            _breathDb = SilentDb;
            return;
        }
        _breathDb = Mathf.MoveToward(_breathDb, targetDb, BreathFadeRate * 12f * delta);
        _breath.VolumeDb = _breathDb;
        if (!_breath.Playing && AcousticPlayback.Enabled) _breath.Play();
    }

    internal bool TryPlay(string sfxId, float volumeDb = -9f, float pitchJitter = 0.03f)
    {
        if (_paused || _effort == null || !_entries.TryGetValue(sfxId, out var state)) return false;
        if (_elapsed < state.ReadyAt) return false;
        state.ReadyAt = _elapsed + state.Spec.CooldownSeconds;
        TriggeredCount++;
        LastTriggeredId = sfxId;
        var stream = ResolveNextStream(state);
        if (stream == null || !AcousticPlayback.Enabled) return true;
        _effort.Stop();
        _effort.Stream = stream;
        _effort.VolumeDb = volumeDb;
        _effort.PitchScale = pitchJitter > 0f ? 1f + (float)(Random.Shared.NextDouble() * 2d - 1d) * pitchJitter : 1f;
        _effort.Play();
        return true;
    }

    internal void ResetState()
    {
        foreach (var state in _entries.Values) state.ReadyAt = 0d;
        _activeBreathId = null;
        _breathDb = SilentDb;
        _breath?.Stop();
        _effort?.Stop();
    }

    private void LoadManifest()
    {
        if (!FileAccess.FileExists(ManifestPath))
            throw new FileNotFoundException($"Missing keeper vocal SFX manifest '{ManifestPath}'.", ManifestPath);
        string json = FileAccess.GetFileAsString(ManifestPath);
        var parsed = JsonSerializer.Deserialize<ManifestJson>(json, JsonOptions)
            ?? throw new InvalidDataException($"Invalid keeper vocal SFX manifest '{ManifestPath}'.");
        if (parsed.SchemaVersion != 1 || parsed.Entries == null)
            throw new InvalidDataException($"Unsupported keeper vocal SFX manifest version {parsed.SchemaVersion}.");
        _entries.Clear();
        foreach (var entry in parsed.Entries) _entries.Add(entry.Id, new EntryState(entry));
    }

    private static string? SelectBreathLoop(float tensionLevel, float health, bool sheltered, out float targetDb)
    {
        if (health > 0f && health <= CriticalHealth) { targetDb = BreathInjuredDb; return "sfx.keeper.breath_injured_loop"; }
        if (tensionLevel >= HighTension) { targetDb = BreathTenseDb; return "sfx.keeper.breath_tense_loop"; }
        if (sheltered) { targetDb = BreathIdleDb; return "sfx.keeper.breath_idle_normal"; }
        targetDb = SilentDb;
        return null;
    }

    private void SwitchBreathLoop(string? targetId)
    {
        _activeBreathId = targetId;
        if (_breath == null) return;
        _breath.Stop();
        _breath.Stream = targetId != null && _entries.TryGetValue(targetId, out var state) ? ResolveNextStream(state) : null;
        _breathDb = SilentDb;
        _breath.VolumeDb = SilentDb;
    }

    private AudioStream? ResolveNextStream(EntryState state)
    {
        var paths = state.Spec.WavPaths;
        if (paths == null || paths.Length == 0) return null;
        string path = paths[state.NextVariant % paths.Length];
        state.NextVariant = (state.NextVariant + 1) % paths.Length;
        if (_cache.TryGetValue(path, out var cached)) return cached;
        var loaded = ResourceLoader.Exists(path) ? ResourceLoader.Load<AudioStream>(path) : null;
        _cache[path] = loaded;
        return loaded;
    }

    public override void _ExitTree()
    {
        _breath?.Stop();
        _effort?.Stop();
        if (_breath != null) _breath.Stream = null;
        if (_effort != null) _effort.Stream = null;
        _cache.Clear();
        _entries.Clear();
    }
}
