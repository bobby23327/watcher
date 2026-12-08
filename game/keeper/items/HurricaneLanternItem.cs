using Godot;
using System;

public partial class HurricaneLanternItem : HandheldItem
{
    private static readonly StringName WickLit = "wick_lit";
    private static readonly StringName FlameIntensity = "flame_intensity";
    private static readonly StringName FlameMotion = "flame_motion";
    private static readonly StringName HaloState = "halo_state";
    private static readonly Vector3 WickRestPosition = new(0f, 0.094f, 0f);
    private static readonly Color WickDeepColor = new(1f, 0.60f, 0.25f, 1f);
    private static readonly Color WickBrightColor = new(1f, 0.78f, 0.45f, 1f);
    private static readonly Color SpillDeepColor = new(1f, 0.52f, 0.20f, 1f);
    private static readonly Color SpillBrightColor = new(1f, 0.68f, 0.34f, 1f);

    private const float BaseWickEnergy = 1.28f;
    private const float BaseSpillEnergy = 0.56f;
    private const float BaseWickRange = 16.5f;
    private const float RaisedWickRange = 19.5f;
    private const float BaseSpillRange = 28.0f;
    private const float RaisedSpillRange = 34.0f;
    private const float ShelteredSpillRange = 14.0f;
    private const float ShelteredSpillEnergyScale = 0.78f;
    private const float ShelterBlendSpeed = 3.5f;
    private const float BaseWickFogEnergy = 0.68f;
    private const float DenseMistWickFogEnergy = 0.46f;
    private const float IgnitionDurationSeconds = 0.24f;
    private const float LiftWickEnergyBoost = 0.15f;
    private const float LiftSpillEnergyBoost = 0.24f;
    private const float MaxWickJitterMeters = 0.0022f;
    private const float DaylightHaloFloor = 0.14f;
    private const float PhaseWrapRadians = Mathf.Tau * 64f;

    private OmniLight3D _wick;
    private OmniLight3D _wideSpill;
    private MeshInstance3D _glass;
    private MeshInstance3D _halo;
    private Vector2 _flameLean;
    private Vector2 _targetLean;
    private float _phase;
    private float _ignition = 1f;
    private float _liftWeight;
    private float _agitation;
    private float _wetness;
    private float _daylight;
    private float _shelterBlend;
    private bool _sheltered;
    private bool _reducedFlashes;
    private bool _underwater;

    public bool Lit { get; private set; } = true;
    internal uint UseSerial { get; private set; }
    internal float CurrentWickRange => _wick?.OmniRange ?? BaseWickRange;
    internal float CurrentSpillRange => _wideSpill?.OmniRange ?? BaseSpillRange;
    internal float CurrentFlameIntensity { get; private set; } = 1f;
    internal float CurrentLiftWeight => _liftWeight;

    public override void _Ready()
    {
        _wick = GetNode<OmniLight3D>("Wick");
        _wideSpill = GetNode<OmniLight3D>("WideSpill");
        _glass = GetNode<MeshInstance3D>("Model/Housing");
        _halo = GetNode<MeshInstance3D>("Halo");
        _ignition = Lit ? 1f : 0f;
        PresentFlame(immediate: true);
    }

    public override void _Process(double elapsed)
    {
        if (!IsVisibleInTree() || !Lit || _underwater) return;
        float dt = (float)elapsed;
        if (dt <= 0f || !float.IsFinite(dt)) return;
        StepOptics(dt);
    }

    protected override void OnUseChanged(bool pressed)
    {
        if (!pressed) return;
        UseSerial++;
        bool nextLit = !Lit;
        Lit = nextLit;
        _ignition = nextLit ? (_reducedFlashes ? 1f : 0.22f) : 0f;
        if (_wick != null) PresentFlame(immediate: false);
    }

    protected override void OnImmersionChanged(bool immersed)
    {
        _underwater = immersed;
        if (_wick != null) PresentFlame(immediate: true);
    }

    protected override void OnDynamics(Vector3 localAcceleration, Vector3 localWind, float delta)
    {
        // Flame tilts opposite lateral acceleration (buoyancy) and softly downwind through vents.
        var lean = new Vector2(-localAcceleration.X * 0.085f + localWind.X * 0.025f,
            -localAcceleration.Z * 0.085f + localWind.Z * 0.025f);
        float length = lean.Length();
        if (length > 1f) lean /= length;
        _targetLean = lean;
    }

    internal void RestoreLit(bool lit)
    {
        Lit = lit;
        _ignition = lit ? 1f : 0f;
        if (_wick != null) PresentFlame(immediate: true);
    }

    internal void SetEnvironment(float liftWeight, float windSpeed, float gustLoad, float rain,
        bool sheltered, float daylight, bool reducedFlashes)
    {
        _liftWeight = Mathf.Clamp(liftWeight, 0f, 1f);
        _sheltered = sheltered;
        _daylight = Mathf.Clamp(daylight, 0f, 1f);
        _reducedFlashes = reducedFlashes;
        float exposedWind = sheltered ? 0f : Mathf.SmoothStep(2.5f, 22f, windSpeed);
        float stormBoost = sheltered ? 0f : Mathf.Clamp(gustLoad * 0.45f, 0f, 0.45f);
        _agitation = Mathf.Clamp(exposedWind * 0.72f + stormBoost, 0f, 1f);
        _wetness = sheltered ? 0f : Mathf.Clamp(rain * 1.15f, 0f, 1f);
    }

    private void PresentFlame(bool immediate)
    {
        bool active = Lit && !_underwater;
        _wick.Visible = active;
        _wideSpill.Visible = active;
        _halo.Visible = active;
        _glass.SetInstanceShaderParameter(WickLit, active);
        SetProcess(active);
        if (!active)
        {
            CurrentFlameIntensity = 0f;
            _wick.Position = WickRestPosition;
            _glass.SetInstanceShaderParameter(FlameIntensity, 0f);
            _glass.SetInstanceShaderParameter(FlameMotion, new Vector4(0f, 0f, 0f, _wetness));
            _halo.SetInstanceShaderParameter(HaloState, Vector4.Zero);
            return;
        }
        if (immediate) _ignition = 1f;
        ApplyOpticalState(ComputeFlicker(out float warmth), warmth);
    }

    private void StepOptics(float dt)
    {
        _phase = (_phase + dt) % PhaseWrapRadians;
        if (_ignition < 1f) _ignition = Mathf.MoveToward(_ignition, 1f, dt / IgnitionDurationSeconds);
        _shelterBlend = Mathf.MoveToward(_shelterBlend, _sheltered ? 1f : 0f, dt * ShelterBlendSpeed);
        float follow = 1f - Mathf.Exp(-10f * dt);
        _flameLean = _flameLean.Lerp(_reducedFlashes ? Vector2.Zero : _targetLean, follow);
        _targetLean = _targetLean.Lerp(Vector2.Zero, 1f - Mathf.Exp(-6f * dt));
        ApplyOpticalState(ComputeFlicker(out float warmth), warmth);
    }

    private float ComputeFlicker(out float warmth)
    {
        float ignitionCurve = IgnitionEnvelope(_ignition);
        float slowWave = Mathf.Sin(_phase * 2.9f) * 0.48f + Mathf.Sin(_phase * 5.3f + 1.2f) * 0.32f;
        float fastWave = Mathf.Sin(_phase * 13.1f + 0.7f) * 0.14f + Mathf.Sin(_phase * 21.7f + 2.4f) * 0.06f;
        float wave = slowWave + fastWave;
        float amplitude = _reducedFlashes ? 0.008f : Mathf.Lerp(0.024f, 0.062f, _agitation);
        float flicker = 1f + wave * amplitude;
        warmth = Mathf.Clamp(0.50f + 0.42f * wave + 0.18f * _liftWeight, 0f, 1f);
        return ignitionCurve * flicker;
    }

    private float IgnitionEnvelope(float progress)
    {
        if (_reducedFlashes || progress >= 1f) return 1f;
        float rise = Mathf.SmoothStep(0f, 0.72f, progress);
        // Subtle kerosene puff overshoot right as the vapor catches, settling cleanly to steady burn.
        float flare = 0.16f * Mathf.Sin(Mathf.Pi * Mathf.SmoothStep(0.35f, 1f, progress));
        return Mathf.Lerp(0.22f, 1f, rise) + flare;
    }

    private void ApplyOpticalState(float pulse, float warmth)
    {
        CurrentFlameIntensity = pulse * (1f + 0.08f * _liftWeight);
        float wickEnergy = BaseWickEnergy * pulse * (1f + LiftWickEnergyBoost * _liftWeight);
        float outdoorSpillEnergy = BaseSpillEnergy * pulse * (1f + LiftSpillEnergyBoost * _liftWeight);
        float spillEnergy = outdoorSpillEnergy * Mathf.Lerp(1f, ShelteredSpillEnergyScale, _shelterBlend);
        float outdoorSpillRange = Mathf.Lerp(BaseSpillRange, RaisedSpillRange, _liftWeight);
        _wick.LightEnergy = wickEnergy;
        _wideSpill.LightEnergy = spillEnergy;
        _wick.OmniRange = Mathf.Lerp(BaseWickRange, RaisedWickRange, _liftWeight);
        _wideSpill.OmniRange = Mathf.Lerp(outdoorSpillRange, ShelteredSpillRange, _shelterBlend);
        _wick.LightColor = WickDeepColor.Lerp(WickBrightColor, warmth);
        _wideSpill.LightColor = SpillDeepColor.Lerp(SpillBrightColor, warmth);
        _wick.LightVolumetricFogEnergy = Mathf.Lerp(BaseWickFogEnergy, DenseMistWickFogEnergy, _wetness);
        ApplyWickMotion(pulse, warmth);
    }

    private void ApplyWickMotion(float pulse, float warmth)
    {
        if (_reducedFlashes)
        {
            _wick.Position = WickRestPosition;
        }
        else
        {
            float jitterScale = MaxWickJitterMeters * Mathf.Lerp(0.45f, 1f, _agitation);
            var drift = new Vector3(
                Mathf.Sin(_phase * 6.7f) * jitterScale + _flameLean.X * 0.0028f,
                Mathf.Sin(_phase * 9.3f + 0.8f) * jitterScale * 0.65f,
                Mathf.Cos(_phase * 5.9f + 1.7f) * jitterScale + _flameLean.Y * 0.0028f);
            _wick.Position = WickRestPosition + drift;
        }
        _glass.SetInstanceShaderParameter(FlameIntensity, CurrentFlameIntensity);
        _glass.SetInstanceShaderParameter(FlameMotion, new Vector4(_flameLean.X, _flameLean.Y,
            _reducedFlashes ? 0f : _agitation, _wetness));
        UpdateHalo(pulse, warmth);
    }

    private void UpdateHalo(float pulse, float warmth)
    {
        float effectiveDay = _sheltered ? _daylight * 0.18f : _daylight;
        float nightGain = Mathf.Lerp(1f, DaylightHaloFloor, Mathf.SmoothStep(0.10f, 0.65f, effectiveDay));
        float mistSpread = Mathf.Clamp(0.22f + _wetness * 0.68f + (_sheltered ? 0.08f : 0f), 0f, 1f);
        float haloStrength = pulse * nightGain * (1f + 0.10f * _liftWeight);
        _halo.SetInstanceShaderParameter(HaloState, new Vector4(haloStrength, mistSpread, warmth, 0f));
    }
}
