using Godot;
using System;
using System.Threading.Tasks;

public partial class RegionalStreamFrameBudgetTest : AsyncSceneTest
{
    protected override async Task RunTest()
    {
        var station = new Node();
        var coast = new Node();
        var obstacle = new Node();
        Root.AddChild(station);
        Root.AddChild(coast);
        Root.AddChild(obstacle);
        await CheckWaitingOrder(station, coast, obstacle);
        coast.Free();
        obstacle.Free();
        station.Free();
        GD.Print("Regional streaming shares one frame claim and releases abandoned requests.");
        Quit();
    }

    private async Task CheckWaitingOrder(Node station, Node coast, Node obstacle)
    {
        Require(Claim(station, RegionalStreamLane.StationRegion), "Initial station work must claim the frame.");
        Require(!Claim(station, RegionalStreamLane.StationDetail), "Detail work must share the station frame.");
        Require(!Claim(coast, RegionalStreamLane.VoyageCoast), "Coast work must wait for station work.");
        Require(!Claim(obstacle, RegionalStreamLane.VoyageObstacle), "Obstacle work must wait for station work.");

        await NextFrame();
        Require(!Claim(station, RegionalStreamLane.StationRegion), "A previous waiter must get the next claim.");
        Require(Claim(station, RegionalStreamLane.StationDetail), "The first waiter must make progress.");
        Require(!Claim(coast, RegionalStreamLane.VoyageCoast), "Coast work must preserve its order.");

        await NextFrame();
        Require(Claim(coast, RegionalStreamLane.VoyageCoast), "Coast work must proceed after detail work.");
        await NextFrame();
        Require(Claim(station, RegionalStreamLane.StationRegion), "The abandoned obstacle claim must expire.");
    }

    private async Task NextFrame()
    {
        ulong frame = Engine.GetProcessFrames();
        do { await ToSignal(this, SignalName.ProcessFrame); }
        while (Engine.GetProcessFrames() == frame);
    }

    private static bool Claim(Node node, RegionalStreamLane lane) => RegionalStreamFrameBudget.TryClaim(node, lane);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
