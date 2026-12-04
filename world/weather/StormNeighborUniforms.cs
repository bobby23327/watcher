using Godot;

internal sealed class StormNeighborUniforms
{
    private readonly Vector4[] _cells = new Vector4[Weather.MaxEventStorms];
    private readonly Vector4[] _frames = new Vector4[Weather.MaxEventStorms];
    private readonly Vector4[] _evolution = new Vector4[Weather.MaxEventStorms];
    private readonly Vector4[] _forward = new Vector4[Weather.MaxEventStorms];
    private readonly Vector4[] _rear = new Vector4[Weather.MaxEventStorms];
    private readonly Vector4[] _hook = new Vector4[Weather.MaxEventStorms];
    private int _published = -1;
    private bool _changed;

    internal void Set(int slot, CloudWind cell)
    {
        _changed |= _cells[slot] != cell.CellLocation || _frames[slot] != cell.CellFrame || _evolution[slot] != cell.CellEvolution ||
            _forward[slot] != cell.ForwardLobe || _rear[slot] != cell.RearLobe || _hook[slot] != cell.HookLobe;
        _cells[slot] = cell.CellLocation;
        _frames[slot] = cell.CellFrame;
        _evolution[slot] = cell.CellEvolution;
        _forward[slot] = cell.ForwardLobe;
        _rear[slot] = cell.RearLobe;
        _hook[slot] = cell.HookLobe;
    }

    internal void Publish(ShaderMaterial sky, int count)
    {
        if (_published != count) sky.SetShaderParameter("storm_neighbor_count", count);
        if (count > 0 && (_changed || count != _published))
        {
            sky.SetShaderParameter("storm_neighbor_cells", _cells);
            sky.SetShaderParameter("storm_neighbor_frames", _frames);
            sky.SetShaderParameter("storm_neighbor_evolution", _evolution);
            sky.SetShaderParameter("storm_neighbor_forward", _forward);
            sky.SetShaderParameter("storm_neighbor_rear", _rear);
            sky.SetShaderParameter("storm_neighbor_hook", _hook);
        }
        _published = count;
        _changed = false;
    }
}
