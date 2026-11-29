using Godot;
using System;
using System.Threading.Tasks;
using System.Linq;

public partial class OvertoppingTest : AsyncSceneTest
{
    protected override Task RunTest()
    {
        var quay = new Node3D { Position = new(17, 4, -31), RotationDegrees = new(0, 56, 0) };
        var eye = new Camera3D();
        Root.AddChild(quay);
        Root.AddChild(eye);
        eye.GlobalPosition = quay.GlobalPosition + Vector3.Up * 2;
        float water = quay.GlobalPosition.Y - 1;
        Vector2 sampled = default;
        var lane = new JettyOvertopping(quay, point => { sampled = point; return water; });
        VerifyRunup(lane, quay, eye, ref water);
        var probe = quay.ToGlobal(new(0, OvertoppingBore.LipY, OvertoppingBore.LipZ + 2.8f));
        Require(sampled.IsEqualApprox(new(probe.X, probe.Z)), "The sample did not follow the rotated jetty.");
        lane.Release();
        quay.QueueFree();
        eye.QueueFree();
        VerifyShader("spindrift_process.gdshader", "observer_heading");
        VerifyShader("spume_surface.gdshader", "particle_lifetime_s");
        VerifyShader("spume_process.gdshader", "pane_count");
        VerifyShader("overtopping/green_water.gdshader", "bore");
        VerifyPanels();
        VerifyVoyageSuspension();
        if (OS.GetCmdlineUserArgs().Contains("--storm-sea")) VerifyStormSea();
        GD.Print("Overtopping passed: translated and rotated quay, advancing crest, finite footprint, hold, trough and cut.");
        Quit();
        return Task.CompletedTask;
    }

    private static void VerifyRunup(JettyOvertopping lane, Node3D quay, Camera3D eye, ref float water)
    {
        var foot = quay.ToGlobal(new(0, 0, OvertoppingBore.LipZ - 1.5f));
        lane.Update(0, 1, eye);
        water = quay.GlobalPosition.Y + 0.45f;
        lane.Update(0.2f, 1, eye);
        Require(lane.LoadAt(foot) == 0, "The inland deck was hit before the bore reached it.");
        lane.Update(0.55f, 1, eye);
        lane.Update(0.75f, 1, eye);
        float load = lane.LoadAt(foot);
        Require(load > 0.15f, "The rising crest failed to cross the lip.");
        Require(lane.LoadAt(foot + Vector3.Up * 2) == 0 && lane.LoadAt(foot + quay.GlobalBasis.X * 2) == 0,
            "Water reached a dry height or neighboring path.");
        Require(lane.Apply(foot, Vector3.Zero).Dot(-quay.GlobalBasis.Z) > 0, "The water should push inland.");
        lane.Update(0.75f, 1, eye);
        Require(lane.LoadAt(foot) == load, "The same environment tick moved the water.");
        for (int i = 8; i <= 50; i++) lane.Update(i * 0.1f, 1, eye);
        Require(lane.LoadAt(foot) == 0, "The standing water repeatedly fired without a trough.");
        water = quay.GlobalPosition.Y - 0.4f;
        lane.Update(5.2f, 1, eye);
        water = quay.GlobalPosition.Y + 0.45f;
        lane.Update(5.4f, 1, eye);
        lane.Update(5.95f, 1, eye);
        Require(lane.LoadAt(foot) > 0, "A second crest failed to follow a trough.");
        lane.Update(5.95f, 0, eye);
        Require(lane.Apply(foot, quay.GlobalBasis.X) == quay.GlobalBasis.X, "Clearing weather kept the route blocked.");
    }

    private void VerifyVoyageSuspension()
    {
        var sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        var quay = new Node3D { Position = new(-90f, 0f, -85f) };
        var eye = new Camera3D { Position = quay.Position + Vector3.Up * 2f };
        Root.AddChild(sea);
        Root.AddChild(quay);
        Root.AddChild(eye);
        eye.MakeCurrent();
        sea.SetProcess(false);
        sea.EnableVoyage();
        sea.SetSeaState(Vector2.Right);
        var surf = sea.GetNode<Surf>("Surf");
        surf.BindOvertopping(quay, sea);
        var foot = quay.ToGlobal(new(0, 0, OvertoppingBore.LipZ - 1.5f));
        var sheet = quay.GetNode<MeshInstance3D>("OvertoppingWater");
        CheckRetreatFromBore(sea, surf, sheet, eye, foot);
        sea.Free();
        quay.Free();
        eye.Free();
    }

    private static void CheckRetreatFromBore(Ocean sea, Surf surf, MeshInstance3D sheet, Camera3D eye, Vector3 foot)
    {
        StartBore(sea);
        Require(sheet.Visible && surf.OvertoppingLoadAt(foot) > 0f, "The voyage suspension fixture did not start a green-water bore.");
        var near = eye.Position;
        eye.Position += Vector3.Right * 4096f;
        sea._Process(0);
        Require(!surf.Visible && !sheet.Visible && surf.OvertoppingLoadAt(foot) == 0f,
            "Suspending the coast left the quay sheet or its force active.");
        eye.Position = near;
        sea._Process(0);
        Require(surf.Visible && !sheet.Visible && surf.OvertoppingLoadAt(foot) == 0f,
            "Resuming coastal observation replayed the suspended bore.");
        StartBore(sea);
        Require(sheet.Visible && surf.OvertoppingLoadAt(foot) > 0f, "The resumed coast could not admit a new crest.");
    }

    private static void StartBore(Ocean sea)
    {
        sea.SetTideLevel(-4f);
        sea._Process(0.1);
        sea.SetTideLevel(4f);
        sea._Process(0.1);
        sea._Process(0.4);
    }

    private void VerifyStormSea()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(station);
        var sea = station.Ocean.Sea;
        var jetty = station.Coast.Harbour.GetNode<Node3D>("SupplyJetty");
        var eye = new Camera3D { Position = jetty.GlobalPosition + Vector3.Up * 2 };
        Root.AddChild(eye);
        eye.MakeCurrent();
        var surf = sea.GetNode<Surf>("Surf");
        sea.SetSeaState(Vector2.Right);
        sea.SetAirVelocity(new(21, -8));
        sea.SetTideLevel(0.4f);
        SampleStorm(sea, surf, jetty);
        station.Free();
        eye.Free();
    }

    private static void SampleStorm(Ocean sea, Surf surf, Node3D jetty)
    {
        var foot = jetty.ToGlobal(new(0, 0, OvertoppingBore.LipZ - 1.5f));
        var lead = jetty.ToGlobal(new(0, 0, OvertoppingBore.LipZ + 2.8f));
        int wet = 0, arrivals = 0;
        bool sweeping = false;
        float maximum = float.NegativeInfinity;
        for (int i = 0; i < 2000; i++)
        {
            sea._Process(0.1);
            maximum = Mathf.Max(maximum, sea.SampleHeight(new(lead.X, lead.Z)));
            bool contact = surf.OvertoppingLoadAt(foot) > 0.05f;
            if (contact && !sweeping) arrivals++;
            if (contact) wet++;
            sweeping = contact;
        }
        GD.Print($"Storm sea: crest {maximum:F3} m, {arrivals} fronts, {wet}/2000 flooded samples at the supply jetty.");
        Require(arrivals >= 1 && wet < 1300, "Natural storm waves must leave both flooded and passable intervals.");
    }

    private static void VerifyShader(string relative, string input)
    {
        var shader = GD.Load<Shader>("res://world/weather/" + relative);
        Require(shader.GetShaderUniformList().Any(entry => entry.AsGodotDictionary()["name"].AsString() == input),
            $"{relative} did not compile its {input} uniform.");
    }

    private static void VerifyPanels()
    {
        using var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/spume_process.gdshader") };
        var glass = GD.Load<Mesh>("res://world/lighthouse/models/LanternGlass.obj");
        SpumePanes.Bind(material, glass.GetFaces());
        Require(material.GetShaderParameter("pane_count").AsInt32() == 12, "The lamp room should have twelve distinct panes.");
    }

    private static void Require(bool pass, string message)
    {
        if (!pass) throw new InvalidOperationException(message);
    }
}
