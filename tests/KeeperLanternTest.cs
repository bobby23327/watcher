using Godot;
using System;
using System.Threading.Tasks;

public partial class KeeperLanternTest : AsyncSceneTest
{
    private const float StepSeconds = 1f / 60f;
    private const float MinOutdoorWickRange = 16.0f;
    private const float MinOutdoorSpillRange = 26.0f;

    protected override async Task RunTest()
    {
        var lantern = GD.Load<PackedScene>("res://game/keeper/items/hurricane_lantern.tscn")
            .Instantiate<HurricaneLanternItem>();
        Root.AddChild(lantern);
        try
        {
            await ToSignal(this, SignalName.ProcessFrame);
            var wick = lantern.GetNode<OmniLight3D>("Wick");
            var spill = lantern.GetNode<OmniLight3D>("WideSpill");
            var halo = lantern.GetNode<MeshInstance3D>("Halo");

            CheckBaselineDualLight(lantern, wick, spill, halo);
            CheckLiftBoost(lantern, wick, spill);
            CheckShelterContainment(lantern, spill);
            CheckReducedFlashesStability(lantern, wick);
            CheckIgnitionAndToggle(lantern, wick, spill, halo);
            CheckImmersionAndIdleShutdown(lantern, wick, spill, halo);
        }
        finally
        {
            lantern.Free();
        }
        GD.Print("Keeper hurricane lantern optical reach, lift boost, shelter containment, accessibility, and immersion checks passed.");
        Quit();
    }

    private static void CheckBaselineDualLight(HurricaneLanternItem lantern, OmniLight3D wick, OmniLight3D spill,
        MeshInstance3D halo)
    {
        Require(lantern.Lit && wick.Visible && spill.Visible && halo.Visible,
            "A freshly lit hurricane lantern must enable its primary wick, wide spill, and atmospheric halo.");
        Require(wick.ShadowEnabled && !spill.ShadowEnabled,
            "Wick must cast shadows while WideSpill stays shadowless to preserve frame budget.");
        Require(lantern.CurrentWickRange >= MinOutdoorWickRange && lantern.CurrentSpillRange >= MinOutdoorSpillRange,
            $"Lantern outdoor reach fell below target: wick={lantern.CurrentWickRange:F1} m, spill={lantern.CurrentSpillRange:F1} m.");
        Require(lantern.IsProcessing(), "Active lit lantern should animate its optical state.");
    }

    private static void CheckLiftBoost(HurricaneLanternItem lantern, OmniLight3D wick, OmniLight3D spill)
    {
        lantern.SetEnvironment(0f, 3f, 0f, 0f, sheltered: false, daylight: 0f, reducedFlashes: true);
        lantern._Process(StepSeconds);
        float carryWickRange = wick.OmniRange;
        float carrySpillRange = spill.OmniRange;
        float carrySpillEnergy = spill.LightEnergy;

        lantern.SetEnvironment(1f, 3f, 0f, 0f, sheltered: false, daylight: 0f, reducedFlashes: true);
        lantern._Process(StepSeconds);
        Require(wick.OmniRange > carryWickRange + 2.0f && spill.OmniRange > carrySpillRange + 4.0f,
            "Raising the lantern did not meaningfully extend its illumination reach.");
        Require(spill.LightEnergy > carrySpillEnergy * 1.15f,
            "Raising the lantern did not brighten the wide spill.");
    }

    private static void CheckShelterContainment(HurricaneLanternItem lantern, OmniLight3D spill)
    {
        lantern.SetEnvironment(0f, 12f, 0.5f, 0.8f, sheltered: false, daylight: 0f, reducedFlashes: true);
        for (int i = 0; i < 60; i++) lantern._Process(StepSeconds);
        float outdoorRange = spill.OmniRange;

        lantern.SetEnvironment(0f, 0f, 0f, 0f, sheltered: true, daylight: 0f, reducedFlashes: true);
        for (int i = 0; i < 60; i++) lantern._Process(StepSeconds);
        float indoorRange = spill.OmniRange;

        Require(indoorRange < outdoorRange - 8.0f && indoorRange <= 14.5f,
            $"Sheltered lantern spill did not tighten to prevent wall bleed (outdoor={outdoorRange:F1} m, indoor={indoorRange:F1} m).");
    }

    private static void CheckReducedFlashesStability(HurricaneLanternItem lantern, OmniLight3D wick)
    {
        lantern.SetEnvironment(0f, 24f, 1f, 0.9f, sheltered: false, daylight: 0f, reducedFlashes: true);
        Vector3 rest = wick.Position;
        float minEnergy = float.PositiveInfinity, maxEnergy = float.NegativeInfinity;
        for (int i = 0; i < 120; i++)
        {
            lantern._Process(StepSeconds);
            Require(wick.Position.IsEqualApprox(rest), "ReducedFlashes failed to keep the wick shadow origin steady.");
            minEnergy = Mathf.Min(minEnergy, wick.LightEnergy);
            maxEnergy = Mathf.Max(maxEnergy, wick.LightEnergy);
        }
        float spread = (maxEnergy - minEnergy) / Mathf.Max(0.001f, maxEnergy);
        Require(spread < 0.03f, $"ReducedFlashes still produced excessive flicker spread ({spread:P1}).");
    }

    private static void CheckIgnitionAndToggle(HurricaneLanternItem lantern, OmniLight3D wick, OmniLight3D spill,
        MeshInstance3D halo)
    {
        lantern.SetEnvironment(0f, 4f, 0f, 0f, sheltered: false, daylight: 0f, reducedFlashes: false);
        lantern.Use(true, KeeperHand.Right);
        lantern.Use(false);
        Require(!lantern.Lit && !wick.Visible && !spill.Visible && !halo.Visible && !lantern.IsProcessing(),
            "Extinguishing the lantern left lights, halo, or _Process active.");

        lantern.Use(true, KeeperHand.Right);
        lantern.Use(false);
        Require(lantern.Lit && wick.Visible && spill.Visible && halo.Visible,
            "Relighting the lantern must immediately enable visibility for tests and rendering.");
        float initial = lantern.CurrentFlameIntensity;
        for (int i = 0; i < 20; i++) lantern._Process(StepSeconds);
        float settled = lantern.CurrentFlameIntensity;
        Require(initial < 0.45f && settled > 0.85f,
            $"Ignition envelope did not warm smoothly from {initial:F2} to {settled:F2}.");
    }

    private static void CheckImmersionAndIdleShutdown(HurricaneLanternItem lantern, OmniLight3D wick, OmniLight3D spill,
        MeshInstance3D halo)
    {
        lantern.Immerse(true);
        Require(lantern.Lit && !wick.Visible && !spill.Visible && !halo.Visible && !lantern.IsProcessing(),
            "Submerging the lantern did not hide all optical outputs and stop per-frame processing.");
        lantern.Immerse(false);
        Require(lantern.Lit && wick.Visible && spill.Visible && halo.Visible && lantern.IsProcessing(),
            "Surfacing did not restore the lit lantern.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
