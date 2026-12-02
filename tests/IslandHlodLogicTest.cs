using Godot;
using System;

public partial class IslandHlodLogicTest : SceneTree
{
    private static readonly IslandHlodAvailability Proxies = new(Near: false, Mid: true, Far: true);
    private static readonly IslandHlodAvailability FarOnly = new(Near: false, Mid: false, Far: true);

    public override void _Initialize() => Callable.From(Run).CallDeferred();

    private void Run()
    {
        try
        {
            VerifyProjection();
            VerifyHysteresis();
            VerifyTransition();
            VerifyFallback();
            GD.Print("Island HLOD projection, hysteresis, reversal and readiness passed.");
            Quit();
        }
        catch (InvalidOperationException error)
        {
            GD.PushError(error.Message);
            Quit(1);
        }
    }

    private void VerifyProjection()
    {
        var camera = new Camera3D { Current = true };
        Root.AddChild(camera);
        Require(IslandHlodView.TryCapture(camera, out var view), "Expected a drawable camera.");
        var ahead = new Aabb(new(-30f, -20f, -1400f), new(60f, 40f, 120f));
        var side = new Aabb(new(2500f, -20f, -1400f), ahead.Size);
        var planes = camera.GetFrustum();
        Require(IslandHlodView.IsInView(ahead, planes) && !IslandHlodView.IsInView(side, planes),
            "The island box must be tested against the camera frustum.");
        float normal = view.ErrorPixels(ahead, 1f);
        float factor = TelescopeItem.RaisedMagnification;
        camera.Fov = Mathf.RadToDeg(2f * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(camera.Fov) * 0.5f) / factor));
        Require(IslandHlodView.TryCapture(camera, out var telescope), "Expected a telescope projection.");
        Require(Mathf.IsEqualApprox(telescope.ErrorPixels(ahead, 1f), normal * factor),
            "The telescope must magnify the projected error at a fixed distance.");
        float expected = view.ForecastErrorPixels(ahead, Vector3.Zero, 1f, 1f);
        Require(Mathf.IsEqualApprox(expected, telescope.ForecastErrorPixels(ahead, Vector3.Zero, factor, 1f)),
            "Changing the lens during prefetch must not multiply the projected error again.");
        var returning = view with { Direction = -view.Direction };
        Require(returning.ForecastErrorPixels(ahead, view.Direction * 600f, 1f, 1f) > expected,
            "Prefetch must anticipate a nearer forecast position before the island is in frame.");
        camera.Free();
    }

    private static void VerifyHysteresis()
    {
        var site = new IslandHlodState();
        site.Select(1.2f, 0f, nearRequired: false, nearReady: false);
        Require(site.Desired == IslandVisualTier.Far, "The first view must allow Far below the promotion threshold.");
        site.Select(1.6f, 0f, nearRequired: false, nearReady: false);
        Require(site.Desired == IslandVisualTier.Mid, "Increasing screen error must request Mid.");
        site.Select(1.2f, 0f, nearRequired: false, nearReady: false);
        Require(site.Desired == IslandVisualTier.Mid, "Mid must persist inside the hysteresis band.");
        site.Select(0.9f, 0f, nearRequired: false, nearReady: false);
        Require(site.Desired == IslandVisualTier.Far, "Below the demotion threshold the island should return to Far.");
    }

    private static void VerifyTransition()
    {
        var site = new IslandHlodState();
        float quarter = IslandHlodState.TransitionSeconds * 0.25f;
        site.Select(0f, 0f, nearRequired: false, nearReady: false);
        site.Step(Proxies, quarter);
        site.Select(2f, 0f, nearRequired: false, nearReady: false);
        site.Step(Proxies, quarter * 2f);
        Require(site.IsTransitioning && site.Displayed == IslandVisualTier.Far &&
            Mathf.IsEqualApprox(site.MidCoverage, 0.5f), "A ready Mid should fade in over 120 ms.");
        site.Select(0f, 0f, nearRequired: false, nearReady: false);
        site.Step(Proxies, quarter);
        Require(site.IsTransitioning && Mathf.IsEqualApprox(site.MidCoverage, 0.25f),
            "Reversing the transition must continue from its current coverage.");
        site.Step(Proxies, quarter);
        Require(!site.IsTransitioning && site.Displayed == IslandVisualTier.Far, "Far should be steady after reversal.");
    }

    private static void VerifyFallback()
    {
        var site = new IslandHlodState();
        site.Select(8f, 2f, nearRequired: false, nearReady: false);
        site.Step(FarOnly, IslandHlodState.TransitionSeconds);
        Require(site.Desired == IslandVisualTier.Mid && site.Displayed == IslandVisualTier.Far,
            "A pending middle proxy must leave the far island visible.");
        site.Select(0f, 0f, nearRequired: true, nearReady: true);
        site.Step(Proxies with { Near = true }, 0f);
        Require(!site.IsTransitioning && site.Displayed == IslandVisualTier.Near,
            "A required and ready near coast must take over the same frame.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
