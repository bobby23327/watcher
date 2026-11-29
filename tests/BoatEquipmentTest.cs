using Godot;
using System;
using System.Threading.Tasks;

public partial class BoatEquipmentTest : AsyncSceneTest
{
    private const float Tick = 1f / 60f;
    private const float VolumeTolerance = 0.001f;
    private const string ViewPath = "res://game/voyage/boat/equipment/boat_bilge_view.tscn";
    private static readonly float[] LightIngress = [0.032f, -0.30f, 0f];

    protected override async Task RunTest()
    {
        CheckMassBalance();
        CheckAutomatic();
        CheckAutomaticCycles();
        CheckManual();
        CheckVoltage();
        CheckInvalidInputs();
        var view = GD.Load<PackedScene>(ViewPath).Instantiate<BoatBilgeView>();
        Root.AddChild(view);
        CheckSurface(view);
        await CheckPlayback(view);
        view.Free();
        await WaitFrames();
        GD.Print("Boat equipment passed volume balance, pump hysteresis, electrical transients, surface geometry and pause lifecycle.");
        Quit();
    }

    private static void CheckMassBalance()
    {
        var wet = new BoatBilge();
        wet.Advance(Tick, [-0.4f, 0f, BoatDeckFlood.EntryClearanceMeters], powered: true);
        Require(wet.Liters == 0f, "A crest below the rim admitted water.");
        var pumped = new BoatBilge();
        wet.Restore(50f);
        pumped.Restore(50f);
        pumped.Manual = true;
        double discharged = 0d;
        for (int i = 0; i < 210; i++)
        {
            wet.Advance(Tick, LightIngress, powered: false);
            pumped.Advance(Tick, LightIngress, powered: true);
            discharged += pumped.FlowLitersPerSecond * (double)Tick;
        }
        Require(wet.Liters > 51f && Math.Abs(wet.Liters - pumped.Liters - discharged) < VolumeTolerance,
            $"Inflow and discharge did not balance ({wet.Liters}, {pumped.Liters}, {discharged}).");
        wet.Advance(10f, [float.MaxValue], powered: true);
        Require(wet.Liters == BoatBilge.CapacityLiters && wet.FlowLitersPerSecond == BoatBilge.PumpLitersPerSecond,
            "Maximum overtopping exceeded reservoir capacity or suppressed the running pump.");
    }

    private static void CheckAutomatic()
    {
        var bilge = new BoatBilge();
        bilge.Restore(19.99f);
        Require(!bilge.Advance(Tick, [], powered: true), "Automatic pumping started below 20 L.");
        Require(bilge.Advance(0.1f, LightIngress, powered: true) && bilge.FlowLitersPerSecond is > 0f and < 1f,
            "The pump did not start at the instant the rim inflow crossed 20 L.");
        Require(!bilge.Advance(3f, [], powered: true) && bilge.FlowLitersPerSecond == BoatBilge.PumpLitersPerSecond,
            "Automatic pumping stopped below 20 L or repeated the startup event.");
        float volume = bilge.Liters;
        Require(!bilge.Advance(0f, LightIngress, powered: false) && bilge.PumpRunning && bilge.Liters == volume,
            "A zero-duration step altered the active pump or the retained water.");
        bilge.Advance(4f, [], powered: false);
        Require(!bilge.PumpRunning && bilge.Liters == volume, "An unpowered pump removed water.");
        Require(bilge.Advance(45f, [], powered: true) && bilge.Liters == 5f,
            "An armed automatic pump failed to resume after power returned or ran below its 5 L cutoff.");
        Require(!bilge.Advance(Tick, [], powered: true) && !bilge.PumpRunning && bilge.Liters == 5f,
            "Automatic pumping continued at the cutoff.");
    }

    private static void CheckAutomaticCycles()
    {
        const float Duration = 183f;
        const float Step = 0.125f;
        var coarse = new BoatBilge();
        var fine = new BoatBilge();
        coarse.Advance(Duration, LightIngress, powered: true);
        double discharged = 0d;
        for (int i = 0; i < Duration / Step; i++)
        {
            fine.Advance(Step, LightIngress, powered: true);
            discharged += fine.FlowLitersPerSecond * Step;
        }
        Require(Math.Abs(coarse.Liters - fine.Liters) < VolumeTolerance &&
            Math.Abs(coarse.FlowLitersPerSecond * Duration - discharged) < VolumeTolerance,
            "An automatic cycle lost or created volume when divided into physics steps.");
    }

    private static void CheckManual()
    {
        var bilge = new BoatBilge { Manual = true };
        Require(!bilge.Advance(Tick, [], powered: true) && !bilge.PumpRunning,
            "An empty manually operated pump produced flow or a startup event.");
        bilge.Restore(2.5f);
        Require(!bilge.Manual && !bilge.PumpRunning && bilge.FlowLitersPerSecond == 0f,
            "Restoring retained water also restored a held control or active pump.");
        bilge.Manual = true;
        Require(bilge.Advance(1f, [], powered: true) && bilge.Liters == 1.5f, "Manual operation did not remove 1 L/s.");
        bilge.Manual = false;
        Require(!bilge.Advance(1f, [], powered: true) && bilge.Liters == 1.5f && bilge.FlowLitersPerSecond == 0f,
            "Releasing the manual pump engaged its automatic latch below 5 L.");
        bilge.Manual = true;
        Require(bilge.Advance(2f, [], powered: true) && bilge.Liters == 0f && bilge.FlowLitersPerSecond == 0.75f,
            "The last partial step discharged more water than the reservoir contained.");
        Require(!bilge.Advance(Tick, [], powered: true) && bilge.FlowLitersPerSecond == 0f,
            "The manual pump kept discharging after the reservoir ran dry.");
    }

    private static void CheckVoltage()
    {
        var supply = new BoatElectrical();
        var isolated = new BoatElectrical();
        Require(supply.VoltageScale == 1f, "The idle circuit did not supply full voltage.");
        supply.Trigger(BoatElectricalLoad.Starter);
        float initial = supply.VoltageScale;
        supply.Advance(0.06f);
        float partial = supply.VoltageScale;
        isolated.Trigger(BoatElectricalLoad.Wiper);
        supply.Trigger(BoatElectricalLoad.Wiper);
        float overlapping = partial + isolated.VoltageScale - 1f;
        Require(initial < partial && partial < 1f && Mathf.IsEqualApprox(supply.VoltageScale, overlapping),
            "The overlapping load erased the previous load's independent recovery.");
        supply.Advance(0f);
        Require(Mathf.IsEqualApprox(supply.VoltageScale, overlapping), "A paused circuit recovered voltage.");
        supply.Advance(0.10f);
        isolated.Advance(0.10f);
        Require(supply.VoltageScale == isolated.VoltageScale && isolated.VoltageScale < 1f,
            "The starter failed to recover before the later wiper event.");
        foreach (var load in Enum.GetValues<BoatElectricalLoad>()) supply.Trigger(load);
        Require(Mathf.IsEqualApprox(supply.VoltageScale, 0.62f), "Simultaneous loads ignored the sag limit.");
        supply.Advance(0.15f);
        Require(supply.VoltageScale == 1f, "A single pulse persisted beyond 0.15 s.");
        supply.Trigger(BoatElectricalLoad.Bilge);
        supply.Reset();
        Require(supply.VoltageScale == 1f, "Reset retained a previous voyage's voltage transient.");
    }

    private static void CheckInvalidInputs()
    {
        var bilge = new BoatBilge();
        bilge.Restore(57f);
        RequireOutOfRange(() => bilge.Advance(-Tick, [], powered: true));
        RequireOutOfRange(() => bilge.Advance(Tick, [0.40f, float.NaN], powered: true));
        RequireOutOfRange(() => bilge.Restore(float.PositiveInfinity));
        RequireOutOfRange(() => bilge.Restore(BoatBilge.CapacityLiters + 1f));
        Require(bilge.Liters == 57f && !bilge.PumpRunning, "Invalid reservoir input partially mutated the state.");
        var supply = new BoatElectrical();
        RequireOutOfRange(() => supply.Trigger((BoatElectricalLoad)(-1)));
        RequireOutOfRange(() => supply.Advance(float.PositiveInfinity));
        Require(supply.VoltageScale == 1f, "Invalid electrical input altered the supply.");
    }

    private static void CheckSurface(BoatBilgeView view)
    {
        var mesh = view.GetNode<MeshInstance3D>("Surface");
        var material = (ShaderMaterial)mesh.MaterialOverride;
        var gravity = new Vector3(-3.1f, -9.81f, 2.6f);
        var min = material.GetShaderParameter("well_min").AsVector3();
        var max = material.GetShaderParameter("well_max").AsVector3();
        foreach (float volume in new[] { 12f, 110f, 270f })
        {
            view.Present(volume, 0f, gravity);
            var plane = material.GetShaderParameter("well_from_surface").AsTransform3D();
            float drawn = PlaneLiters(plane, min, max);
            Require(mesh.Visible && plane.Basis.Y.Dot(-gravity.Normalized()) > 0.9999f && Mathf.Abs(drawn - volume) < 0.3f,
                $"The apparent-gravity plane failed to enclose {volume} L ({drawn:F2} L, normal {plane.Basis.Y}).");
        }
        view.Present(0f, 0f, Vector3.Zero);
        Require(!mesh.Visible, "An empty well drew a water surface.");
    }

    private static float PlaneLiters(Transform3D frame, Vector3 min, Vector3 max)
    {
        const int Steps = 72;
        var size = max - min;
        var up = frame.Basis.Y;
        double total = 0d;
        for (int row = 0; row < Steps; row++)
        for (int column = 0; column < Steps; column++)
        {
            float x = min.X + size.X * ((column + 0.5f) / Steps) - frame.Origin.X;
            float z = min.Z + size.Z * ((row + 0.5f) / Steps) - frame.Origin.Z;
            float y = frame.Origin.Y - (up.X * x + up.Z * z) / up.Y;
            total += Mathf.Clamp(y - min.Y, 0f, size.Y);
        }
        return (float)(total * size.X * size.Z * 1000d / (Steps * Steps));
    }

    private async Task CheckPlayback(BoatBilgeView view)
    {
        var jet = view.GetNode<MeshInstance3D>("Discharge");
        var material = (ShaderMaterial)jet.MaterialOverride;
        var pump = view.GetNode<AudioStreamPlayer3D>("PumpVoice");
        view.Present(32f, 0.42f, Vector3.Down);
        Require(jet.Visible && pump.Playing && material.GetShaderParameter("flow_scale").AsSingle() == 0.42f,
            "Actual discharge flow failed to start the water column or its positional audio.");
        await WaitFrames();
        Paused = true;
        float cycle = material.GetShaderParameter("flow_cycle").AsSingle();
        await WaitFrames();
        Require(cycle > 0f && material.GetShaderParameter("flow_cycle").AsSingle() == cycle && pump.StreamPaused,
            "The discharge animation or pump audio continued while the scene was paused.");
        Paused = false;
        await WaitFrames();
        Require(material.GetShaderParameter("flow_cycle").AsSingle() != cycle && !pump.StreamPaused,
            "A live discharge failed to resume after scene pause.");
        view.Present(31f, 0f, Vector3.Down);
        Require(!jet.Visible && !pump.Playing, "Zero flow left a discharge column or pump tone.");
        view.Present(31f, 1f, Vector3.Down);
        Root.RemoveChild(view);
        Require(!pump.Playing && pump.Stream == null, "Removing the boat left a pump audio stream active.");
        Root.AddChild(view);
        view.Present(31f, 1f, Vector3.Down);
        Require(jet.Visible && pump.Playing, "Re-entering the scene left a live pump silent.");
        await WaitFrames();
        view.Present(31f, 0f, Vector3.Down);
    }

    private async Task WaitFrames()
    {
        for (int i = 0; i < 3; i++) await ToSignal(this, SignalName.ProcessFrame);
    }

    private static void RequireOutOfRange(Action action)
    {
        try { action(); }
        catch (ArgumentOutOfRangeException) { return; }
        throw new InvalidOperationException("Out-of-range equipment input was accepted.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
