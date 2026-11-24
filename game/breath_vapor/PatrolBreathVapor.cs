using Godot;
using System;

public partial class PatrolBreathVapor : Node3D
{
    internal const int PuffsPerBreath = 7;
    private const float FirstBreathSeconds = 2.25f;
    private const float ReleaseSpacing = 0.067f;
    private const float CameraCutMetres = 2.5f;
    private const float MaxCarriedSpeed = 6f;
    private readonly BreathParcel[] _parcels = new BreathParcel[PuffsPerBreath];
    private static readonly StringName SkyScatter = "sky_scatter";
    private ShaderMaterial _droplets;
    private Vector3 _skyScatter;
    private Camera3D _eye;
    private Vector3 _previousEye;
    private float _untilRelease = FirstBreathSeconds;
    private int _next, _cycle;

    [Export] public Mesh ParcelVolume { get; set; }

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(ParcelVolume);
        _droplets = ParcelVolume.SurfaceGetMaterial(0) as ShaderMaterial
            ?? throw new InvalidOperationException("Condensing breath requires a volume scattering material.");
        for (int i = 0; i < _parcels.Length; i++)
        {
            var volume = new MeshInstance3D { Mesh = ParcelVolume, Name = $"Exhale{i + 1}", Visible = false,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, GIMode = GeometryInstance3D.GIModeEnum.Disabled };
            AddChild(volume);
            _parcels[i] = new(volume);
        }
    }

    internal void Reset()
    {
        foreach (var parcel in _parcels) parcel.Clear();
        _eye = null;
        _untilRelease = FirstBreathSeconds;
        _next = _cycle = 0;
    }

    internal void Advance(float delta, Camera3D eye, float cold, Vector3 windMps)
    {
        ArgumentNullException.ThrowIfNull(eye);
        if (!float.IsFinite(delta) || delta < 0) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!float.IsFinite(cold) || cold < 0 || cold > 1) throw new ArgumentOutOfRangeException(nameof(cold));
        if (!windMps.IsFinite()) throw new ArgumentOutOfRangeException(nameof(windMps));
        if (cold == 0 || !eye.Current)
        {
            if (_eye != null) Reset();
            return;
        }
        var view = eye.GetCameraTransform();
        if (eye != _eye || view.Origin.DistanceSquaredTo(_previousEye) > CameraCutMetres * CameraCutMetres || delta > 1f)
            Reset();
        var carried = _eye != null && delta > 0f
            ? ((view.Origin - _previousEye) / delta).LimitLength(MaxCarriedSpeed) : Vector3.Zero;
        _eye = eye;
        _previousEye = view.Origin;
        UpdateSky(eye);
        foreach (var parcel in _parcels) parcel.Advect(delta, windMps);
        ReleaseExhale(Mathf.Min(delta, 1f), view, carried, cold, windMps);
    }

    private void UpdateSky(Camera3D eye)
    {
        var air = eye.Environment ?? eye.GetWorld3D().Environment;
        var scatter = Vector3.Zero;
        if (air != null && air.AmbientLightSource != Godot.Environment.AmbientSource.Disabled)
        {
            var color = air.AmbientLightColor.SrgbToLinear();
            scatter = new Vector3(color.R, color.G, color.B) * (0.85f * air.AmbientLightEnergy);
        }
        if (scatter.IsEqualApprox(_skyScatter)) return;
        _droplets.SetShaderParameter(SkyScatter, scatter);
        _skyScatter = scatter;
    }

    private void ReleaseExhale(float delta, Transform3D view, Vector3 carried, float cold, Vector3 wind)
    {
        _untilRelease -= delta;
        while (_untilRelease <= 0f)
        {
            var parcel = _parcels[_next];
            parcel.Release(view, carried, cold, _cycle, _next);
            parcel.Advect(-_untilRelease, wind);
            _next++;
            if (_next == PuffsPerBreath)
            {
                _next = 0;
                _cycle++;
                _untilRelease += FirstBreathSeconds + 0.25f * Mathf.Sin(2.38f * _cycle);
            }
            else _untilRelease += ReleaseSpacing;
        }
    }
}
