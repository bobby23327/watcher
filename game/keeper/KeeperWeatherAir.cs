using Godot;
using static KeeperWeatherPose;

// Wind lean, braced stance, gust stagger and the cold or rain hunch, all in rig space.
internal sealed class KeeperWeatherAir
{
    private const float LeanOnsetSpeed = 3f, LeanFullSpeed = 22f, SustainResponse = 1.2f;
    private const float BraceResponse = 3f, BraceLeanBoost = .3f, BraceDropMeters = .012f;
    private const float UpwindShiftMeters = .010f;
    private static readonly float PelvisWindTilt = Mathf.DegToRad(2f), ChestWindTilt = Mathf.DegToRad(2.5f);
    private static readonly float BraceChestPitch = Mathf.DegToRad(1.2f), BracePelvisRoll = Mathf.DegToRad(1.5f);
    // About 0.5 s to settle at 10 rad/s and damping 0.8, inside the 0.6 s recovery budget.
    private const float StaggerFrequency = 10f, StaggerDamping = .8f, StaggerGain = .35f;
    private const float StaggerLimit = 1f, StaggerStep = 1f / 120;
    private const float StaggerShiftMeters = .015f;
    private static readonly float PelvisStaggerTilt = Mathf.DegToRad(1f), ChestStaggerTilt = Mathf.DegToRad(2f);
    private const float HunchResponse = 1.5f, RainForFullHunch = .45f, RainShare = .6f, ColdShare = .4f;
    private const float ShieldBoost = .5f, HunchDropMeters = .004f;
    private static readonly float HunchChestPitch = Mathf.DegToRad(3f), HunchHeadPitch = Mathf.DegToRad(2f);

    private Vector2 _sustained, _stagger, _staggerRate;
    private float _brace, _hunch, _gustLoad;

    internal (KeeperWeatherPose Stance, KeeperWeatherPose Hunch) Sample(in KeeperLayerContext context, float dt)
    {
        var air = context.Motion.Exposure;
        var downwind = Planar(air.Downwind);
        if (context.Reset) Seed(context.Motion, downwind);
        _sustained = KeeperWeatherFilter.Toward(_sustained, downwind * air.WindSpeed, SustainResponse, dt);
        _brace = KeeperWeatherFilter.Toward(_brace, context.Motion.Brace ? 1 : 0, BraceResponse, dt);
        _hunch = KeeperWeatherFilter.Toward(_hunch, HunchTarget(context.Motion), HunchResponse, dt);
        AdvanceStagger(downwind, air.GustLoad, dt);
        var basis = context.ToRig.Basis;
        var stance = WindLean(basis) + Brace(basis) +
            Lean(ToRig(basis, _stagger), PelvisStaggerTilt, ChestStaggerTilt, StaggerShiftMeters);
        return (stance, Pitch(0, -HunchChestPitch * _hunch, -HunchHeadPitch * _hunch, HunchDropMeters * _hunch));
    }

    private void Seed(KeeperHandMotion motion, Vector2 downwind)
    {
        _sustained = downwind * motion.Exposure.WindSpeed;
        _brace = motion.Brace ? 1 : 0;
        _hunch = HunchTarget(motion);
        _gustLoad = motion.Exposure.GustLoad;
        _stagger = _staggerRate = Vector2.Zero;
    }

    private static float HunchTarget(KeeperHandMotion motion)
    {
        var air = motion.Exposure;
        float discomfort = RainShare * Mathf.SmoothStep(0, RainForFullHunch, air.Rain) + ColdShare * air.Breath;
        return Mathf.Clamp(discomfort, 0, 1) * (motion.Shield ? 1 + ShieldBoost : 1);
    }

    private KeeperWeatherPose WindLean(Basis toRig)
    {
        float speed = _sustained.Length();
        if (speed <= 0) return default;
        float strength = Mathf.SmoothStep(LeanOnsetSpeed, LeanFullSpeed, speed) * (1 + BraceLeanBoost * _brace);
        var upwind = -ToRig(toRig, _sustained / speed) * strength;
        return Lean(upwind, PelvisWindTilt, ChestWindTilt, UpwindShiftMeters);
    }

    // Knees soften and the chest drops into the wind. The hips settle onto the downwind leg for a wider base,
    // and the chest rolls back so the shoulders stay level.
    private KeeperWeatherPose Brace(Basis toRig)
    {
        float speed = _sustained.Length();
        float side = speed > 0 ? ToRig(toRig, _sustained / speed).X : 0;
        var roll = Vector3.Back * (-BracePelvisRoll * side * _brace);
        var pitch = Pitch(0, -BraceChestPitch * _brace, HeadSteadying * BraceChestPitch * _brace, BraceDropMeters * _brace);
        return pitch + new KeeperWeatherPose(Vector3.Zero, roll, -roll, Vector3.Zero);
    }

    // Rising gust load kicks a damped spring downwind; falling load is the lull and adds nothing.
    private void AdvanceStagger(Vector2 downwind, float gustLoad, float dt)
    {
        float rise = Mathf.Max(0, gustLoad - _gustLoad);
        _gustLoad = gustLoad;
        float stiffness = StaggerFrequency * StaggerFrequency;
        _staggerRate += downwind * (stiffness * StaggerGain * rise);
        for (float remaining = dt; remaining > 0; remaining -= StaggerStep)
        {
            float step = Mathf.Min(StaggerStep, remaining);
            _staggerRate -= (stiffness * _stagger + 2 * StaggerDamping * StaggerFrequency * _staggerRate) * step;
            _stagger += _staggerRate * step;
        }
        _stagger = _stagger.LimitLength(StaggerLimit);
    }
}
