using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Watcher.Domain.Weather;

internal sealed class RainFieldMaterials
{
    internal static readonly StringName Enabled = "rain_field_enabled";
    internal static readonly StringName SeaLevel = "rain_sea_level_m";
    private static readonly StringName Background = "rain_field_background";
    private static readonly StringName CellCount = "rain_field_cell_count";
    private static readonly StringName Cells = "rain_field_cells";
    private static readonly StringName Front = "rain_field_front";
    private static readonly StringName FrontPhase = "rain_field_front_phase";
    private static readonly StringName Whiteout = "rain_field_whiteout";
    private static readonly StringName InfluenceCount = "rain_field_influence_count";
    private static readonly StringName Influences = "rain_field_influences";
    private const int VectorsPerCell = 5;
    private readonly Vector4[] _cells = new Vector4[WeatherRainField.MaxCells * VectorsPerCell];
    private readonly HashSet<ShaderMaterial> _receivers = new();
    private readonly RainInfluenceTexture _influences = new();
    private WeatherRainField _published;

    internal void Bind(ShaderMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (!_receivers.Add(material) || _published is null) return;
        Write(material, _published, previous: null, cellsChanged: true);
    }

    internal void Unbind(ShaderMaterial material)
    {
        if (!_receivers.Remove(material) || !GodotObject.IsInstanceValid(material)) return;
        CloudShaderSource.Set(material, Enabled, false);
        CloudShaderSource.Set(material, Influences, default(Variant));
    }

    internal void Clear()
    {
        foreach (var material in new List<ShaderMaterial>(_receivers)) Unbind(material);
        _influences.Clear();
        _published = null;
    }

    internal void Publish(WeatherRainField field)
    {
        if (_published == field) return;
        var previous = _published;
        bool cellsChanged = previous == null || !field.Cells.SequenceEqual(previous.Cells);
        if (cellsChanged) PackCells(field.Cells);
        _influences.Publish(field.Influences);
        _published = field;
        foreach (var material in _receivers) Write(material, field, previous, cellsChanged);
    }

    private void PackCells(ReadOnlySpan<RainFieldCell> cells)
    {
        for (int cellIndex = 0; cellIndex < cells.Length; cellIndex++)
        {
            var cell = cells[cellIndex];
            int index = cellIndex * VectorsPerCell;
            _cells[index] = new(cell.Centre.X, cell.Centre.Y, cell.Peak, (float)cell.Profile);
            _cells[index + 1] = new(cell.Axis.X, cell.Axis.Y, cell.Tilt.X, cell.Tilt.Y);
            _cells[index + 2] = cell.Forward;
            _cells[index + 3] = cell.Rear;
            _cells[index + 4] = cell.Hook;
        }
    }

    private void Write(ShaderMaterial material, WeatherRainField field, WeatherRainField previous, bool cellsChanged)
    {
        if (previous == null) CloudShaderSource.Set(material, Enabled, true);
        if (previous?.BackgroundRate != field.BackgroundRate) CloudShaderSource.Set(material, Background, field.BackgroundRate);
        if (previous?.SeaLevelMeters != field.SeaLevelMeters) CloudShaderSource.Set(material, SeaLevel, field.SeaLevelMeters);
        if (previous == null || previous.Cells.Length != field.Cells.Length)
            CloudShaderSource.Set(material, CellCount, field.Cells.Length);
        if (cellsChanged && !field.Cells.IsEmpty) CloudShaderSource.Set(material, Cells, _cells);
        WriteFront(material, field.Front, previous?.Front);
        if (previous?.Whiteout != field.Whiteout) CloudShaderSource.Set(material, Whiteout, field.Whiteout);
        if (previous == null || previous.Influences.Length != field.Influences.Length)
            CloudShaderSource.Set(material, InfluenceCount, field.Influences.Length);
        if (!field.Influences.IsEmpty && (previous == null || previous.Influences.IsEmpty))
            CloudShaderSource.Set(material, Influences, _influences.Texture);
    }

    private static void WriteFront(ShaderMaterial material, RainFrontSnapshot front, RainFrontSnapshot? previous)
    {
        var plane = new Vector4(front.East, front.South, front.PlaneMetres, front.Strength);
        var phase = new Vector4(front.BroadPhase, front.FinePhase, front.SlowPhase, front.GustPhase);
        if (previous is not { } old || plane != new Vector4(old.East, old.South, old.PlaneMetres, old.Strength))
            CloudShaderSource.Set(material, Front, plane);
        if (previous is not { } earlier || phase != new Vector4(earlier.BroadPhase, earlier.FinePhase, earlier.SlowPhase, earlier.GustPhase))
            CloudShaderSource.Set(material, FrontPhase, phase);
    }

    private sealed class RainInfluenceTexture
    {
        private const int TexelsPerInfluence = 2;
        private const int MaximumRowTexels = 256;
        private int _width, _height;
        private Image _image;
        private byte[] _data;
        private RainFieldInfluence[] _uploaded = Array.Empty<RainFieldInfluence>();
        private int _count;
        internal ImageTexture Texture { get; private set; }

        internal void Publish(ReadOnlySpan<RainFieldInfluence> entries)
        {
            if (entries.SequenceEqual(_uploaded.AsSpan(0, _count))) return;
            if (entries.IsEmpty) { _count = 0; return; }
            bool resize = EnsureCapacity(entries.Length);
            var pixels = MemoryMarshal.Cast<byte, Vector4>(_data);
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                int texel = i * TexelsPerInfluence;
                pixels[texel] = new(entry.Centre.X, entry.Centre.Y, entry.Radius, entry.Feather);
                pixels[texel + 1] = new(entry.Rain.Rate, entry.Strength, (float)entry.Rain.Composition, 0f);
            }
            entries.CopyTo(_uploaded);
            _count = entries.Length;
            _image.SetData(_width, _height, false, Image.Format.Rgbaf, _data);
            if (resize) Texture.SetImage(_image);
            else Texture.Update(_image);
        }

        private bool EnsureCapacity(int entries)
        {
            if (_uploaded.Length >= entries) return false;
            int capacity = Math.Max(entries, Math.Max(4, checked(_uploaded.Length * 2)));
            int texels = checked(capacity * TexelsPerInfluence);
            _width = Math.Min(texels, MaximumRowTexels);
            _height = checked(texels + _width - 1) / _width;
            _uploaded = new RainFieldInfluence[capacity];
            _data = new byte[checked(_width * _height * Marshal.SizeOf<Vector4>())];
            _image ??= new Image();
            Texture ??= new ImageTexture();
            return true;
        }

        internal void Clear()
        {
            _image?.Dispose();
            Texture?.Dispose();
            _image = null;
            Texture = null;
            _uploaded = Array.Empty<RainFieldInfluence>();
            _data = null;
            _count = 0;
        }
    }
}
