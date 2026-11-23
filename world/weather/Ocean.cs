using Godot;
using System;

[Tool]
public partial class Ocean : MeshInstance3D
{
    public const int MaxInverseSteps = 12;
    public const int FixedPointSteps = 3;
    public const float OrbitDifferenceM = 0.025f;
    public const float MinResolvableJacobian = 0.18f;
    public const float MaxNewtonStepM = 6.0f;
    public const float WaterlinePrecisionM = 0.00028f;
    public const int GridBracketSteps = 3;
    public const int GridNewtonSteps = 3;
    public const float InnerGridScale = 112.0f;
    public const float ShelfGridScale = 122.0f;
    public const float HorizonGridScale = 8000.0f;
    public const int HorizonStretchPower = 16;
    public const float GridHalfIntervals = 191.5f;
    public const float CalmClockRate = 0.1f;
    [ExportGroup("Sea state")]
    [Export(PropertyHint.Range, "1.0,3.2,0.05")]
    public float StormWaveScale { get; set; } = 2.75f;
    [Export(PropertyHint.Range, "0.0,0.08,0.001")]
    public float DeadCalmWaveScale { get; set; } = 0.009f;
    private readonly LandCover _dryGround = new();
    private ShaderMaterial _water;
    private Surf _surf;
    private PlanarReflection _mirror;
    private WaveParticles _localWaves;
    private FftSea _oceanFft;
    private float _choppiness = 0.0f;
    private float _waveClock = 0.0f;
    private float _waveScale = 1.0f;
    private Vector2 _weatherBlend = Vector2.Zero;
    private bool _sheltered = false;

    public override void _Ready()
    {
        _water = (ShaderMaterial)MaterialOverride;
        _surf = GetNode<Surf>("Surf");
        _mirror = GetNode<PlanarReflection>("PlanarReflection");
        _localWaves = GetNode<WaveParticles>("WaveParticles");
        _oceanFft = GetNode<FftSea>("FFTSea");
        Vector2 wind = (Vector2)_water.GetShaderParameter("ocean_wind");
        if (!(wind.IsFinite() && wind.LengthSquared() > 0.0f))
            throw new InvalidOperationException("The FFT sea needs a nonzero wind direction.");
        _choppiness = (float)_water.GetShaderParameter("orbital_steepness");
        if (!(float.IsFinite(_choppiness) && _choppiness >= 0.0f && _choppiness <= 1.0f))
            throw new InvalidOperationException("Ocean choppiness must lie in [0, 1].");
        _surf.BindOcean(SampleHeight, wind.Normalized());
        _oceanFft.Setup(wind.Normalized());
        _localWaves.Setup(wind.Normalized());
        GetNode<FoamTransport>("FoamTransport").Setup(wind.Normalized(), _surf.WashTexture);
        SetSeaState(Vector2.Zero);
        UpdateDisplacementFields();
    }

    public void SetSeaState(Vector2 blend)
    {
        if (!(blend.IsFinite() && blend == blend.Clamp(Vector2.Zero, Vector2.One)))
            throw new InvalidOperationException("Sea state weights must lie in [0, 1].");
        _weatherBlend = blend;
        _waveScale = Mathf.Lerp(Mathf.Lerp(1.0f, StormWaveScale, blend.X), DeadCalmWaveScale, blend.Y);
        _water.SetShaderParameter("wave_scale", _waveScale);
        _water.SetShaderParameter("squall", blend.X);
        _water.SetShaderParameter("anomaly", blend.Y);
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        _waveClock += delta * Mathf.Lerp(1.0f, CalmClockRate, _weatherBlend.Y);
        _water.SetShaderParameter("wave_clock", _waveClock);
        UpdateDisplacementFields();
        _surf.UpdateSeaState(_waveClock, _waveScale, _weatherBlend);
        GetNode<FoamTransport>("FoamTransport").UpdateTransport(delta, _waveClock, _weatherBlend, _water);
        var observer = GetViewport().GetCamera3D();
        UpdateReflection(observer, delta);
        GetNode<Spindrift>("Spindrift").UpdateFrom(observer, _water, _sheltered);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_weatherBlend.Y > 0.0f) _dryGround.Check(GetViewport().GetCamera3D());
    }

    private void UpdateReflection(Camera3D observer, float delta)
    {
        const float WaveCrossingBandMeters = 2.0f;
        if (_weatherBlend.Y > 0.0f && GodotObject.IsInstanceValid(observer))
        {
            var eye = observer.GetCameraTransform().Origin;
            if (Mathf.Abs(eye.Y) < WaveCrossingBandMeters && eye.Y <= SampleHeight(new Vector2(eye.X, eye.Z)))
            {
                _mirror.Disable(_water);
                return;
            }
            if (_dryGround.CoversView(observer))
            {
                _mirror.SuspendBehindGround(_water, delta);
                return;
            }
        }
        _mirror.UpdateFrom(observer, _water, _weatherBlend.Y);
    }

    public void SetSheltered(bool inside)
    {
        _sheltered = inside;
    }

    public void UpdateScattering(DirectionalLight3D sun, float ambientEnergy)
    {
        var color = sun.LightColor.SrgbToLinear();
        var irradiance = new Vector4(color.R, color.G, color.B, 0.0f) * (sun.Visible ? sun.LightEnergy : 0.0f);
        irradiance.W = ambientEnergy;
        _water.SetShaderParameter("sea_scatter_to_sun", sun.GlobalBasis.Z.Normalized());
        _water.SetShaderParameter("sea_scatter_irradiance", irradiance);
    }

    private void UpdateDisplacementFields()
    {
        _oceanFft.UpdateField(_waveClock, _weatherBlend, _waveScale);
        _localWaves.UpdateField(_waveClock, _weatherBlend);
        _oceanFft.BindTo(_water);
        _localWaves.BindTo(_water);
    }

    public float SampleHeight(Vector2 worldXz)
    {
        if (!worldXz.IsFinite())
            throw new InvalidOperationException("Surface coordinates must be finite.");
        var source = worldXz;
        var height = 0.0f;
        var bestError = float.PositiveInfinity;
        // The buoy supplies a displaced position. Solve the horizontal orbital motion before reading elevation.
        for (int step = 0; step < MaxInverseSteps; step++)
        {
            var wave = SampleFft(source);
            var orbit = _choppiness * new Vector2(wave.X, wave.Z);
            var residual = source + orbit - worldXz;
            var error = residual.LengthSquared();
            if (error < bestError)
            {
                height = wave.Y;
                bestError = error;
            }
            if (error <= WaterlinePrecisionM * WaterlinePrecisionM)
                break;
            source -= step < FixedPointSteps ? residual : InverseStep(source, orbit, residual);
        }
        return height + _localWaves.HeightAt(worldXz);
    }

    private Vector3 SampleFft(Vector2 source)
    {
        var span = GridInterval(Mathf.Max(Mathf.Abs(source.X), Mathf.Abs(source.Y)));
        return _oceanFft.SampleDisplacement(source, span);
    }

    private Vector2 InverseStep(Vector2 source, Vector2 orbit, Vector2 residual)
    {
        var along = SampleFft(source + Vector2.Right * OrbitDifferenceM);
        var across = SampleFft(source + Vector2.Down * OrbitDifferenceM);
        var dx = Vector2.Right + (_choppiness * new Vector2(along.X, along.Z) - orbit) / OrbitDifferenceM;
        var dz = Vector2.Down + (_choppiness * new Vector2(across.X, across.Z) - orbit) / OrbitDifferenceM;
        var area = dx.Cross(dz);
        if (area < MinResolvableJacobian)
            return residual * 0.65f;
        return (new Vector2(residual.Cross(dz), dx.Cross(residual)) / area).LimitLength(MaxNewtonStepM);
    }

    private float GridInterval(float radius)
    {
        var lower = 0.0f;
        var upper = Mathf.Min(1.0f, radius / InnerGridScale);
        for (int step = 0; step < GridBracketSteps; step++)
        {
            var middle = (lower + upper) * 0.5f;
            if (GridRadius(middle) < radius)
            {
                lower = middle;
            }
            else
            {
                upper = middle;
            }
        }
        var u = (lower + upper) * 0.5f;
        for (int step = 0; step < GridNewtonSteps; step++)
        {
            u -= (GridRadius(u) - radius) / GridDerivative(u);
        }
        return GridDerivative(u) / GridHalfIntervals;
    }

    private float GridRadius(float u)
    {
        return u * (InnerGridScale + ShelfGridScale * u * u + HorizonGridScale * Mathf.Pow(u, HorizonStretchPower));
    }

    private float GridDerivative(float u)
    {
        return InnerGridScale + 3.0f * ShelfGridScale * u * u + (HorizonStretchPower + 1) * HorizonGridScale * Mathf.Pow(u, HorizonStretchPower);
    }
}
