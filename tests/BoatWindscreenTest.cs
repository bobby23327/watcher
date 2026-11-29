using Godot;
using System;
using System.Threading.Tasks;

public partial class BoatWindscreenTest : AsyncSceneTest
{
    private const string ScenePath = "res://game/voyage/boat/windscreen/boat_windscreen.tscn";
    private static readonly WiperSector Sector = BoatWindscreen.BladeSector;
    private static readonly AirConditions Storm = new(0f, 18f, 65f);
    private static readonly WindscreenRain Downpour = new(40f);

    protected override async Task RunTest()
    {
        VerifyRainDirection();
        VerifyLowFrameRate();
        VerifyAutomaticMotor();
        await VerifyScene();
        GD.Print("BoatWindscreenTest passed: relative rain, frame-rate independence, automatic motor and splash timing.");
        Quit();
    }

    private static void VerifyRainDirection()
    {
        var rake = new Basis(Vector3.Right, 0.2254f).Inverse();
        var still = new AirConditions(0f, 0f, 20f);
        float headwind = WindscreenRain.FromWeather(rake, Storm, Vector3.Forward * 5f).ImpactRate;
        float parked = WindscreenRain.FromWeather(rake, still, Vector3.Zero).ImpactRate;
        float tailwind = WindscreenRain.FromWeather(rake, new AirConditions(180f, 18f, 65f), Vector3.Zero).ImpactRate;
        Require(headwind > 90f && parked > 4f && parked < 5f && tailwind == 0f,
            $"The raked pane receives projected local rain relative to the glass ({headwind}, {parked}, {tailwind}).");
    }

    private static void VerifyLowFrameRate()
    {
        var (lowFps, lowWater) = SoakedWindscreen();
        var (highFps, highWater) = SoakedWindscreen();
        int lowEdges = 0, highEdges = 0;
        lowFps.Advance(2.15f, Downpour, lowWater, () => lowEdges++);
        for (int i = 0; i < 215; i++) highFps.Advance(0.01f, Downpour, highWater, () => highEdges++);
        Require(lowEdges == 5 && highEdges == lowEdges, "Both time steps reach all five real reversing edges.");
        Require(Mathf.Abs(lowFps.Angle - highFps.Angle) < 0.0002f, "The blade phase survives crossing several reversals in one frame.");
        Require(Mathf.IsEqualApprox(lowWater.WaterLoad, highWater.WaterLoad), "Both time steps reach the same water load.");
        lowFps.Mode = WiperMode.Off;
        lowFps.Advance(2f, Downpour, lowWater, () => lowEdges++);
        Require(!lowFps.Moving && lowFps.Angle == Sector.ParkAngle && lowEdges == 5,
            "Off finishes a returning stroke at park without another reversing edge.");
    }

    private static (WindscreenWiper Motor, WindscreenWater Water) SoakedWindscreen()
    {
        var water = new WindscreenWater();
        var motor = new WindscreenWiper(Sector) { Mode = WiperMode.Off };
        motor.Advance(1f, Downpour, water, () => throw new InvalidOperationException("Off motor emitted an edge."));
        motor.Mode = WiperMode.High;
        return (motor, water);
    }

    private static void VerifyAutomaticMotor()
    {
        var (motor, water) = (new WindscreenWiper(Sector), new WindscreenWater());
        int edges = 0;
        void Reverse() => edges++;
        var drizzle = new WindscreenRain(4f);
        motor.Advance(1.65f, drizzle, water, Reverse);
        Require(!motor.Moving && edges == 1, "Drizzle starts one cycle and pauses at park.");
        motor.Advance(3f, drizzle, water, Reverse);
        Require(!motor.Moving && edges == 1, "The intermittent park time exceeds three seconds.");
        motor.Advance(1.8f, drizzle, water, Reverse);
        Require(motor.Moving, "Intermittent wiping resumes within five seconds of parking.");
        motor.Reset();
        water.Reset();
        edges = 0;
        water.Splash(1f);
        motor.QueueSplash(1f);
        motor.Advance(0.29f, default, water, Reverse);
        Require(!motor.Moving && edges == 0, "The automatic splash boost waits 0.30 seconds.");
        motor.Advance(0.65f, default, water, Reverse);
        Require(motor.Moving && edges == 1, "The splash boost starts a high-speed cycle at the deadline.");
        motor.Advance(1.29f, default, water, Reverse);
        Require(motor.Moving && edges >= 4 && water.Residual > 0.13f, "Two fast cycles complete before residual water drives low speed.");
        motor.Advance(4f, default, water, Reverse);
        Require(!motor.Moving && water.Residual == 0f, "The automatic motor parks after residual water drains.");
    }

    private async Task VerifyScene()
    {
        var pane = GD.Load<PackedScene>(ScenePath).Instantiate<BoatWindscreen>();
        Root.AddChild(pane);
        var blade = pane.GetNode<MeshInstance3D>("Wiper/Blade");
        float halfLength = ((BoxMesh)blade.Mesh).Size.X * 0.5f;
        Require(Mathf.IsEqualApprox(blade.Position.X - halfLength, Sector.InnerRadius) &&
            Mathf.IsEqualApprox(blade.Position.X + halfLength, Sector.OuterRadius) && blade.IsVisibleInTree(),
            "The visible rubber blade reaches the encoded radii.");
        pane.Advance(0f, default, Vector3.Zero, true);
        Require(!pane.Splash(new(0f, 0.15f, 0.35f), new(0f, 0f, -3f), 1f), "Splash from the cabin cannot wet the outside.");
        Require(!pane.Splash(new(2f, 0.15f, -1f), new(0f, 0f, 4f), 1f), "A ballistic crossing outside the pane misses.");
        Require(pane.Splash(new(-0.25f, 0.15f, -1f), new(0f, 0.6f, 4f), 1f), "Forward spray crosses the pane in a quarter second.");
        pane.Advance(0.24f, default, Vector3.Zero, false);
        pane.Advance(0.30f, default, Vector3.Zero, true);
        Require(!pane.IsWiping, "The motor waits for the ballistic crossing plus its automatic delay.");
        pane.Advance(0.03f, default, Vector3.Zero, true);
        Require(pane.IsWiping, "The arrived splash starts the automatic wiper.");
        pane.ResetHistory();
        Require(!pane.IsWiping && pane.WiperAngleRadians == Sector.ParkAngle, "Placement parks the wiper.");
        pane.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
