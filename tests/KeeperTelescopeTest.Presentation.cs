using Godot;
using System.Threading.Tasks;

public partial class KeeperTelescopeTest
{
    private ShaderMaterial ScopeGlass => (ShaderMaterial)_scope.GetNode<ColorRect>("View/Glass").Material;

    private async Task CheckRaisePresentation()
    {
        var glass = ScopeGlass;
        float peakBlur = 0f, peakPitch = 0f;
        for (int i = 0; i < 30; i++)
        {
            await Frames(1);
            peakBlur = Mathf.Max(peakBlur, glass.GetShaderParameter("defocus").AsSingle());
            peakPitch = Mathf.Max(peakPitch, Mathf.RadToDeg(_scope.SeatOvershootRadians));
        }
        Require(peakBlur > .55f && glass.GetShaderParameter("defocus").AsSingle() == 0f,
            $"The opening focus pulse peaked at {peakBlur:F2} and did not resolve as expected.");
        Require(peakPitch is > .35f and <= .4f && _scope.SeatOvershootRadians == 0f,
            $"The telescope seating pitch peaked at {peakPitch:F3} degrees or did not return to zero.");
    }

    private async Task CheckFocusSweep()
    {
        const KeeperHand hand = KeeperHand.Right;
        var horizon = -Player.Lens.GlobalBasis.Z.Slide(Vector3.Up).Normalized();
        await AimAt(Player.Lens.GlobalPosition + 100f * (horizon + Vector3.Up));
        await Frames(8);
        var target = new StaticBody3D { Position = Player.Lens.GlobalPosition - Player.Lens.GlobalBasis.Z * 14f };
        target.AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = .7f } });
        Game.AddChild(target);
        Use(true, hand: hand);
        try
        {
            await Frames(32);
            var glass = ScopeGlass;
            Require(_scope.IsPhysicsProcessing() && glass.GetShaderParameter("defocus").AsSingle() == 0f,
                "The steady raised telescope must range with a sharp image.");
            await SweepOffTarget(glass);
            await Frames(14);
            Require(glass.GetShaderParameter("defocus").AsSingle() == 0f, "Distant focus did not settle after the sweep.");
            await CheckReducedOptics(glass);
        }
        finally
        {
            Use(false, hand: hand);
            target.QueueFree();
        }
        Require(!_scope.IsPhysicsProcessing(), "Releasing the telescope left its range query running.");
    }

    private async Task SweepOffTarget(ShaderMaterial glass)
    {
        const string look = "patrol_look_right";
        Input.ActionPress(look);
        try
        {
            await Until(() => glass.GetShaderParameter("defocus").AsSingle() > .55f,
                "Sweeping from the foreground target into the distance did not refocus.");
        }
        finally { Input.ActionRelease(look); }
    }

    private async Task CheckReducedOptics(ShaderMaterial glass)
    {
        Player.ApplyCameraComfort(Player.Comfort with { ReducedMotion = true });
        await Frames(4);
        Require(!_scope.IsPhysicsProcessing() && !glass.GetShaderParameter("dispersion").AsBool()
            && glass.GetShaderParameter("defocus").AsSingle() == 0f && _scope.SeatOvershootRadians == 0f,
            "Reduced Motion left an optical animation or the ranging query active.");
        Require(_scope.ViewVisible && _scope.Magnification == Magnified, "Reduced Motion changed basic telescope use.");
        Player.ApplyCameraComfort(Player.Comfort with { ReducedMotion = false });
    }

    private static void CheckCondensation()
    {
        const float shortExposure = .25f, longExposure = 3f;
        foreach (var air in new[] { new PatrolExposure { Breath = 1f }, new PatrolExposure { Rain = 1f } })
        {
            var optics = new TelescopeOptics();
            optics.Advance(shortExposure, air, breath: 0f, atEye: true);
            Require(optics.Effects.Condensation is > 0f and < .10f, "Cold or rain should begin condensing gradually.");
            optics.Advance(longExposure, air, breath: 0f, atEye: true);
            Require(optics.Effects.Condensation > .90f, "Prolonged cold or rain did not mist the objective.");
            optics.Advance(shortExposure, default, breath: 0f, atEye: true);
            Require(optics.Effects.Condensation is > .70f and < .90f, "Dry cover should clear mist gradually.");
            optics.Advance(longExposure, default, breath: 0f, atEye: true);
            Require(optics.Effects.Condensation == 0f, "Lens mist persisted in dry cover.");
            CheckBreathClearsLens(air);
        }
    }

    private static void CheckBreathClearsLens(PatrolExposure exposure)
    {
        var optics = new TelescopeOptics();
        optics.Advance(3f, exposure, breath: 1f, atEye: true);
        float misted = optics.Effects.Condensation;
        optics.Advance(.4f, exposure, breath: -1f, atEye: true);
        float vented = optics.Effects.Condensation;
        Require(vented < misted * .5f, "Exhaling did not clear the eyecup while it was still raised in cold or rain.");
        optics.Advance(.4f, exposure, breath: 1f, atEye: true);
        Require(optics.Effects.Condensation > vented + .10f, "The lens failed to mist again in continuing cold or rain.");
    }
}
