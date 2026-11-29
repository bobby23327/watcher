using Godot;
using System;
using System.Threading.Tasks;

public partial class BoatHelmActuationTest : AsyncSceneTest
{
    private const float Tick = 1f / 60f;

    protected override Task RunTest()
    {
        CheckHeldLever();
        CheckReversal();
        CheckIgnition();
        CheckWheel();
        CheckPropellerLoad();
        GD.Print("BoatHelmActuationTest passed continuous lever, shift interlock, ignition, steering and engine load.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckHeldLever()
    {
        var helm = new BoatHelm();
        Step(helm, new(0f, 1f), 15);
        Require(helm.Gear == BoatGear.Ahead && helm.Throttle > 0f, "No forward propulsion within 0.25 seconds.");
        float demand = helm.LeverDemand;
        Step(helm, default, 600);
        Require(helm.LeverDemand == demand && helm.Throttle > 0f, "Releasing input must maintain the lever.");
        Step(helm, default, 1, permitted: false);
        Require(helm.Gear == BoatGear.Neutral && helm.LeverDemand == 0f, "Interlocking must clear propulsion.");
    }

    private static void CheckReversal()
    {
        var helm = new BoatHelm();
        Step(helm, new(0f, 1f), 70);
        int neutralTicks = 0;
        for (int i = 0; i < 160; i++)
        {
            Step(helm, new(0f, -1f), 1);
            neutralTicks += helm.Gear == BoatGear.Neutral ? 1 : 0;
            if (helm.Gear == BoatGear.Astern) break;
        }
        Require(neutralTicks >= 8 && helm.Gear == BoatGear.Astern && helm.Throttle < 0f,
            "A direction change must engage astern after dwelling in neutral.");
    }

    private static void CheckIgnition()
    {
        var helm = new BoatHelm();
        Step(helm, new(0f, 1f), 70);
        Require(!helm.ToggleEngine() && helm.Throttle == 0f, "Stopping must cut thrust immediately.");
        Require(helm.ToggleEngine(), "The next press must engage the starter.");
        Step(helm, new(0f, 1f), 40);
        Require(helm.Engine.Mode == BoatEngineMode.Running && helm.Throttle == 0f, "Restarted into a held throttle input.");
        Step(helm, default, 1);
        Step(helm, new(0f, 1f), 15);
        Require(helm.Throttle > 0f, "Fresh throttle input after the starter must engage propulsion.");
    }

    private static void CheckWheel()
    {
        var helm = new BoatHelm();
        Step(helm, new(.75f, 0f), 50);
        Step(helm, default, 30);
        Require(Mathf.Abs(helm.Steering - .75f) < .01f, "Stationary helm must retain some slack at its given angle.");
        Step(helm, default, 38, speed: 12f);
        Require(Mathf.Abs(helm.Steering) < .01f, "Hull motion must center the rudder on release.");
        helm.KickWheel(-1f);
        Require(helm.Steering < -.01f, "Side pressure must deflect the wheel in the direction of its load.");
    }

    private static void CheckPropellerLoad()
    {
        var engine = new BoatEngine();
        for (int i = 0; i < 60; i++) engine.Step(1f, 1f, 1f, Tick);
        float loaded = engine.Rpm;
        for (int i = 0; i < 20; i++) engine.Step(1f, 0f, 0f, Tick);
        Require(engine.Rpm > loaded + 300f, "An airborne propeller must rev up.");
        engine.ApplyBowLoad(1f);
        for (int i = 0; i < 20; i++) engine.Step(1f, 1f, 1f, Tick);
        Require(engine.Rpm < loaded, "Propeller re-entry and impact must produce a short RPM dip.");
    }

    private static void Step(BoatHelm helm, HelmIntent intent, int count, bool permitted = true, float speed = 0f)
    {
        for (int i = 0; i < count; i++)
        {
            helm.Step(intent, permitted, speed, Tick);
            helm.Engine.Step(helm.Throttle, 1f, Mathf.Abs(helm.Throttle), Tick);
        }
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
}
