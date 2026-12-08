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
    // Match tide_pools.gdshaderinc and the retained surface's vertex coverage.
    private const float RetainedFilmStartM = 0.001f, RetainedBankFeatherM = 0.03f, MinimumVisibleCover = 0.005f;
    private const float OceanFadeBelowSillM = -0.08f, OceanFadeAboveSillM = 0.02f, TroughToEnvelope = 2f;
    private const float RimFeatherCells = 0.5f, RetainedBankFullSupport = 0.76f;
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
        return _maps.CellIndex(CellAtGrid(GridPosition(point)));
    }

    private Vector2 GridPosition(Vector2 point) => (point - _bounds.Position) * ((Vector2)_size / _bounds.Size);
    private Vector2I CellAtGrid(Vector2 grid) => ((Vector2I)grid.Floor()).Min(_size - Vector2I.One);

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

    internal float ResolveConnectedLevel(Vector2 point, float tide, float oceanHeight)
    {
        if (!_bounds.HasPoint(point)) return oceanHeight;
        var grid = GridPosition(point);
        var cell = CellAtGrid(grid);
        var barrier = _maps.BarrierAt(cell);
        if (barrier.Y <= 0f) return oceanHeight;
        float level = (float)(Half)_state.Levels[_maps.CellIndex(cell)];
        float trough = tide - TroughToEnvelope * Mathf.Max(0f, _lastReach - tide);
        float retained = (1f - Mathf.SmoothStep(0f, OceanFadeAboveSillM, trough - barrier.X))
            * Mathf.SmoothStep(RetainedFilmStartM, TidePoolState.DryFilmDepthMeters, level - _maps.TerrainAtCell(cell));
        if (retained < MinimumVisibleCover) return oceanHeight;
        var offset = grid - ((Vector2)cell + Vector2.One * 0.5f);
        var toward = new Vector2I(Mathf.Sign(offset.X), Mathf.Sign(offset.Y));
        float cover = RetainedBankCover(cell, toward, offset.Abs());
        cover *= retained * Mathf.SmoothStep(0f, RetainedBankFeatherM, level - _maps.TerrainAtGrid(grid));
        if (cover < MinimumVisibleCover) return oceanHeight;
        if (oceanHeight <= level || OceanCover(cell, toward, offset.Abs(), barrier, oceanHeight) < MinimumVisibleCover)
            return level;
        return oceanHeight;
    }

    private float RetainedBankCover(Vector2I cell, Vector2I toward, Vector2 weight)
    {
        float a = Mathf.Lerp(1f, PitPresence(cell + new Vector2I(toward.X, 0)), weight.X);
        float b = Mathf.Lerp(PitPresence(cell + new Vector2I(0, toward.Y)), PitPresence(cell + toward), weight.X);
        return Mathf.SmoothStep(RimFeatherCells, RetainedBankFullSupport, Mathf.Lerp(a, b, weight.Y));
    }

    private float PitPresence(Vector2I cell) => _maps.BarrierAt(cell).Y > 0f ? 1f : 0f;

    private float OceanCover(Vector2I cell, Vector2I toward, Vector2 offset, Vector2 barrier, float oceanHeight)
    {
        var gap = (Vector2.One * RimFeatherCells - offset).Max(Vector2.Zero);
        float cover = OceanCellCover(barrier, oceanHeight);
        cover = Mathf.Min(cover, OceanNeighbourCover(cell + new Vector2I(toward.X, 0), gap.X, oceanHeight));
        cover = Mathf.Min(cover, OceanNeighbourCover(cell + new Vector2I(0, toward.Y), gap.Y, oceanHeight));
        return Mathf.Min(cover, OceanNeighbourCover(cell + toward, gap.Length(), oceanHeight));
    }

    private float OceanNeighbourCover(Vector2I cell, float gap, float oceanHeight) => Mathf.Lerp(
        OceanCellCover(_maps.BarrierAt(cell.Clamp(Vector2I.Zero, _size - Vector2I.One)), oceanHeight),
        1f, Mathf.SmoothStep(0f, RimFeatherCells, gap));

    private float OceanCellCover(Vector2 barrier, float oceanHeight)
    {
        if (barrier.Y <= 0f) return 1f;
        float open = Mathf.SmoothStep(0f, OceanFadeAboveSillM, _lastReach - barrier.X);
        return open * open * Mathf.SmoothStep(OceanFadeBelowSillM, OceanFadeAboveSillM, oceanHeight - barrier.X);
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
