using Godot;
using System;

internal sealed class WindscreenGlazing : IDisposable
{
    private const float MinimumWetness = 0.012f;
    private static readonly Vector2I DropGrid = new(24, 26);
    private static readonly StringName WaterParameter = "pane_water";
    private static readonly StringName RunoffParameter = "pane_runoff";
    private static readonly StringName SplashParameter = "pane_splash";
    private static readonly StringName ClearanceParameter = "wipe_clearance";
    private readonly MultiMeshInstance3D _drops;
    private readonly ShaderMaterial _material;
    private readonly WindscreenSweepHistory _sweep;
    private readonly Image _image;
    private readonly ImageTexture _clearance;
    private Vector2 _previousRunoff;

    internal WindscreenGlazing(MultiMeshInstance3D drops, WindscreenSweepHistory sweep, Vector2 size, WiperSector sector)
    {
        _drops = drops;
        _sweep = sweep;
        _material = drops.MaterialOverride as ShaderMaterial
            ?? throw new InvalidOperationException("Windscreen droplets require their glazing material.");
        InitializeInstances(drops.Multimesh, size);
        _drops.Layers = CoastalSubmersion.AirborneMask;
        _image = Image.CreateFromData(WindscreenSweepHistory.SectorCount, 1, false, Image.Format.R8, sweep.Samples);
        _clearance = ImageTexture.CreateFromImage(_image);
        _material.SetShaderParameter(ClearanceParameter, _clearance);
        _material.SetShaderParameter("drop_grid", DropGrid);
        _material.SetShaderParameter("pane_size", size);
        _material.SetShaderParameter("blade_pivot", sector.Pivot);
        _material.SetShaderParameter("blade_sweep", new Vector4(sector.RightAngle, sector.ParkAngle, sector.InnerRadius, sector.OuterRadius));
    }

    private static void InitializeInstances(MultiMesh mesh, Vector2 size)
    {
        const int TransformFloats = 12;
        const float DepthMargin = 0.02f;
        mesh.InstanceCount = DropGrid.X * DropGrid.Y;
        var transforms = new float[mesh.InstanceCount * TransformFloats];
        for (int i = 0; i < transforms.Length; i += TransformFloats)
            transforms[i] = transforms[i + 5] = transforms[i + 10] = 1f;
        mesh.Buffer = transforms;
        mesh.CustomAabb = new(new Vector3(-size.X * 0.5f, -size.Y * 0.5f, -DepthMargin),
            new Vector3(size.X, size.Y, 2f * DepthMargin));
    }

    internal void Splash(WindscreenSplash splash) => _material.SetShaderParameter(SplashParameter,
        new Vector3(splash.Center.X, splash.Center.Y, splash.Radius));

    internal void Present(bool nearby, WindscreenWater water, Vector2 runoff, float seconds)
    {
        if (!nearby || water.WaterLoad < MinimumWetness)
        {
            _drops.Hide();
            return;
        }
        if (_sweep.ConsumeChange())
        {
            _image.SetData(WindscreenSweepHistory.SectorCount, 1, false, Image.Format.R8, _sweep.Samples);
            _clearance.Update(_image);
        }
        if (_previousRunoff != runoff)
        {
            _material.SetShaderParameter(RunoffParameter, runoff);
            _previousRunoff = runoff;
        }
        _material.SetShaderParameter(WaterParameter, new Vector3(water.Film, water.Residual, seconds));
        _drops.Show();
    }

    internal void Hide() => _drops.Hide();

    public void Dispose()
    {
        _material.SetShaderParameter(ClearanceParameter, default(Variant));
        _clearance.Dispose();
        _image.Dispose();
    }
}
