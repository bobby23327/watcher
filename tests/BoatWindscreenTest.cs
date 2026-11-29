using Godot;
using System;
using System.Buffers.Binary;
using System.Threading.Tasks;

public partial class BoatWindscreenTest : AsyncSceneTest
{
    private const string ScenePath = "res://game/voyage/boat/windscreen/boat_windscreen.tscn";
    private static readonly WiperSector Sector = BoatWindscreen.BladeSector;
    private static readonly AirConditions Storm = new(0f, 18f, 65f);
    private static readonly WindscreenRain Downpour = new(40f, Vector2.Down);

    protected override async Task RunTest()
    {
        VerifyRainDirection();
        VerifyFog();
        VerifyBladeAndDualSector();
        VerifyLowFrameRate();
        VerifyAutomaticMotor();
        await VerifyScene();
        GD.Print("BoatWindscreenTest passed: relative rain, dew point, dual sectors, frame-rate independence, automatic motor and splash timing.");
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

    private static void VerifyFog()
    {
        var fog = new WindscreenFog();
        Require(Mathf.Abs(WindscreenFog.DewPointCelsius(20f, 0.5f) - 9.26f) < 0.05f, "Dew point matches 20 C at 50% RH.");
        Require(Mathf.IsEqualApprox(WindscreenFog.DewPointCelsius(15f, 1f), 15f), "Saturated air condenses at air temperature.");
        for (int i = 0; i < 96; i++) fog.Advance(0.25f, Storm, false);
        float cloudy = fog.State.X;
        Require(cloudy > 0.72f && fog.State.Y == 0f, $"The cooled pane develops interior fog ({fog.State}).");
        for (int i = 0; i < 4; i++) fog.Advance(0.25f, Storm, true);
        Require(fog.State.Y > 0.10f && fog.State.Y < 0.20f && fog.State.X > 0.70f,
            "Defrost first advances a local front while the rest of the glass remains fogged.");
        for (int i = 0; i < 96; i++) fog.Advance(0.25f, Storm, true);
        Require(fog.State.Y == 1f && fog.State.X < cloudy * 0.75f,
            $"After 25 seconds of defrost, warm air reduces background condensation ({cloudy} to {fog.State.X}).");
        for (int i = 0; i < 120; i++) fog.Advance(0.25f, Storm, false);
        Require(fog.State.X > 0.70f && fog.State.Y == 0f, "Fog reforms in sustained rain after switching off defrost.");
    }

    private static void VerifyBladeAndDualSector()
    {
        var left = new WindscreenSweepHistory(Sector);
        var secondSector = new WiperSector(new(0.48f, -0.745f), 0.28f, 1.02f,
            Mathf.DegToRad(42f), Mathf.DegToRad(154f));
        var right = new WindscreenSweepHistory(secondSector);
        var texture = new byte[WindscreenSweepHistory.ByteCount];
        Require(!left.WriteChanged(texture), "An idle dry pane has no texture update.");
        left.Advance(0f, 0.5f, new(0f, 1f, true));
        right.Advance(0f, 0.5f, new(0f, 1f, false));
        var shared = new Vector2(0f, -0.20f);
        var rightOnly = new Vector2(0.58f, 0.19f);
        var gap = new Vector2(0f, 0.70f);
        Require(left.ClearanceAt(shared) > 0.9f && right.ClearanceAt(shared) > 0.9f,
            "Two independent wipers can overlap without losing clearance.");
        Require(left.ClearanceAt(rightOnly) == 0f && right.ClearanceAt(rightOnly) > 0.9f,
            "A second blade clears a region outside the first angular and radial bounds.");
        Require(left.ClearanceAt(gap) == 0f && right.ClearanceAt(gap) == 0f, "The upper glass remains outside both blade reaches.");
        Require(left.ClearanceAt(Sector.Pivot + Vector2.Up * 0.10f) == 0f, "The arm alone cannot clear inside the rubber edge.");
        Require(left.WriteChanged(texture), "Swept history writes its R16F texels.");
        ushort sample = BinaryPrimitives.ReadUInt16LittleEndian(texture.AsSpan(62, 2));
        Require((float)BitConverter.UInt16BitsToHalf(sample) > 0.9f && !left.WriteChanged(texture),
            "The R16F texture preserves the amount and skips identical uploads.");
        left.Rewet(shared, 0.22f, 0.9f);
        Require(left.ClearanceAt(shared) < 0.2f, "A fresh splash locally breaks through earlier wiper clearance.");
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
        for (int i = 0; i < WindscreenSweepHistory.SectorCount; i++)
        {
            float angle = Sector.AngleAt((i + 0.5f) / WindscreenSweepHistory.SectorCount);
            var point = Sector.Pivot + Vector2.FromAngle(angle) * 0.70f;
            Require(Mathf.Abs(lowWater.History.ClearanceAt(point) - highWater.History.ClearanceAt(point)) < 0.0002f,
                $"Wiper water history differs at sector {i} after stepping the same time.");
        }
        lowFps.Mode = WiperMode.Off;
        lowFps.Advance(2f, Downpour, lowWater, () => lowEdges++);
        Require(!lowFps.Moving && lowFps.Angle == Sector.ParkAngle && lowEdges == 5,
            "Off finishes a returning stroke at park without another reversing edge.");
    }

    private static (WindscreenWiper Motor, WindscreenWater Water) SoakedWindscreen()
    {
        var water = new WindscreenWater(Sector);
        var motor = new WindscreenWiper(Sector) { Mode = WiperMode.Off };
        motor.Advance(1f, Downpour, water, () => throw new InvalidOperationException("Off motor emitted an edge."));
        motor.Mode = WiperMode.High;
        return (motor, water);
    }

    private static void VerifyAutomaticMotor()
    {
        var (motor, water) = (new WindscreenWiper(Sector), new WindscreenWater(Sector));
        int edges = 0;
        void Reverse() => edges++;
        var drizzle = new WindscreenRain(4f, Vector2.Down);
        motor.Advance(1.65f, drizzle, water, Reverse);
        Require(!motor.Moving && edges == 1, "Drizzle starts one cycle and pauses at park.");
        motor.Advance(3f, drizzle, water, Reverse);
        Require(!motor.Moving && edges == 1, "The intermittent park time exceeds three seconds.");
        motor.Advance(1.8f, drizzle, water, Reverse);
        Require(motor.Moving, "Intermittent wiping resumes within five seconds of parking.");
        motor.Reset();
        water.Reset();
        edges = 0;
        water.Splash(new(Vector2.Zero, 0.25f, 1f, 0f));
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
        var material = (ShaderMaterial)pane.MaterialOverride;
        var blade = pane.GetNode<MeshInstance3D>("Wiper/Blade");
        float halfLength = ((BoxMesh)blade.Mesh).Size.X * 0.5f;
        Require(Mathf.IsEqualApprox(blade.Position.X - halfLength, Sector.InnerRadius) &&
            Mathf.IsEqualApprox(blade.Position.X + halfLength, Sector.OuterRadius), "The actual rubber blade reaches the encoded radii.");
        pane.Advance(0f, default, Vector3.Zero, true);
        Require(!pane.Splash(new(0f, 0.15f, 0.35f), new(0f, 0f, -3f), 1f), "Splash from the cabin cannot wet the outside.");
        Require(!pane.Splash(new(2f, 0.15f, -1f), new(0f, 0f, 4f), 1f), "A ballistic crossing outside the pane misses.");
        Require(pane.Splash(new(-0.25f, 0.15f, -1f), new(0f, 0.6f, 4f), 1f), "Forward spray crosses the pane in a quarter second.");
        pane.Advance(0.24f, default, Vector3.Zero, true);
        Require(material.GetShaderParameter("splash_count").AsInt32() == 0, "Water does not arrive ahead of its ballistic path.");
        pane.Advance(0.02f, default, Vector3.Zero, false);
        Require(material.GetShaderParameter("splash_count").AsInt32() == 0, "Far simulation defers material publication.");
        pane.Advance(0f, default, Vector3.Zero, true);
        Require(material.GetShaderParameter("splash_count").AsInt32() == 1, "The nearby pane publishes the arrived splash.");
        pane.ResetHistory();
        Require(material.GetShaderParameter("splash_count").AsInt32() == 0 && !pane.IsWiping, "Placement clears water and motor history.");
        pane.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
