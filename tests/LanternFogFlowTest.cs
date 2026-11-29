using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class LanternFogFlowTest : AsyncSceneTest
{
    private const int Samples = 220;
    private const float Storm = 1f;
    private static readonly Vector3 Door = new(0.25f, 13.02f, 2.75f);
    private static readonly Vector3 Machinery = new(0.25f, 13.52f, 0.25f);
    private static readonly Vector3 OpenGallery = new(0.25f, 13.02f, 4.75f);
    private FogVolume _volume;
    private LanternFogFlow _flow;

    protected override async Task RunTest()
    {
        TestImpermeability();
        TestTransport();
        await TestMarineWind();
        if (RenderingServer.GetRenderingDevice() != null)
            await CheckRenderer();
        Quit();
    }

    private static void TestImpermeability()
    {
        var domain = new LanternFlowDomain();
        var airflow = new LanternAirflow(domain);
        airflow.SetVentilation(4.5f, LanternAirflow.PresetVentilation(new Vector2(Storm, 0f)));
        int glass = LanternFlowDomain.Index(13, 6, 6);
        int door = LanternFlowDomain.Index(13, 6, 18);
        Check(!domain.FaceOpen[2][glass], "Northern glass should close its normal flux.");
        Check(domain.FaceOpen[2][door], "The opening in the southern bay must admit air.");
        Check(MathF.Abs(airflow.Velocity[2][door]) > 0.02f, "Southern doorway has no exchange flow.");
        double squaredDivergence = 0;
        foreach (int i in domain.Cells)
        {
            float divergence = 0;
            for (int axis = 0; axis < LanternFlowDomain.Strides.Length; axis++)
            {
                float outgoing = airflow.Velocity[axis][i];
                Check(domain.FaceOpen[axis][i] || outgoing == 0f, "Flow crossed a closed face.");
                divergence += outgoing - airflow.Velocity[axis][i - LanternFlowDomain.Strides[axis]];
            }
            squaredDivergence += divergence * divergence;
        }
        double rms = Math.Sqrt(squaredDivergence / domain.Cells.Length);
        GD.Print($"Projected velocity divergence RMS {rms:F4} m/s per cell.");
        Check(rms < 0.08, "Projection left excessive divergence.");
        TestCourantNumber(domain, airflow);
        TestWindTurn(domain, airflow);
    }

    private static void TestWindTurn(LanternFlowDomain domain, LanternAirflow airflow)
    {
        var east = Vector2.Right * LanternAirflow.ShelteredSpeed(HorizontalWind.GaleSpeed);
        airflow.SetVentilation(0, east);
        float forward = 0f;
        foreach (int i in domain.Cells) forward += airflow.Velocity[0][i];
        airflow.SetVentilation(0, -east);
        float reverse = 0f;
        foreach (int i in domain.Cells) reverse += airflow.Velocity[0][i];
        Check(forward > 0 && Mathf.IsEqualApprox(forward, -reverse), "The projected lantern wind must reverse with the outdoor wind.");
        airflow.SetVentilation(2f, Vector2.Zero);
        foreach (var component in airflow.Velocity)
            Check(Array.TrueForAll(component, speed => speed == 0f), "Still air left a residual lantern flux.");
    }

    private static void TestCourantNumber(LanternFlowDomain domain, LanternAirflow airflow)
    {
        float peak = 0f;
        for (int tick = 0; tick < 120; tick++)
        {
            var heading = Vector2.FromAngle(tick * Mathf.Tau / 17f);
            airflow.SetVentilation(tick * 0.45f, heading * LanternAirflow.ShelteredSpeed(40f));
            foreach (int i in domain.Cells)
            {
                float incoming = 0;
                for (int a = 0; a < LanternFlowDomain.Strides.Length; a++)
                {
                    float[] u = airflow.Velocity[a];
                    incoming += MathF.Max(0, u[i - LanternFlowDomain.Strides[a]]) - MathF.Min(0, u[i]);
                }
                peak = MathF.Max(peak, incoming * LanternFogTransport.FluxSeconds / LanternFlowDomain.CellMetres);
            }
        }
        GD.Print($"Peak storm scalar Courant number {peak:F3}.");
        Check(peak <= 1f, "Storm flux would remove more fog than a cell contains.");
    }

    private static void TestTransport()
    {
        byte[] density = new byte[LanternFlowDomain.Width * LanternFlowDomain.Height * LanternFlowDomain.Depth];
        var timer = Stopwatch.StartNew();
        var solver = new LanternFogTransport();
        double setup = timer.Elapsed.TotalMilliseconds;
        float highestAtDoor = 0f, low = 1f, high = 0f;
        timer.Restart();
        var ventilation = LanternAirflow.PresetVentilation(new Vector2(Storm, 0f));
        for (int i = 0; i < Samples; i++)
        {
            solver.Advance(ventilation, density);
            highestAtDoor = MathF.Max(highestAtDoor, LanternFlowDomain.Sample(density, Door));
            float exterior = LanternFlowDomain.Sample(density, OpenGallery);
            low = MathF.Min(low, exterior);
            high = MathF.Max(high, exterior);
        }
        GD.Print($"Lamp flow init {setup:F2} ms, worker {timer.Elapsed.TotalMilliseconds/Samples:F3} ms/step, doorway {highestAtDoor:F3}, gallery range {high-low:F3}.");
        Check(high - low > 0.18f && highestAtDoor > 0.06f, "Wind failed to transport a changing fog bank into the doorway.");
        Check(LanternFlowDomain.Sample(density, Machinery) == 0f, "Solid lamp pedestal accumulated fog.");
    }

    private async Task TestMarineWind()
    {
        var tower = AddDaylitTower();
        var fog = tower.GetNode<MarineFog>("MarineFog");
        var mist = (ShaderMaterial)fog.Material;
        var beam = (ShaderMaterial)tower.GetNode<MeshInstance3D>("Beacon/Beam").MaterialOverride;
        fog.SetWind(new HorizontalWind(270, HorizontalWind.GaleSpeed));
        fog._Process(0.25);
        var east = mist.GetShaderParameter("wind_phase").AsVector3();
        Check(east.X > 0.001f && east.X < 0.5f, "Marine fog did not drift east in a westerly.");
        fog.SetWind(new HorizontalWind(90, HorizontalWind.GaleSpeed));
        fog._Process(0.25);
        var returned = mist.GetShaderParameter("wind_phase").AsVector3();
        Check(Math.Min(returned.X, 1f - returned.X) < 0.00001f, "Reversing the wind did not reverse marine fog transport.");
        fog.SetWind(new HorizontalWind(90, 0));
        fog._Process(1);
        Check(mist.GetShaderParameter("wind_phase").AsVector3() == returned, "Calm air displaced the marine fog.");
        fog.SetWind(HorizontalWind.SeaBreeze);
        fog.EnvironmentRate = 0;
        fog._Process(1);
        Check(mist.GetShaderParameter("wind_phase").AsVector3() == returned
            && beam.GetShaderParameter("wind_phase").AsVector3() == returned, "Paused near fog and offshore beam lost their shared phase.");
        await CheckDetachedBeacon(tower);
        tower.Free();
    }

    private Node3D AddDaylitTower()
    {
        var tower = GD.Load<PackedScene>("res://world/lighthouse/lighthouse.tscn").Instantiate<Node3D>();
        var beacon = tower.GetNode<LighthouseBeacon>("Beacon");
        var spill = beacon.GetNode<SpotLight3D>("Projector/LowerSpill");
        float nightEnergy = spill.LightEnergy;
        beacon.SetSolarAltitude(0.5f);
        Root.AddChild(tower);
        Check(spill.LightEnergy < nightEnergy, "The beacon lost its daylight setting during initial binding.");
        return tower;
    }

    private async Task CheckDetachedBeacon(Node3D tower)
    {
        const float TransitionSeconds = 0.1f;
        var beacon = tower.GetNode<LighthouseBeacon>("Beacon");
        var projector = beacon.GetNode<SpotLight3D>("Projector");
        beacon.WeatherTransitionSeconds = TransitionSeconds;
        Root.RemoveChild(tower);
        beacon.Powered = false;
        beacon.CurrentOpticalFilter = LighthouseBeacon.OpticalFilter.Ultraviolet;
        Check(beacon.SetWeather(WatchStation.SeaState.Squall) == Error.Ok, "The detached beacon did not accept storm weather.");
        Root.AddChild(tower);
        Check(!projector.IsVisibleInTree() && projector.LightColor.B > projector.LightColor.R,
            "The detached beacon's power and filter changes did not reach its optics after re-entry.");
        await ToSignal(CreateTimer(2 * TransitionSeconds), SceneTreeTimer.SignalName.Timeout);
        var fog = (ShaderMaterial)tower.GetNode<MarineFog>("MarineFog").Material;
        Check(fog.GetShaderParameter("marine_air").AsVector2() == Vector2.Right,
            "The detached beacon's storm weather did not reach the fog after re-entry.");
        GD.Print("Beacon daylight before initial entry and weather while detached reached the bound optics.");
    }

    private async Task CheckRenderer()
    {
        Shader testShader = new() { Code = "shader_type fog; uniform sampler3D density_grid : filter_linear, repeat_disable; uniform float enable_grid; uniform vec2 marine_air = vec2(0.0); void fog(){DENSITY = enable_grid * texture(density_grid, UVW).r;}" };
        _volume = new FogVolume { Material = new ShaderMaterial { Shader = testShader, ResourceLocalToScene = true } };
        _flow = GD.Load<PackedScene>("res://world/lighting/lantern_flow/lantern_flow.tscn").Instantiate<LanternFogFlow>();
        _volume.AddChild(_flow);
        Root.AddChild(_volume);
        var camera = new Camera3D { Position = LanternFlowDomain.Centre + Vector3.Right };
        Root.AddChild(camera);
        camera.MakeCurrent();
        await WaitForInfluence(nearby: true);
        VerifyUploadedDensity();
        await CheckReentry();
        camera.Position = LanternFlowDomain.Centre + Vector3.Right * 75f;
        await WaitForInfluence(nearby: false);
        _volume.QueueFree();
        camera.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private async Task CheckReentry()
    {
        const int Reentries = 3;
        var shader = (ShaderMaterial)_volume.Material;
        for (int i = 0; i < Reentries; i++)
        {
            var previous = shader.GetShaderParameter("density_grid").As<Texture3D>().GetRid();
            Root.RemoveChild(_volume);
            Check(shader.GetShaderParameter("density_grid").As<Texture3D>() == null,
                "The detached fog still binds its released density texture.");
            Root.AddChild(_volume);
            var restored = shader.GetShaderParameter("density_grid").As<Texture3D>();
            Check(restored != null && restored.GetRid() != previous, "Re-entering the tree did not create a new fog density texture.");
            Check(_flow.GridMix == 0f && shader.GetShaderParameter("enable_grid").AsSingle() == 0f,
                "Re-entering the tree must restart the fog influence fade.");
            await WaitForInfluence(nearby: true);
            VerifyUploadedDensity();
        }
        GD.Print($"Lantern fog density rebuilt and uploaded after {Reentries} re-entries.");
    }

    private async Task WaitForInfluence(bool nearby)
    {
        const ulong TimeoutMilliseconds = 10000;
        ulong deadline = Time.GetTicksMsec() + TimeoutMilliseconds;
        while (nearby ? _flow.GridMix < 0.99f : _flow.GridMix > 0f)
        {
            Check(Time.GetTicksMsec() < deadline, $"The {(nearby ? "nearby" : "distant")} observer did not reach its fog influence target.");
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
    }

    private void VerifyUploadedDensity()
    {
        var shader = (ShaderMaterial)_volume.Material;
        var tex = (Texture3D)shader.GetShaderParameter("density_grid").AsGodotObject();
        const int x = 13, y = 6, z = 22;
        var position = LanternFlowDomain.Position(x, y, z);
        float expected = _flow.SampleDensity(position);
        float sampled = tex.GetData()[z - 1].GetPixel(x - 1, y - 1).R;
        Check(expected > 0f && MathF.Abs(sampled - expected) < 1f / byte.MaxValue, "Uploaded volume differs from the published CPU density.");
        GD.Print($"Runtime 3D density CPU {expected:F4}, GPU texture {sampled:F4}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
