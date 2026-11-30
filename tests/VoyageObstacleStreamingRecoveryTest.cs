using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Layer = VoyageSceneSlot.Layer;
using Status = Godot.ResourceLoader.ThreadLoadStatus;

public partial class VoyageObstacleStreamingRecoveryTest : WatchStartupTest
{
    private const float FarDistance = 1_000f;
    private const float OtherPlatformDistance = 1_500f;
    private const float SafetyDistance = 72f;
    private const float ClearApproachMargin = 35f;
    private const float StationaryBowClearance = 0.4f;
    private const float ApproachSpeed = 2f;
    private const int SettleFrames = 12;
    private const ulong LoadTimeoutMs = 20_000;

    private readonly string _missingProxy = $"user://missing-obstacle-proxy-{Guid.NewGuid():N}.scn";
    private readonly string _malformedProxy = $"user://malformed-obstacle-proxy-{Guid.NewGuid():N}.scn";

    protected override async Task RunTest()
    {
        var chart = VoyageChart.Load();
        var platforms = chart.Obstacles.Where(o => o.Kind == VoyageObstacleKind.Platform).ToArray();
        var reef = chart.Obstacles.First(o => o.Kind == VoyageObstacleKind.BasaltArch);
        try
        {
            await CheckMissingProxy(platforms[0], platforms[1], reef);
            await CheckProxyHandoff(platforms[0]);
            await CheckHelmRetry(platforms[1]);
        }
        finally
        {
            await ClosePatrol();
            File.Delete(ProjectSettings.GlobalizePath(_missingProxy));
            File.Delete(ProjectSettings.GlobalizePath(_malformedProxy));
        }
        GD.Print("Obstacle streaming recovery passed: failed claims, near/proxy handoff, and manual retry at a predicted hull endpoint.");
        Quit();
    }

    private async Task CheckMissingProxy(VoyageObstacle missing, VoyageObstacle other, VoyageObstacle reef)
    {
        var focus = missing.ToChart(new(0f, -FarDistance));
        other = other with { Center = focus + Vector2.Right * OtherPlatformDistance };
        reef = reef with { Center = focus };
        var stream = AttachStreamer([missing, other, reef], missing, _missingProxy);
        stream.Tick(focus, focus, horizon: true);
        Require(ResourceLoader.LoadThreadedRequest(_missingProxy, nameof(PackedScene)) == Error.Ok,
            "A second consumer must be able to claim the same scene.");
        await WaitUntil(() => ResourceLoader.LoadThreadedGetStatus(_missingProxy) == Status.Failed, "missing proxy's failed claim");
        await StreamUntil(stream, focus, () => stream.HasNode($"{other.Id}/Proxy") && stream.CanEnter(focus));
        Require(ResourceLoader.LoadThreadedGetStatus(_missingProxy) == Status.Failed &&
            ResourceLoader.LoadThreadedGet(_missingProxy) == null &&
            ResourceLoader.LoadThreadedGetStatus(_missingProxy) == Status.InvalidResource,
            "The streamer must consume exactly one failed claim while other obstacle installations continue.");
        await StreamUntil(stream, missing.Center, () => stream.CanEnter(missing.Center));
        RestoreScene(missing, Layer.Proxy, _missingProxy);
        await StreamFrames(stream, focus);
        Require(!stream.HasNode($"{missing.Id}/Proxy") && ResourceLoader.LoadThreadedGetStatus(_missingProxy) == Status.InvalidResource,
            "A repaired file must stay inactive across demand changes until manual retry.");
        stream.Retry();
        await StreamUntil(stream, focus, () => stream.HasNode($"{missing.Id}/Proxy"));
        await StreamUntil(stream, focus, () => !stream.HasNode($"{missing.Id}/Near"));
        stream.QueueFree();
        await AfterStreamingFrame();
    }

    private async Task CheckProxyHandoff(VoyageObstacle platform)
    {
        using var malformed = Pack(new Node { Name = "InvalidProxy" });
        Require(ResourceSaver.Save(malformed, _malformedProxy) == Error.Ok, "Could not write the malformed proxy fixture.");
        using var cached = ResourceLoader.Load<PackedScene>(_malformedProxy)
            ?? throw new InvalidOperationException("Could not warm the engine cache with the malformed proxy.");
        var stream = AttachStreamer([platform], platform, _malformedProxy);
        await StreamUntil(stream, platform.Center, () => stream.CanEnter(platform.Center), horizon: false);
        var near = stream.GetNode<Node3D>($"{platform.Id}/Near");
        Vector2 far = platform.ToChart(new(0f, -FarDistance));
        stream.Tick(far, far, horizon: true);
        await WaitUntil(() => ResourceLoader.LoadThreadedGetStatus(_malformedProxy) == Status.Loaded, "malformed proxy read");
        await StreamUntil(stream, far, () => ResourceLoader.LoadThreadedGetStatus(_malformedProxy) == Status.InvalidResource &&
            stream.ResidentCounts.Collisions == 0);
        Require(near.Visible && stream.ResidentCounts.Proxy == 0 && stream.PreparedVisualCount == 0,
            "A wrong-root proxy must be discarded without removing the complete near model.");
        RestoreScene(platform, Layer.Proxy, _malformedProxy);
        await StreamFrames(stream, far);
        Require(near.Visible && stream.ResidentCounts.Proxy == 0 &&
            ResourceLoader.LoadThreadedGetStatus(_malformedProxy) == Status.InvalidResource,
            "A bad proxy was requested again without a manual retry.");
        stream.Retry();
        await StreamUntil(stream, far, () => stream.ResidentCounts is (0, 1, 0));
        Require(stream.GetNode<Node3D>($"{platform.Id}/Proxy").Visible, "The recovered proxy did not replace the near model.");
        stream.QueueFree();
        await AfterStreamingFrame();
    }

    private async Task CheckHelmRetry(VoyageObstacle platform)
    {
        await OpenFromStartup();
        var runtime = Game.Voyage;
        var stream = runtime.GetNode<VoyageObstacleStreaming>("OffshoreObstacles");
        string path = VoyageStructureKit.VisualScenePath(platform, proxy: false);
        using var malformed = Pack(new Node3D { Name = "NoBakedSectors" });
        malformed.TakeOverPath(path);
        PlaceBoat(platform, SafetyDistance + ClearApproachMargin, speed: 0f);
        runtime.ExecuteInteraction(PatrolInteractionKind.TakeHelm);
        await WaitUntil(() => stream.TryGetApproachBlockage(platform.Center, out var block) &&
            block.Failure?.Contains("plain root", StringComparison.Ordinal) == true &&
            stream.RequiredReady(platform.Center, requireVisual: false), "near format failure and independent collision");
        Require(Player.HasControlInput, "A failed near model outside the safety distance must allow sailing.");
        PlaceBoat(platform, SafetyDistance - runtime.Boat.DeckProfile.Bow + StationaryBowClearance, ApproachSpeed);
        await WaitUntil(() => Player.InteractionRetryOffered, "helm retry prompted from the predicted bow");
        await CheckHeldPrediction(platform, path, stream);
        await Tap("patrol_interact");
        await WaitUntil(() => Player.HasControlInput && stream.CanEnter(platform.Center), "E to reload and install the valid near model");
        Require(stream.GetNode<Node3D>($"{platform.Id}/Near").Visible &&
            ResourceLoader.LoadThreadedGetStatus(path) == Status.InvalidResource,
            "Manual retry must reveal the valid sectors and consume its own completed request.");
    }

    private async Task CheckHeldPrediction(VoyageObstacle platform, string path, VoyageObstacleStreaming stream)
    {
        for (int frame = 0; frame < SettleFrames; frame++) await AfterStreamingFrame();
        var runtime = Game.Voyage;
        var boat = runtime.Boat;
        var bow = boat.GlobalTransform * new Vector3(0f, 0f, boat.DeckProfile.Bow);
        var point = runtime.ChartPosition(bow);
        Require(boat.VelocityXZ.IsZeroApprox() && stream.CanEnter(new((float)point.X, (float)point.Z)),
            "The stationary hull should sit outside the blocked safety distance.");
        string hint = runtime.GetNode<CanvasLayer>("VoyagePrompts").GetChild<Label>(0).Text;
        Require(!Player.HasControlInput && Player.InteractionRetryOffered && !stream.CanEnter(platform.Center) &&
            hint.Contains(platform.Id, StringComparison.Ordinal) && hint.Contains("资源加载失败", StringComparison.Ordinal),
            $"The actual predicted obstruction must keep the helm held and display its failure, received '{hint}'.");
        Require(ResourceLoader.LoadThreadedGetStatus(path) == Status.InvalidResource,
            "The held near failure must not keep a claim or request another read.");
    }

    private void PlaceBoat(VoyageObstacle platform, float distanceToEdge, float speed)
    {
        var runtime = Game.Voyage;
        var boat = runtime.Boat;
        var point = platform.ToChart(new(0f, -platform.HalfSize.Y - distanceToEdge));
        float yaw = platform.Yaw + Mathf.Pi;
        Vector3 position = runtime.LocalPosition(new(point.X, boat.GlobalPosition.Y, point.Y));
        boat.Place(position, yaw, BoatDrive.Forward(yaw) * speed, BoatMooring.Free, Vector2.Zero, 0f);
    }

    private VoyageObstacleStreaming AttachStreamer(VoyageObstacle[] obstacles, VoyageObstacle fixture, string proxyPath)
    {
        var stream = new VoyageObstacleStreaming();
        stream.Configure(obstacles, (obstacle, layer) =>
            obstacle.Id == fixture.Id && layer == Layer.Proxy ? proxyPath :
            VoyageStructureKit.VisualScenePath(obstacle, layer == Layer.Proxy));
        Root.AddChild(stream);
        return stream;
    }

    private static PackedScene Pack(Node root)
    {
        var scene = new PackedScene();
        var result = scene.Pack(root);
        root.Free();
        Require(result == Error.Ok, $"Packing the obstacle recovery fixture failed: {result}.");
        return scene;
    }

    private static void RestoreScene(VoyageObstacle obstacle, Layer layer, string destination)
    {
        string source = VoyageStructureKit.VisualScenePath(obstacle, layer == Layer.Proxy);
        File.Copy(ProjectSettings.GlobalizePath(source), ProjectSettings.GlobalizePath(destination), overwrite: true);
    }

    private async Task StreamFrames(VoyageObstacleStreaming stream, Vector2 focus)
    {
        for (int frame = 0; frame < SettleFrames; frame++)
        {
            stream.Tick(focus, focus, horizon: true);
            await AfterStreamingFrame();
        }
    }

    private async Task StreamUntil(VoyageObstacleStreaming stream, Vector2 focus, Func<bool> ready, bool horizon = true)
    {
        await WaitUntil(() =>
        {
            if (ready()) return true;
            stream.Tick(focus, focus, horizon);
            return false;
        }, $"streamed obstacle geometry at {focus}");
    }

    private async Task WaitUntil(Func<bool> ready, string message)
    {
        ulong start = Time.GetTicksMsec();
        while (!ready())
        {
            if (Time.GetTicksMsec() - start >= LoadTimeoutMs) throw new TimeoutException($"Timed out waiting for {message}.");
            await AfterStreamingFrame();
        }
    }

    private async Task AfterStreamingFrame()
    {
        await ToSignal(this, SignalName.ProcessFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
    }
}
