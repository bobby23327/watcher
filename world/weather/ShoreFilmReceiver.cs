using Godot;
using System;

public sealed class ShoreFilmReceiver
{
    private readonly MeshInstance3D _mesh;
    private readonly ShaderMaterial _stone;
    private readonly ShaderMaterial _film;

    public ShoreFilmReceiver(MeshInstance3D mesh, Transform3D coastFromWorld)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        _mesh = mesh;
        _stone = mesh.MaterialOverride as ShaderMaterial
            ?? throw new InvalidOperationException("A shore film receiver requires the basalt shader material.");
        _film = (ShaderMaterial)_stone.Duplicate();
        _film.ResourceLocalToScene = true;
        _film.SetShaderParameter("coast_from_mesh", coastFromWorld * mesh.GlobalTransform);
        _film.SetShaderParameter("shore_film_grid", new Vector4(RockFilmVolume.Origin.X, RockFilmVolume.Origin.Y,
            RockFilmVolume.CellMeters, RockFilmVolume.Side));
        _film.SetShaderParameter("shore_film_layers", new Vector3(RockFilmVolume.BottomMeters,
            RockFilmVolume.LayerMeters, RockFilmVolume.Layers));
    }

    public void Attach()
    {
        if (GodotObject.IsInstanceValid(_mesh) && _mesh.MaterialOverride == _stone)
            _mesh.MaterialOverride = _film;
    }

    public void Present(RockFilmVolume volume, float clock, float interval)
    {
        _film.SetShaderParameter("shore_film_previous", volume.Previous);
        _film.SetShaderParameter("shore_film_current", volume.Current);
        _film.SetShaderParameter("shore_film_period", new Vector2(clock, interval));
    }

    public void SetClock(float clock) => _film.SetShaderParameter("shore_film_clock", clock);

    public void Detach()
    {
        if (GodotObject.IsInstanceValid(_mesh) && _mesh.MaterialOverride == _film)
            _mesh.MaterialOverride = _stone;
    }
}
