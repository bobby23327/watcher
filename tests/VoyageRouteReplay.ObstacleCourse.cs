using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const string ObstacleIdOption = "obstacle-id=";
    private const string ObstacleCaptureOption = "obstacle-capture";
    private const float ProxyCheckpointMeters = 740f;
    private const float NearCheckpointMeters = 460f;
    private const float ApproachCheckpointMeters = 100f;
    private const float OpeningCheckpointMeters = 24f;
    private const float ExitCheckpointMeters = 80f;
    private const float BridgeLaneX = -46f;
    private const float WreckStandOffMeters = 12f;
    private const float PlatformRetreatCrossTrackMeters = 600f;
    private const float SoundingIntervalMeters = 20f;
    private const float MinimumCourseDepthMeters = 3f;
    private const float MinimumChartClearanceMeters = 100f;
    private const float MinimumCourseSpeedMetersPerSecond = 5f;
    private const float HelmManeuverAllowanceSeconds = 25f;
    private static readonly Vector2 PlatformWaterlineLeg = new(-32f, -24f);
    private static readonly Vector2 DamWaterlineBreach = new(-13.4f, 0f);

    private enum ObstaclePhase { Offshore, Handoff, Approach, Entry, Passage, Exit, Retreat }
    private enum ObstacleLod { Proxy, Near, NearWithCollision }
    private readonly record struct ObstacleCheckpoint(ObstaclePhase Phase, Vector2 Point, ObstacleLod Lod)
    {
        internal string Label(VoyageObstacle obstacle) => $"obstacle_{obstacle.Id}_{Phase.ToString().ToLowerInvariant()}";
    }

    private sealed record ObstacleCourse(VoyageObstacle Obstacle, float Heading, ObstacleCheckpoint[] Checkpoints);

    private readonly record struct ObstacleTrack(VoyageObstacle Obstacle, Vector2 Direction, Vector2 Offset, float HalfLength)
    {
        internal Vector2 PointAt(float distance) => Obstacle.ToChart(Offset + Direction * distance);
        internal float StartHeading => HeadingToward(Obstacle.DirectionToChart(Direction));
    }

    private static ObstacleCourse ResolveObstacleCourse(VoyageChart chart)
    {
        var arguments = OS.GetCmdlineUserArgs();
        string[] ids = arguments.Where(option => option.StartsWith(ObstacleIdOption, StringComparison.Ordinal)).ToArray();
        if (ids.Length > 1 || (ids.Length == 1 && HasOption("obstacle-fortress")))
            throw new ArgumentException("Select one megastructure with obstacle-id=<chart-id>.");
        if (HasOption(ObstacleCaptureOption) && (ids.Length == 0 || DisplayServer.GetName() == "headless"))
            throw new ArgumentException("obstacle-capture requires an obstacle-id and a graphical display.");
        if (ids.Length == 0) return null;
        string id = ids[0][ObstacleIdOption.Length..];
        var obstacle = chart.Obstacles.SingleOrDefault(item => item.Id == id && item.IsMegastructure);
        if (obstacle.Id != id)
            throw new ArgumentException($"'{id}' is not a North Reach megastructure ID.");

        var track = CreateObstacleTrack(obstacle);
        var checkpoints = CreateObstacleCheckpoints(track);
        for (int i = 1; i < checkpoints.Length; i++)
            ValidateObstacleSegment(chart, obstacle, checkpoints[i - 1].Point, checkpoints[i].Point);
        return new(obstacle, track.StartHeading, checkpoints);
    }

    private static ObstacleTrack CreateObstacleTrack(VoyageObstacle obstacle)
    {
        var half = obstacle.HalfSize;
        return obstacle.Kind switch
        {
            // The seaward side leaves room to acquire the proxy before the channel approach.
            VoyageObstacleKind.Platform => new(obstacle, Vector2.Up, Vector2.Zero, half.Y),
            VoyageObstacleKind.Fortress or VoyageObstacleKind.Dam => new(obstacle, Vector2.Down, Vector2.Zero, half.Y),
            VoyageObstacleKind.Bridge => new(obstacle, Vector2.Down, new(BridgeLaneX, 0f), half.Y),
            VoyageObstacleKind.Wreck => new(obstacle, Vector2.Right, new(0f, half.Y + WreckStandOffMeters), half.X),
            _ => throw new ArgumentOutOfRangeException(nameof(obstacle), obstacle.Kind, "Expected a megastructure."),
        };
    }

    private static ObstacleCheckpoint[] CreateObstacleCheckpoints(ObstacleTrack track)
    {
        float half = track.HalfLength;
        ObstacleCheckpoint[] passage =
        [
            new(ObstaclePhase.Approach, track.PointAt(-half - ApproachCheckpointMeters), ObstacleLod.NearWithCollision),
            new(ObstaclePhase.Entry, track.PointAt(-half - OpeningCheckpointMeters), ObstacleLod.NearWithCollision),
            new(ObstaclePhase.Passage, track.PointAt(0f), ObstacleLod.NearWithCollision),
            new(ObstaclePhase.Exit, track.PointAt(half + ExitCheckpointMeters), ObstacleLod.NearWithCollision),
        ];
        return HasOption("obstacle-passage") ? passage :
        [
            new(ObstaclePhase.Offshore, track.PointAt(-half - ProxyCheckpointMeters), ObstacleLod.Proxy),
            new(ObstaclePhase.Handoff, track.PointAt(-half - NearCheckpointMeters), ObstacleLod.Near),
            .. passage,
            new(ObstaclePhase.Retreat, ObstacleRetreatPoint(track), ObstacleLod.Proxy),
        ];
    }

    private static Vector2 ObstacleRetreatPoint(ObstacleTrack track)
    {
        // These two passages exit toward the Kittiwake shelf and the west chart edge.
        Vector2 crossTrack = track.Obstacle.Id switch
        {
            "platform-01" => Vector2.Left * PlatformRetreatCrossTrackMeters,
            "platform-02" => Vector2.Right * PlatformRetreatCrossTrackMeters,
            _ => Vector2.Zero,
        };
        return track.PointAt(track.HalfLength + ProxyCheckpointMeters) + track.Obstacle.DirectionToChart(crossTrack);
    }

    private static void ValidateObstacleSegment(VoyageChart chart, VoyageObstacle obstacle, Vector2 from, Vector2 to)
    {
        Rect2 clearance = chart.Bounds.Grow(-MinimumChartClearanceMeters);
        int steps = Mathf.CeilToInt(from.DistanceTo(to) / SoundingIntervalMeters);
        if (steps == 0) throw new InvalidOperationException($"Obstacle replay {obstacle.Id} repeats checkpoint {from}.");
        for (int i = 0; i <= steps; i++)
        {
            Vector2 point = from.Lerp(to, i / (float)steps);
            float depth = chart.DepthAt(point);
            // Outside the surveyed shelves, +infinity delegates the sounding to the open-ocean bed.
            if (!clearance.HasPoint(point) || !(depth >= MinimumCourseDepthMeters))
                throw new InvalidOperationException($"Obstacle replay {obstacle.Id} has unsafe chart clearance at {point} ({depth:F1} m deep).");
        }
    }

    private async Task RunObstacleCourse(ObstacleCourse course, float rain)
    {
        var stream = Runtime.GetNode<VoyageObstacleStreaming>("OffshoreObstacles");
        var obstacle = course.Obstacle;
        Report($"Obstacle replay {obstacle.Id}: {obstacle.Kind} variant={obstacle.Variant}, center={obstacle.Center}, " +
            $"yaw={obstacle.Yaw:F3}, start={BoatPoint()}, rain={rain:F1} mm/h.");
        var first = course.Checkpoints[0];
        var wait = Stopwatch.StartNew();
        while (!ObserveObstacle(stream, obstacle).Matches(first.Lod))
        {
            if (wait.Elapsed >= ObstacleReadyTimeout)
                throw new TimeoutException($"Obstacle replay {obstacle.Id} did not stream {first.Lod} at {BoatPoint()}.");
            await NextFrame();
        }
        await VerifyObstacleCheckpoint(stream, obstacle, first);
        for (int i = 1; i < course.Checkpoints.Length; i++)
        {
            var checkpoint = course.Checkpoints[i];
            float timeout = BoatPoint().DistanceTo(checkpoint.Point) / MinimumCourseSpeedMetersPerSecond
                + HelmManeuverAllowanceSeconds;
            await RunLeg(checkpoint.Label(obstacle), checkpoint.Point, OpenSeaArrival, timeout);
            await VerifyObstacleCheckpoint(stream, obstacle, checkpoint);
        }
        Report($"Obstacle replay {obstacle.Id} completed {course.Checkpoints.Length} checkpoints at the free helm.");
    }

    private readonly record struct ObstacleStreamState(bool Near, bool Proxy, bool Collision)
    {
        internal bool Matches(ObstacleLod expected) => expected switch
        {
            ObstacleLod.Proxy => Proxy && !Near && !Collision,
            ObstacleLod.Near => Near && !Proxy && !Collision,
            ObstacleLod.NearWithCollision => Near && !Proxy && Collision,
            _ => throw new ArgumentOutOfRangeException(nameof(expected)),
        };
    }

    private static ObstacleStreamState ObserveObstacle(VoyageObstacleStreaming stream, VoyageObstacle obstacle)
    {
        var anchor = stream.GetNodeOrNull<Node3D>(obstacle.Id);
        return new(anchor?.GetNodeOrNull<Node3D>("Near")?.IsVisibleInTree() == true,
            anchor?.GetNodeOrNull<Node3D>("Proxy")?.IsVisibleInTree() == true,
            anchor?.GetNodeOrNull<StaticBody3D>("Collision") != null);
    }

    private async Task VerifyObstacleCheckpoint(VoyageObstacleStreaming stream, VoyageObstacle obstacle, ObstacleCheckpoint checkpoint)
    {
        string label = checkpoint.Label(obstacle);
        Vector2 point = BoatPoint();
        var state = ObserveObstacle(stream, obstacle);
        if (!state.Matches(checkpoint.Lod) || !stream.RequiredReady(point))
            throw new InvalidOperationException($"{label}: expected {checkpoint.Lod}, observed {state} at {point}.");
        if (Boat.Mooring != BoatMooring.Free || !_game.Player.Piloting || Boat.HullCondition < SurveyBoat.MaximumHullCondition)
            throw new InvalidOperationException($"{label}: expected an undamaged boat under way at the helm.");
        Report($"{label} checkpoint: chart={point}, local={obstacle.ToLocal(point)}, range={obstacle.DistanceTo(point):F1} m, " +
            $"near={state.Near}, proxy={state.Proxy}, collision={state.Collision}, speed={Boat.AheadThroughWaterSpeed:F2} m/s, " +
            $"hull={Boat.HullCondition}, origin={Runtime.Origin}.");
        ReportObstacleStreaming(stream);
        if (HasOption(ObstacleCaptureOption) && checkpoint.Phase is not (ObstaclePhase.Exit or ObstaclePhase.Retreat))
            await CaptureObstacleCheckpoint(label, obstacle, checkpoint.Phase);
    }

    private async Task CaptureObstacleCheckpoint(string label, VoyageObstacle obstacle, ObstaclePhase phase)
    {
        var player = _game.Player;
        float previousYawOffset = Mathf.AngleDifference(Boat.Seat.GlobalRotation.Y, player.VoyageYaw);
        float previousPitch = player.VoyagePitch;
        Vector2 focus = phase == ObstaclePhase.Passage ? ObstacleWaterlineFocus(obstacle) : obstacle.Center;
        player.TakeHelm(Boat.Seat, HeadingToward(focus - BoatPoint()), ObstacleHelmPitch);
        try
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            string path = ProjectSettings.GlobalizePath(ReplayOutputPath($"{label}.png"));
            using var frame = Root.GetTexture().GetImage();
            if (frame.SavePng(path) != Error.Ok) throw new IOException($"Cannot save '{path}'.");
            ReportObstacleCapture(label, path);
        }
        finally
        {
            player.TakeHelm(Boat.Seat, Boat.Seat.GlobalRotation.Y + previousYawOffset, previousPitch);
        }
    }

    private void ReportObstacleCapture(string label, string path)
    {
        var ocean = _game.Station.Ocean.Sea;
        int draws = Root.GetRenderInfo(Viewport.RenderInfoType.Visible, Viewport.RenderInfo.DrawCallsInFrame);
        int primitives = Root.GetRenderInfo(Viewport.RenderInfoType.Visible, Viewport.RenderInfo.PrimitivesInFrame);
        Vector2 local = BoatPoint() - Runtime.Origin;
        Report($"{label} capture: {path}, wave-clock={ocean.VoyageWaveSeconds:F2}, tide={ocean.TideLevel:F2}, " +
            $"water-height={ocean.SampleVoyageHeight(local):F2}, draws={draws}, primitives={primitives}.");
    }

    private static Vector2 ObstacleWaterlineFocus(VoyageObstacle obstacle) =>
        obstacle.ToChart(obstacle.Kind switch
        {
            VoyageObstacleKind.Platform => PlatformWaterlineLeg,
            VoyageObstacleKind.Fortress => VoyageStructureKit.FortressColumnCenters(obstacle.Variant)[0],
            VoyageObstacleKind.Dam => DamWaterlineBreach,
            VoyageObstacleKind.Bridge or VoyageObstacleKind.Wreck => Vector2.Zero,
            _ => throw new ArgumentOutOfRangeException(nameof(obstacle), obstacle.Kind, "Expected a megastructure."),
        });

    private static float HeadingToward(Vector2 direction) => Mathf.Atan2(-direction.X, -direction.Y);
}
