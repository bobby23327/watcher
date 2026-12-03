using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Watcher.Domain.Keeper;

public partial class VoyageBoundaryTest : AsyncSceneTest
{
    private const string GameScene = "res://game/main.tscn";
    private const float EastHeading = -Mathf.Pi * 0.5f;
    private const float ApproachMeters = 120f;
    private const float RearmMeters = 180f;
    private const float RevealMeters = 40f;
    private const float CoastSpeed = 6f;
    private const float ApproachInsideMeters = 100f;
    private const float RebaseOffset = 1_300f;
    private const float ClearanceMeters = 0.1f;
    private const double CooldownSeconds = 90d;
    private const string FirstLine = "voyage-boundary.01";
    private const string SecondLine = "voyage-boundary.02";
    private const string ThirdLine = "voyage-boundary.03";
    private static readonly Vector2 Eastward = Vector2.Right * CoastSpeed;
    private readonly List<PlayerRemark> _remarks = new();
    private Main _game;
    private VoyageRuntime Voyage => _game.Voyage;
    private VoyageBoundary Boundary => Voyage.GetNode<VoyageBoundary>("ChartBoundary");
    private Vector2 Corner => Voyage.Chart.Bounds.End;

    protected override async Task RunTest()
    {
        CheckCommonRemarks();
        try
        {
            await OpenPatrol();
            CheckProjectedExit();
            CheckShield();
            await CheckFirstApproach();
            await CheckApproachHysteresis();
            await CheckPausedCooldown();
            await CheckPhysicalWall();
        }
        finally
        {
            if (IsInstanceValid(_game)) _game.QueueFree();
        }
        GD.Print("Voyage boundary passed shield fade, contact ripple, collision, projected approach, remark rotation, rebasing, and paused cooldown.");
        Quit();
    }

    private static void CheckCommonRemarks()
    {
        const PlayerRemarkKind Kind = PlayerRemarkKind.VoyageBoundary;
        var emitter = new PlayerRemarks();
        var received = new List<PlayerRemark>();
        emitter.Emitted += received.Add;
        foreach (string line in new[] { FirstLine, SecondLine, ThirdLine, FirstLine })
        {
            Require(emitter.TryEmit(Kind) && received[^1].Kind == Kind && received[^1].LineId == line,
                "Remark rotation skipped a stable line ID.");
            emitter.Advance(CooldownSeconds - 1d);
            int count = received.Count;
            Require(!emitter.TryEmit(Kind) && received.Count == count, "The same kind was emitted before its 90-second cooldown.");
            emitter.Advance(1d);
        }
        Require(emitter.TryEmit(Kind, new(1f, TensionSource.Injury)) && received[^1].TranslationKey == "UI_KEEPER_REMARK_BOUNDARY_HURT",
            "Critical injury did not select an injury-specific line.");
        emitter.Advance(CooldownSeconds);
        Require(emitter.TryEmit(Kind, new(1f, TensionSource.Story)) && received[^1].TranslationKey == "UI_KEEPER_REMARK_BOUNDARY_STORY",
            "Full story tension did not select a story-specific line.");
    }

    private async Task OpenPatrol()
    {
        var scene = GD.Load<PackedScene>(GameScene) ?? throw new InvalidOperationException($"Cannot load {GameScene}.");
        _game = scene.Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = $"user://voyage-boundary-test-{Guid.NewGuid():N}.json";
        Root.AddChild(_game);
        Voyage.Remarks.Emitted += _remarks.Add;
        await ToSignal(this, SignalName.PhysicsFrame);
        Require(!Voyage.IsPlacing && !_game.Player.Piloting, "Boundary test did not start with a fresh, unpiloted voyage.");
    }

    private void CheckProjectedExit()
    {
        var point = Corner - new Vector2(100f, 70f);
        Require(Boundary.TryPredictSideDistance(point, new Vector2(CoastSpeed, 1f), out float east) && east == 100f,
            "Corner prediction selected the nearer wall instead of the first wall reached by the hull.");
        Require(Boundary.TryPredictSideDistance(point, Vector2.Down * CoastSpeed, out float south) && south == 70f,
            "Parallel motion was treated as an approach to the east wall.");
        Require(!Boundary.TryPredictSideDistance(point, Vector2.Zero, out _), "A stationary hull acquired a predicted exit.");
    }

    private void CheckShield()
    {
        var side = Boundary.GetChildren().OfType<Node3D>().Single(node => node.Position.X == Corner.X);
        var shield = side.GetChildren().OfType<MeshInstance3D>().Single();
        var material = (ShaderMaterial)shield.MaterialOverride;
        Boundary.Present(InsideEastWall(RevealMeters + ClearanceMeters), 1f);
        Require(!shield.Visible, "The shield is visible more than 40 m from the wall.");
        Boundary.Present(InsideEastWall(RevealMeters * 0.5f), 1f);
        Require(shield.Visible && Mathf.IsEqualApprox(material.GetShaderParameter("reveal").AsSingle(), 0.5f),
            "The shield does not fade through the final 40 m.");
        Boundary.RecordContact(InsideEastWall(ClearanceMeters, 5f), 0.5f, ClearanceMeters * 2f, Eastward);
        Boundary.Present(InsideEastWall(ClearanceMeters, 3f), 1f);
        Require(shield.Position.X == 3f && material.GetShaderParameter("contact_age").AsSingle() < 1f &&
            material.GetShaderParameter("contact_point").AsVector2().X > 0f,
            "The visible shield failed to center its segment and present the wall contact.");
    }

    private async Task CheckFirstApproach()
    {
        var approach = InsideEastWall(ApproachInsideMeters);
        await MoveHull(approach, Eastward, piloting: false);
        Require(_remarks.Count == 0, "An unpiloted hull triggered a boundary remark.");
        await MoveHull(approach, -Eastward);
        Require(_remarks.Count == 0, "Inward hull velocity triggered a boundary remark while facing outward.");
        await MoveHull(InsideEastWall(ApproachMeters + 1f), Eastward);
        Require(_remarks.Count == 0, "The pilot remarked before coming within 120 m of the wall.");
        await MoveHull(InsideEastWall(ApproachMeters), Eastward);
        RequireLine(1, FirstLine);
    }

    private async Task CheckApproachHysteresis()
    {
        Voyage.Remarks.Advance(CooldownSeconds);
        var original = Voyage.Origin;
        await MoveHull(InsideEastWall(ApproachInsideMeters, RebaseOffset), Eastward);
        Require(Voyage.Origin != original && _remarks.Count == 1, "Rebasing repeated the remark within the same approach.");
        var cornerApproach = Corner - Vector2.One * ApproachInsideMeters;
        await MoveHull(Corner - new Vector2(RearmMeters + 1f, RearmMeters), Vector2.Zero);
        await MoveHull(cornerApproach, Eastward + Vector2.Down * CoastSpeed);
        Require(_remarks.Count == 1, "Leaving one side rearmed the remark while still near another side.");
        await MoveHull(Corner - Vector2.One * (RearmMeters + 1f), Vector2.Zero);
        await MoveHull(cornerApproach, Eastward + Vector2.Down * CoastSpeed);
        RequireLine(2, SecondLine);
    }

    private async Task CheckPausedCooldown()
    {
        await MoveHull(InsideEastWall(RearmMeters + 1f), Vector2.Zero);
        Voyage.Remarks.Advance(CooldownSeconds - 1d);
        Paused = true;
        try { await Ticks(Engine.PhysicsTicksPerSecond * 2); }
        finally { Paused = false; }
        var approach = InsideEastWall(ApproachInsideMeters);
        await MoveHull(approach, Eastward);
        Require(_remarks.Count == 2, "Pause or rebasing cleared the remaining cooldown.");
        await Ticks(Engine.PhysicsTicksPerSecond);
        RequireLine(3, ThirdLine);
    }

    private async Task CheckPhysicalWall()
    {
        const float HullStandOff = 8f;
        var boat = Voyage.Boat;
        await MoveHull(InsideEastWall(HullStandOff), Vector2.Zero);
        using var collision = new KinematicCollision3D();
        Require(boat.TestMove(boat.GlobalTransform, Vector3.Right * (HullStandOff * 2f), collision) &&
            collision.GetCollider() is StaticBody3D wall && Boundary.IsAncestorOf(wall), "The rebased hull can cross the east wall.");
        var submerged = Voyage.LocalPosition(new Vector3(Corner.X - 2f, -5f, 20f));
        using var ray = PhysicsRayQueryParameters3D.Create(submerged, submerged + Vector3.Right * 4f);
        using var hit = Root.World3D.DirectSpaceState.IntersectRay(ray);
        Require(hit.Count > 0 && hit["collider"].AsGodotObject() is StaticBody3D deepWall && Boundary.IsAncestorOf(deepWall),
            "The wall does not block a submerged crossing.");
    }

    private async Task MoveHull(Vector2 point, Vector2 velocity, bool piloting = true)
    {
        var local = point - Voyage.Origin;
        float height = _game.Station.SeaHeightAt(local);
        var boat = Voyage.Boat;
        boat.Place(new(local.X, height, local.Y), EastHeading, velocity, BoatMooring.Free, Vector2.Zero, 0f);
        if (piloting) _game.Player.TakeHelm(boat.Seat, EastHeading, 0f);
        await ToSignal(this, SignalName.PhysicsFrame);
    }

    private Vector2 InsideEastWall(float distanceInside, float z = 0f) => new(Corner.X - distanceInside, z);

    private async Task Ticks(int count)
    {
        for (int tick = 0; tick < count; tick++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private void RequireLine(int count, string line) =>
        Require(_remarks.Count == count && _remarks[^1].Kind == PlayerRemarkKind.VoyageBoundary && _remarks[^1].LineId == line,
            $"Expected {count} boundary remarks ending with {line}, got {string.Join(", ", _remarks)}.");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
