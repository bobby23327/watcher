using Godot;
using System;
using System.Collections.Generic;

internal sealed class CoastalMistVolume : IDisposable
{
    private const double UpdatePeriod = 1.0 / 30.0;
    private const float GridShiftMeters = 12f;
    private const float BelowTideMeters = 4.8f;
    private const float MaxCloudReachMeters = 64f;
    private static readonly StringName BillowsUniform = "spray_billows";
    private static readonly StringName DensityUniform = "shore_mist_grid";
    private static readonly StringName CornerUniform = "mist_grid_corner";
    private static readonly StringName SkyFillUniform = "mist_sky_fill";
    private static readonly StringName SunUniform = "mist_sun_direction";
    private readonly Node3D _coast;
    private readonly FogVolume _volume;
    private readonly CoastalMistGpu _gpu;
    private float _lastClock = float.NegativeInfinity;
    private float _lastTide, _lastActivity;
    private Vector2 _lastWind;
    private Vector3 _corner, _skyFill;
    private Vector3? _sunDirection;
    private Rect2 _shore;
    private double _elapsed = UpdatePeriod;
    private bool _hasEmitters, _hasField, _densityBound, _disposed;
    internal bool CaptureTimings { get; set; }
    internal ShaderMaterial Material { get; }
    internal Texture3Drd Density => _gpu.Density;
    internal sealed record Capture(Texture3Drd Density, Transform3D GridFromWorld, float WaterHeight01, Vector3 SkyFill,
        float DistanceSquared);

    internal CoastalMistVolume(Node3D coast, Texture2Drd history)
    {
        _coast = coast ?? throw new ArgumentNullException(nameof(coast));
        var shader = GD.Load<Shader>("res://world/weather/shore_impact/coastal_froxel_mist.gdshader")
            ?? throw new InvalidOperationException("Missing coastal froxel mist material.");
        var billows = GD.Load<Texture3D>("res://world/weather/cloud_billows.res")
            ?? throw new InvalidOperationException("Missing the coastal mist billow field.");
        _gpu = new CoastalMistGpu(history);
        Material = new ShaderMaterial { Shader = shader };
        // Texture3DRD creates a 2D placeholder if its server RID is requested before the compute texture exists.
        RenderingServer.CallOnRenderThread(Callable.From(() => Callable.From(BindDensity).CallDeferred()));
        Material.SetShaderParameter(BillowsUniform, billows);
        _volume = new FogVolume { Name = "CoastalMist", Shape = RenderingServer.FogVolumeShape.Box,
            Size = CoastalMistGpu.SizeMeters, Material = Material, Visible = false, Layers = (uint)CoastalSubmersion.AirborneMask,
            PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        coast.AddChild(_volume);
        coast.VisibilityChanged += CoastVisibilityChanged;
    }

    private void CoastVisibilityChanged()
    {
        if (!_coast.IsVisibleInTree()) Suspend();
    }

    private void BindDensity()
    {
        if (_disposed) return;
        Material.SetShaderParameter(DensityUniform, Density);
        _densityBound = true;
    }

    internal void Rebuild(CoastalImpactCell[] cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var rocks = new List<Vector4>();
        Vector2 min = Vector2.Inf, max = -Vector2.Inf;
        foreach (var cell in cells)
        {
            if (cell.Kind != CoastalImpactKind.Rock) continue;
            rocks.Add(new Vector4(cell.Position.X, cell.Position.Y, cell.Outward.X, cell.Outward.Y));
            min = min.Min(cell.Position);
            max = max.Max(cell.Position);
        }
        _hasEmitters = rocks.Count > 0;
        if (_hasEmitters) _shore = new Rect2(min, max - min).Grow(MaxCloudReachMeters);
        Suspend();
        _gpu.Rebuild(rocks.ToArray());
    }

    internal void Advance(double realSeconds, float clock, float tide, Vector2 wind, float activity, Camera3D eye,
        float fogLength, Texture2D localWind)
    {
        var view = _coast.ToLocal(eye.GetCameraTransform().Origin);
        if (!_coast.IsVisibleInTree() || !_hasEmitters || activity <= 0 || !_shore.Grow(fogLength).HasPoint(new Vector2(view.X, view.Z)))
        {
            Suspend();
            return;
        }
        _elapsed = Math.Min(_elapsed + realSeconds, UpdatePeriod);
        var corner = GridCorner(view, tide);
        bool relocate = !_hasField || corner != _corner || clock < _lastClock;
        bool unchanged = clock == _lastClock && tide == _lastTide && wind == _lastWind && activity == _lastActivity;
        if (!relocate && (unchanged || _elapsed < UpdatePeriod))
        {
            ShowField();
            return;
        }
        Publish(corner, clock, tide, wind, activity, localWind);
    }

    private static Vector3 GridCorner(Vector3 view, float tide)
    {
        var center = new Vector2(view.X, view.Z).Snapped(Vector2.One * GridShiftMeters);
        float bottom = Mathf.Snapped(tide, CoastalMistGpu.VoxelMeters.Y) - BelowTideMeters;
        return new Vector3(center.X - CoastalMistGpu.SizeMeters.X * 0.5f, bottom,
            center.Y - CoastalMistGpu.SizeMeters.Z * 0.5f);
    }

    private void Publish(Vector3 corner, float clock, float tide, Vector2 wind, float activity, Texture2D localWind)
    {
        _gpu.Advance(corner, clock, tide, wind, activity, localWind, CaptureTimings);
        _elapsed = 0;
        (_lastClock, _lastTide, _lastWind, _lastActivity) = (clock, tide, wind, activity);
        if (!_hasField || _corner != corner)
        {
            _corner = corner;
            _volume.Position = corner + CoastalMistGpu.SizeMeters * 0.5f;
            Material.SetShaderParameter(CornerUniform, corner);
        }
        _hasField = true;
        ShowField();
    }

    private void ShowField()
    {
        if (_densityBound && !_volume.Visible) _volume.Show();
    }

    internal void SetLighting(Vector3 skyFill, Vector3 worldDirection)
    {
        var sun = _coast.GlobalBasis.Inverse() * worldDirection;
        if (_sunDirection == sun && _skyFill == skyFill) return;
        if (!_sunDirection.HasValue || _skyFill != skyFill) Material.SetShaderParameter(SkyFillUniform, skyFill);
        if (_sunDirection != sun) Material.SetShaderParameter(SunUniform, sun);
        _skyFill = skyFill;
        _sunDirection = sun;
    }

    internal Capture ForHalfView(Camera3D eye)
    {
        if (!_hasField || !_volume.IsVisibleInTree() || (_volume.Layers & eye.CullMask) == 0) return null;
        var size = CoastalMistGpu.SizeMeters;
        var unitGrid = new Transform3D(Basis.FromScale(Vector3.One / size), -_corner / size);
        return new Capture(Density, unitGrid * _coast.GlobalTransform.AffineInverse(), (_lastTide - _corner.Y) / size.Y,
            _skyFill, _volume.GlobalPosition.DistanceSquaredTo(eye.GetCameraTransform().Origin));
    }

    internal void Hide() => Suspend();

    internal void Suspend()
    {
        _volume.Hide();
        if (_hasField) _gpu.Suspend();
        _hasField = false;
        _elapsed = UpdatePeriod;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _coast.VisibilityChanged -= CoastVisibilityChanged;
        _volume.Material = null;
        _volume.QueueFree();
        _gpu.Dispose();
    }
}
