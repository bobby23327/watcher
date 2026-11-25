using Godot;
using System;
using System.Linq;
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
    private readonly ImageTexture _barriers, _terrain;
    private readonly ImageTexture _stateMap;
    private readonly Image _upload;
    private readonly byte[] _pixels;
    private readonly float[] _barrier, _depth, _sills;
    private readonly TidePoolState _state;
    private readonly TidePoolWaveSupport _waveSupport;
    private float _pendingSeconds, _lastReach;

    internal TidePoolStateController(CoastSurveyDefinition survey, float initialReach,
        float drainRate, float dryRate)
    {
        var grid = survey.TidalGrid ?? throw new ArgumentException("The coast requires a tidal grid.", nameof(survey));
        grid.Validate();
        _size = grid.Size;
        var image = RequireMap(survey.TidalBarriers, Image.Format.Rgh, nameof(survey.TidalBarriers));
        var bed = RequireMap(survey.TidalTerrain, Image.Format.Rh, nameof(survey.TidalTerrain));
        _bounds = grid.Bounds;
        var atlas = MemoryMarshal.Cast<byte, Half>(image.GetData());
        _barrier = ReadChannel(atlas, StateChannels, 0);
        _depth = ReadChannel(atlas, StateChannels, 1);
        _sills = _barrier.Where((_, i) => _depth[i] > 0).Distinct().Order().ToArray();
        var terrain = ReadChannel(MemoryMarshal.Cast<byte, Half>(bed.GetData()), 1, 0);
        _state = new(terrain, _barrier, _depth, initialReach, drainRate, dryRate);
        _waveSupport = new(grid, _barrier, _depth);
        _lastReach = initialReach;
        _pixels = new byte[checked(_barrier.Length * StateChannels * sizeof(ushort))];
        var target = MemoryMarshal.Cast<byte, Half>(_pixels);
        for (int i = 0; i < _barrier.Length; i++) PackCell(target, i);
        _upload = Image.CreateFromData(_size.X, _size.Y, false, Image.Format.Rgh, _pixels);
        _stateMap = ImageTexture.CreateFromImage(_upload);
        _barriers = ImageTexture.CreateFromImage(image);
        _terrain = ImageTexture.CreateFromImage(bed);
    }

    private Image RequireMap(Image image, Image.Format format, string name)
    {
        if (image == null || image.GetSize() != _size || image.GetFormat() != format || image.HasMipmaps())
            throw new ArgumentException($"{name} must be a baked {_size} {format} image without mipmaps.", name);
        return image;
    }

    private static float[] ReadChannel(ReadOnlySpan<Half> data, int channels, int channel)
    {
        var values = new float[data.Length / channels];
        for (int i = 0; i < values.Length; i++) values[i] = (float)data[i * channels + channel];
        return values;
    }

    internal void BindMaps(ShaderMaterial material)
    {
        material.SetShaderParameter("u_CoastBounds", new Vector4(_bounds.Position.X, _bounds.Position.Y, _bounds.Size.X, _bounds.Size.Y));
        material.SetShaderParameter("u_BarrierMap", _barriers);
        material.SetShaderParameter("u_PitWaveSupport", _waveSupport.Texture);
        material.SetShaderParameter("u_TidalTerrain", _terrain);
        material.SetShaderParameter("u_PoolStateMap", _stateMap);
    }

    private int Index(Vector2 point)
    {
        if (!_bounds.HasPoint(point)) return -1;
        var cell = (Vector2I)((point - _bounds.Position) * ((Vector2)_size / _bounds.Size)).Floor();
        return Math.Min(cell.Y, _size.Y - 1) * _size.X + Math.Min(cell.X, _size.X - 1);
    }

    internal float Attenuation(Vector2 source) => _waveSupport.Attenuation(source, _lastReach, WaveRecoveryMeters);

    internal bool TryGetIsolatedLevel(Vector2 point, out float level)
    {
        int i = Index(point);
        bool isolated = i >= 0 && _depth[i] > 0 && _lastReach <= _barrier[i];
        level = isolated ? _state.Levels[i] : default;
        return isolated;
    }

    internal void Advance(float seconds, float reach, bool seek)
    {
        bool crossing = reach != _lastReach && ConnectedSills(reach) != ConnectedSills(_lastReach);
        bool changed = false;
        if ((crossing || seek) && _pendingSeconds > 0)
        {
            changed = AdvancePixels(_lastReach, _pendingSeconds);
            _pendingSeconds = 0;
        }
        _lastReach = reach;
        _pendingSeconds += seconds;
        if (_pendingSeconds < UploadIntervalSeconds && !crossing && !seek) return;
        changed |= AdvancePixels(reach, _pendingSeconds);
        _pendingSeconds = 0;
        if (changed) UploadState();
    }

    private int ConnectedSills(float reach)
    {
        int index = Array.BinarySearch(_sills, reach);
        return index >= 0 ? index + 1 : ~index;
    }

    private bool AdvancePixels(float reach, float elapsed)
    {
        if (!_state.Step(reach, elapsed)) return false;
        var target = MemoryMarshal.Cast<byte, Half>(_pixels);
        foreach (int i in _state.ChangedCells) PackCell(target, i);
        return true;
    }

    private void PackCell(Span<Half> target, int cell)
    {
        target[StateChannels * cell] = (Half)_state.Levels[cell];
        target[StateChannels * cell + 1] = (Half)_state.Wetness[cell];
    }

    private void UploadState()
    {
        _upload.SetData(_size.X, _size.Y, false, Image.Format.Rgh, _pixels);
        _stateMap.Update(_upload);
    }
}
