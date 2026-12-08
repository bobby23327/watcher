using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

// Each cell points to its newest sole. A sole is narrower than a cell and can
// therefore use cell parity to store its four possible predecessors in one texel.
internal sealed class FootprintField : IDisposable
{
    internal const int Capacity = 128;
    private const int GridSide = 128;
    private const int PoseRows = 3, Channels = 4;
    private const float CellMeters = 0.5f;
    private const float SoleRadius = 0.21f;
    private const float FullWashDepth = 0.18f;
    private const float FloodedLifetime = 4.5f;
    private static readonly StringName TerrainFrameUniform = "sole_terrain_from_world";
    private static readonly StringName WashUniform = "sole_wash_fraction";
    private struct Print
    {
        internal Vector3 Center;
        internal float Relief;
        internal bool Tidal;
    }

    private sealed record MaterialState(Variant Cells, Variant Poses, Variant CellMeters, Variant Wash, Variant TerrainFromWorld)
    {
        public int Users;
        public int TidalUsers;
    }
    private readonly Dictionary<ShaderMaterial, MaterialState> _materials = new();
    private readonly Print[] _prints = new Print[Capacity];
    private readonly byte[] _cellBytes = new byte[GridSide * GridSide];
    private readonly byte[] _poseBytes = new byte[Capacity * PoseRows * Channels * sizeof(float)];
    private readonly Image _cells;
    private readonly Image _poses;
    private int _next;
    private readonly ImageTexture _grid;
    private readonly ImageTexture _data;
    private Transform3D _worldFromTerrain = Transform3D.Identity;
    private Transform3D _terrainFromWorld = Transform3D.Identity;

    internal FootprintField()
    {
        _cells = Image.CreateFromData(GridSide, GridSide, false, Image.Format.R8, _cellBytes);
        _poses = Image.CreateFromData(Capacity, PoseRows, false, Image.Format.Rgbaf, _poseBytes);
        _grid = ImageTexture.CreateFromImage(_cells);
        _data = ImageTexture.CreateFromImage(_poses);
    }

    internal void Bind(ShaderMaterial surface, bool tidal = false)
    {
        if (!_materials.TryGetValue(surface, out var bound))
        {
            bound = new(surface.GetShaderParameter("sole_cells"), surface.GetShaderParameter("sole_poses"),
                surface.GetShaderParameter("sole_cell_m"), surface.GetShaderParameter(WashUniform),
                surface.GetShaderParameter(TerrainFrameUniform));
            _materials.Add(surface, bound);
            surface.SetShaderParameter("sole_cells", _grid);
            surface.SetShaderParameter("sole_poses", _data);
            surface.SetShaderParameter("sole_cell_m", CellMeters);
            surface.SetShaderParameter(TerrainFrameUniform, _terrainFromWorld);
        }
        bound.Users++;
        if (tidal) bound.TidalUsers++;
    }

    internal void SetTerrainFrame(Transform3D worldFromTerrain)
    {
        if (_worldFromTerrain == worldFromTerrain) return;
        if (!worldFromTerrain.IsFinite() || Mathf.IsZeroApprox(worldFromTerrain.Basis.Determinant()))
            throw new ArgumentException("Footprint terrain must have a finite, invertible transform.", nameof(worldFromTerrain));
        _worldFromTerrain = worldFromTerrain;
        _terrainFromWorld = worldFromTerrain.AffineInverse();
        foreach (var surface in _materials.Keys)
            surface.SetShaderParameter(TerrainFrameUniform, _terrainFromWorld);
    }

    internal void Unbind(ShaderMaterial surface, bool tidal = false)
    {
        var bound = _materials[surface];
        if (tidal) bound.TidalUsers--;
        if (--bound.Users == 0) Restore(surface);
    }

    internal void SetWashFraction(float fraction)
    {
        foreach (var (surface, state) in _materials)
            if (state.TidalUsers > 0) surface.SetShaderParameter(WashUniform, fraction);
    }

    private void Restore(ShaderMaterial surface)
    {
        _materials.Remove(surface, out var previous);
        if (!GodotObject.IsInstanceValid(surface) || surface.GetShaderParameter("sole_cells").AsGodotObject() != _grid) return;
        surface.SetShaderParameter("sole_cells", previous.Cells);
        surface.SetShaderParameter("sole_poses", previous.Poses);
        surface.SetShaderParameter("sole_cell_m", previous.CellMeters);
        surface.SetShaderParameter(WashUniform, previous.Wash);
        surface.SetShaderParameter(TerrainFrameUniform, previous.TerrainFromWorld);
    }

    internal void Stamp(Vector3 worldCenter, Footfall foot, bool tidal)
    {
        var center = _terrainFromWorld * worldCenter;
        var localForward = _terrainFromWorld.Basis * foot.Forward;
        var heading = new Vector2(localForward.X, localForward.Z).Normalized();
        if (!center.IsFinite() || !heading.IsNormalized() || !float.IsFinite(foot.Pace))
            throw new ArgumentException("A footprint needs a finite location, pace and horizontal heading.");
        float pressure = Mathf.Lerp(0.9f, 1.15f, foot.Pace) * (foot.Left ? -1 : 1);
        _prints[_next] = new Print { Center = center, Relief = 1, Tidal = tidal };
        WritePose(_next, 0, center.X, center.Y, center.Z, pressure);
        WritePose(_next, 1, heading.X, heading.Y, 1, tidal ? 1 : -1);
        _next = (_next + 1) % Capacity;
        RebuildIndex();
        UploadPoses();
    }

    private void RebuildIndex()
    {
        Array.Clear(_cellBytes);
        for (int i = 0; i < Capacity; i++)
        {
            int slot = (_next + i) % Capacity;
            if (_prints[slot].Relief > 0) IndexSole(slot, _prints[slot].Center);
        }
        _cells.SetData(GridSide, GridSide, false, Image.Format.R8, _cellBytes);
        _grid.Update(_cells);
    }

    private void IndexSole(int slot, Vector3 center)
    {
        var xz = new Vector2(center.X, center.Z);
        var lo = (Vector2I)((xz - Vector2.One * SoleRadius) / CellMeters).Floor();
        var hi = (Vector2I)((xz + Vector2.One * SoleRadius) / CellMeters).Floor();
        var previous = Pose(slot, 2);
        previous.Clear();
        for (int z = lo.Y; z <= hi.Y; z++)
        for (int x = lo.X; x <= hi.X; x++)
        {
            int u = x & (GridSide - 1), v = z & (GridSide - 1);
            int cell = v * GridSide + u;
            previous[(x & 1) + 2 * (z & 1)] = _cellBytes[cell];
            _cellBytes[cell] = (byte)(slot + 1);
        }
    }

    private Span<float> Pose(int slot, int row) =>
        MemoryMarshal.Cast<byte, float>(_poseBytes).Slice((row * Capacity + slot) * Channels, Channels);

    private void WritePose(int slot, int row, float x, float y, float z, float w)
    {
        var pose = Pose(slot, row);
        pose[0] = x;
        pose[1] = y;
        pose[2] = z;
        pose[3] = w;
    }

    private void UploadPoses()
    {
        _poses.SetData(Capacity, PoseRows, false, Image.Format.Rgbaf, _poseBytes);
        _data.Update(_poses);
    }

    internal bool Wash(float seconds, Func<Vector2, float> seaHeight)
    {
        bool changed = false, blending = false, expired = false;
        for (int i = 0; i < Capacity; i++)
        {
            ref var mark = ref _prints[i];
            if (!mark.Tidal) continue;
            float previous = mark.Relief;
            var world = _worldFromTerrain * mark.Center;
            mark.Relief = Scour(previous, seconds, seaHeight(new Vector2(world.X, world.Z)) - world.Y);
            var state = Pose(i, 1);
            if (mark.Relief == 0)
            {
                mark = default;
                state[2] = state[3] = 0;
                expired = true;
                continue;
            }
            if (previous == mark.Relief && state[3] == previous) continue;
            state[2] = mark.Relief;
            state[3] = previous;
            blending |= mark.Relief < previous;
            changed = true;
        }
        if (expired) RebuildIndex();
        if (changed || expired) UploadPoses();
        return blending;
    }

    private static float Scour(float relief, float seconds, float depth)
    {
        if (!float.IsFinite(depth)) throw new InvalidOperationException("Non-finite water depth at a footprint.");
        if (depth <= 0) return relief;
        float rate = Mathf.Lerp(0.18f, 1, Mathf.SmoothStep(0, FullWashDepth, depth));
        return Mathf.Max(0, relief - seconds * rate / FloodedLifetime);
    }

    public void Dispose()
    {
        foreach (var surface in _materials.Keys.ToArray()) Restore(surface);
        _grid.Dispose();
        _data.Dispose();
        _cells.Dispose();
        _poses.Dispose();
    }
}
