using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Each cell points to its newest sole. A sole is narrower than a cell and can
// therefore use cell parity to store its four possible predecessors in one texel.
internal sealed class FootprintField : IDisposable
{
    internal const int Capacity = 128;
    private const int GridSide = 128;
    private const float CellMeters = 0.5f;
    private const float SoleRadius = 0.21f;
    private const float FullWashDepth = 0.18f;
    private const float FloodedLifetime = 4.5f;
    private const string TerrainFrameUniform = "sole_terrain_from_world";
    private struct Print
    {
        internal Vector3 Center;
        internal float Relief;
        internal bool Tidal;
    }

    private sealed record MaterialState(Variant Cells, Variant Poses, Variant CellMeters, Variant Wash, Variant TerrainFromWorld)
    {
        public int Users = 1;
    }
    private readonly Dictionary<ShaderMaterial, MaterialState> _materials = new();
    private readonly Print[] _prints = new Print[Capacity];
    private readonly Image _cells = Image.CreateEmpty(GridSide, GridSide, false, Image.Format.R8);
    private readonly Image _poses = Image.CreateEmpty(Capacity, 3, false, Image.Format.Rgbaf);
    private int _next;
    private readonly ImageTexture _grid;
    private readonly ImageTexture _data;
    private Transform3D _worldFromTerrain = Transform3D.Identity;
    private Transform3D _terrainFromWorld = Transform3D.Identity;

    internal FootprintField()
    {
        _cells.Fill(default);
        _poses.Fill(default);
        _grid = ImageTexture.CreateFromImage(_cells);
        _data = ImageTexture.CreateFromImage(_poses);
    }

    internal void Bind(ShaderMaterial surface)
    {
        if (_materials.TryGetValue(surface, out var bound))
        {
            bound.Users++;
            return;
        }
        _materials.Add(surface, new(surface.GetShaderParameter("sole_cells"), surface.GetShaderParameter("sole_poses"),
            surface.GetShaderParameter("sole_cell_m"), surface.GetShaderParameter("sole_wash_fraction"),
            surface.GetShaderParameter(TerrainFrameUniform)));
        surface.SetShaderParameter("sole_cells", _grid);
        surface.SetShaderParameter("sole_poses", _data);
        surface.SetShaderParameter("sole_cell_m", CellMeters);
        surface.SetShaderParameter(TerrainFrameUniform, _terrainFromWorld);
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

    internal void Unbind(ShaderMaterial surface)
    {
        if (--_materials[surface].Users == 0) Restore(surface);
    }

    private void Restore(ShaderMaterial surface)
    {
        _materials.Remove(surface, out var previous);
        if (!GodotObject.IsInstanceValid(surface) || surface.GetShaderParameter("sole_cells").AsGodotObject() != _grid) return;
        surface.SetShaderParameter("sole_cells", previous.Cells);
        surface.SetShaderParameter("sole_poses", previous.Poses);
        surface.SetShaderParameter("sole_cell_m", previous.CellMeters);
        surface.SetShaderParameter("sole_wash_fraction", previous.Wash);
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
        _poses.SetPixel(_next, 0, new Color(center.X, center.Y, center.Z, pressure));
        _poses.SetPixel(_next, 1, new Color(heading.X, heading.Y, 1, tidal ? 1 : -1));
        _next = (_next + 1) % Capacity;
        RebuildIndex();
        _data.Update(_poses);
    }

    private void RebuildIndex()
    {
        _cells.Fill(default);
        for (int i = 0; i < Capacity; i++)
        {
            int slot = (_next + i) % Capacity;
            if (_prints[slot].Relief > 0) IndexSole(slot, _prints[slot].Center);
        }
        _grid.Update(_cells);
    }

    private void IndexSole(int slot, Vector3 center)
    {
        var xz = new Vector2(center.X, center.Z);
        var lo = (Vector2I)((xz - Vector2.One * SoleRadius) / CellMeters).Floor();
        var hi = (Vector2I)((xz + Vector2.One * SoleRadius) / CellMeters).Floor();
        var previous = new Color(0, 0, 0, 0);
        for (int z = lo.Y; z <= hi.Y; z++)
        for (int x = lo.X; x <= hi.X; x++)
        {
            int u = x & (GridSide - 1), v = z & (GridSide - 1);
            previous[(x & 1) + 2 * (z & 1)] = _cells.GetPixel(u, v).R8;
            _cells.SetPixel(u, v, new Color((slot + 1) / 255f, 0, 0));
        }
        _poses.SetPixel(slot, 2, previous);
    }

    internal bool Wash(float seconds, Func<Vector2, float> seaHeight)
    {
        bool changed = false, blending = false;
        for (int i = 0; i < Capacity; i++)
        {
            ref var mark = ref _prints[i];
            if (!mark.Tidal) continue;
            var state = _poses.GetPixel(i, 1);
            float previous = mark.Relief;
            if (previous > 0)
            {
                var world = _worldFromTerrain * mark.Center;
                mark.Relief = Scour(previous, seconds, seaHeight(new Vector2(world.X, world.Z)) - world.Y);
            }
            if (previous == mark.Relief && state.A == previous) continue;
            _poses.SetPixel(i, 1, state with { B = mark.Relief, A = previous });
            blending |= mark.Relief < previous;
            changed = true;
        }
        if (changed) _data.Update(_poses);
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
