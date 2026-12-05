using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Watcher.Domain.Coast;

public enum TidePoolDebugMode { Off, BarrierHeight, PitDepth, OceanCutout, PoolWaterAndWetness }

internal sealed class TidePoolStateController
{
    private const float UploadIntervalSeconds = 0.1f;
    private const float WaveRecoveryMeters = 0.35f;
    private const int StateChannels = 2;
    private readonly Rect2 _bounds;
    private readonly Vector2I _size;
    private readonly TidePoolSurveyMaps _maps;
    private readonly ImageTexture _stateMap;
    private readonly Image _upload;
    private readonly byte[] _pixels;
    private readonly TidePoolState _state;
    private readonly List<int> _beforeCrossing = [];
    private static readonly StringName PoolStateMap = "u_PoolStateMap";
    private float _pendingSeconds, _lastReach;
    internal readonly record struct FixedColumn(int TerrainCell, Vector2 WaveSupport);

    internal TidePoolStateController(CoastSurveyDefinition survey, float initialReach,
        float drainRate, float dryRate) : this(new TidePoolSurveyMaps(survey), initialReach, drainRate, dryRate) { }

    internal TidePoolStateController(TidePoolSurveyMaps maps, float initialReach, float drainRate, float dryRate)
    {
        _maps = maps ?? throw new ArgumentNullException(nameof(maps));
        _size = maps.Size;
        _bounds = maps.Bounds;
        _state = new(maps.Survey, initialReach, drainRate, dryRate);
        _lastReach = initialReach;
        _pixels = new byte[checked(_state.Levels.Length * StateChannels * sizeof(ushort))];
        var target = MemoryMarshal.Cast<byte, ushort>(_pixels);
        for (int i = 0; i < _state.Levels.Length; i++) PackCell(target, i);
        _upload = Image.CreateFromData(_size.X, _size.Y, false, Image.Format.Rgh, _pixels);
        _stateMap = ImageTexture.CreateFromImage(_upload);
    }

    internal void BindMaps(ShaderMaterial material)
    {
        _maps.Bind(material);
        material.SetShaderParameter(PoolStateMap, _stateMap);
    }

    private int Index(Vector2 point)
    {
        if (!_bounds.HasPoint(point)) return -1;
        var cell = (Vector2I)((point - _bounds.Position) * ((Vector2)_size / _bounds.Size)).Floor();
        return Math.Min(cell.Y, _size.Y - 1) * _size.X + Math.Min(cell.X, _size.X - 1);
    }

    internal float Attenuation(Vector2 source) => AttenuationAtSupport(_maps.WaveSupport.SupportAt(source));

    internal FixedColumn PrepareColumn(Vector2 point) => new(Index(point), _maps.WaveSupport.SupportAt(point));

    internal bool IsIsolated(FixedColumn column) =>
        column.TerrainCell >= 0 && _state.TryGetIsolatedLevel(column.TerrainCell, _lastReach, out _);

    internal float Attenuation(FixedColumn column) => AttenuationAtSupport(column.WaveSupport);

    private float AttenuationAtSupport(Vector2 support) => TidePoolWaveSupport.Attenuation(support, _lastReach, WaveRecoveryMeters);

    internal bool TryGetIsolatedLevel(Vector2 point, out float level)
    {
        int i = Index(point);
        if (i >= 0) return _state.TryGetIsolatedLevel(i, _lastReach, out level);
        level = default;
        return false;
    }

    internal void Advance(float seconds, float reach, bool seek)
    {
        bool crossing = reach != _lastReach && _maps.ConnectedSills(reach) != _maps.ConnectedSills(_lastReach);
        if ((crossing || seek) && _pendingSeconds > 0)
        {
            _state.Step(_lastReach, _pendingSeconds);
            foreach (int cell in _state.ChangedCells) _beforeCrossing.Add(cell);
            _pendingSeconds = 0;
        }
        _lastReach = reach;
        _pendingSeconds += seconds;
        if (_pendingSeconds < UploadIntervalSeconds && !crossing && !seek) return;
        _state.Step(reach, _pendingSeconds);
        _pendingSeconds = 0;
        if (PackChanges()) UploadState();
    }

    private bool PackChanges()
    {
        var target = MemoryMarshal.Cast<byte, ushort>(_pixels);
        bool changed = false;
        foreach (int cell in _beforeCrossing) changed |= PackCell(target, cell);
        foreach (int cell in _state.ChangedCells) changed |= PackCell(target, cell);
        _beforeCrossing.Clear();
        return changed;
    }

    private bool PackCell(Span<ushort> target, int cell)
    {
        int at = StateChannels * cell;
        ushort level = BitConverter.HalfToUInt16Bits((Half)_state.Levels[cell]);
        ushort wetness = BitConverter.HalfToUInt16Bits((Half)_state.Wetness[cell]);
        if (target[at] == level && target[at + 1] == wetness) return false;
        target[at] = level;
        target[at + 1] = wetness;
        return true;
    }

    private void UploadState()
    {
        _upload.SetData(_size.X, _size.Y, false, Image.Format.Rgh, _pixels);
        _stateMap.Update(_upload);
    }
}
