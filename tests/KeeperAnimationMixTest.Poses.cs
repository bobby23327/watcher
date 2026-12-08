using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Move = PatrolPlayer.Movement;

public partial class KeeperAnimationMixTest
{
    private const float SoleTolerance = .025f, SlipTolerance = .025f, SlipContactBand = .007f;
    private const float GripTolerance = .003f, MaximumPalmStep = .14f;
    private readonly List<Frame> _frames = [];
    private readonly List<ViewFrame> _viewFrames = [];
    private PatrolPlayer _subject;
    private Skeleton3D _rig;
    private ViewSampler _viewSampler;
    private int _head, _chest, _pelvis, _handL, _handR;
    private Vector3[] _collarRim;
    private BootProbe _bootL, _bootR;
    private float? _floorHeight;
    private MarineRadioItem _radio;
    private HurricaneLanternItem _lantern;
    private MeshInstance3D _radioHousing, _lanternHousing;
    private Marker3D _radioGrip, _lanternGrip;
    private Node3D _transmitKey;
    private Vector3 _transmitRest;
    private OmniLight3D _wick;

    private readonly record struct Boot(float Clearance, Vector3 Anchor, Vector3 Forward);
    private readonly record struct Hand(Vector3 Palm, float Gap, bool Mounted);
    private readonly record struct GearFraming(Rect2 Radio, Rect2 Lantern);
    private readonly record struct ViewFrame(Move Movement, bool Grounded, float Pitch, int VisibleCollarPoints);
    private readonly record struct Frame(Vector3 Root, Vector3 View, Move Movement, float Speed, bool Grounded,
        float Head, float Pelvis, Boot LeftBoot, Boot RightBoot, Hand Radio, Hand Lantern, bool Transmitting, float ButtonTravel,
        float LanternFloorClearance, float ViewPitch, Vector3 HeadAngles, int VisibleCollarPoints, GearFraming Framing);

    private void BindRig(PatrolPlayer player, float? floorHeight = null)
    {
        var rig = player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        _subject = player;
        _floorHeight = floorHeight;
        _head = KeeperBody.RequireBone(rig, "Head");
        _chest = KeeperBody.RequireBone(rig, "Chest");
        _pelvis = KeeperBody.RequireBone(rig, "Pelvis");
        _handL = KeeperBody.RequireBone(rig, "HandL");
        _handR = KeeperBody.RequireBone(rig, "HandR");
        var uniform = rig.GetNode<MeshInstance3D>("Uniform").Mesh.SurfaceGetArrays(0);
        var vertices = uniform[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var chestLocal = rig.GetBoneGlobalRest(_chest).AffineInverse();
        _collarRim = vertices.Where(point => point.Y > KeeperCollarBounds.LipHeight).Select(point => chestLocal * point).ToArray();
        Require(_collarRim.Length > 0, "The Tripo uniform lost its collar rim probe.");
        _bootL = new(rig, vertices, true);
        _bootR = new(rig, vertices, false);
        BindItems(player);
        _rig = rig;
        _rig.SkeletonUpdated += ObserveSkeleton;
        _viewSampler = new() { ProcessPriority = player.GetNode<KeeperBody>("Keeper").ProcessPriority + 1, Observe = ObserveView };
        player.AddChild(_viewSampler);
        _viewSampler.SetProcess(false);
    }

    private void BindItems(PatrolPlayer player)
    {
        _radio = player.Hands.GetEquipped(KeeperHand.Left) as MarineRadioItem
            ?? throw new InvalidOperationException("Expected the production left-hand marine radio.");
        _lantern = player.Hands.GetEquipped(KeeperHand.Right) as HurricaneLanternItem
            ?? throw new InvalidOperationException("Expected the production right-hand hurricane lantern.");
        _radioGrip = _radio.GetNode<Marker3D>("LeftGrip");
        _lanternGrip = _lantern.GetNode<Marker3D>("RightGrip");
        _radioHousing = _radio.GetNode<MeshInstance3D>("Model/Housing");
        _lanternHousing = _lantern.GetNode<MeshInstance3D>("Model/Housing");
        _transmitKey = _radio.GetNode<Node3D>("Model/LeftTransmitKey");
        _transmitRest = _transmitKey.Position;
        _wick = _lantern.GetNode<OmniLight3D>("Wick");
    }

    private void UnbindRig()
    {
        if (_rig == null) return;
        _rig.SkeletonUpdated -= ObserveSkeleton;
        _viewSampler.SetProcess(false);
        _viewSampler.QueueFree();
        _rig = null;
    }

    private void ObserveView()
    {
        var lens = _subject.Lens.GetCameraTransform();
        _viewFrames.Add(new(_subject.CurrentMovement, _subject.HasCurrentFloor, lens.Basis.GetEuler().X,
            CountVisibleCollarPoints(_rig.GetGlobalTransformInterpolated(), lens)));
    }

    private sealed partial class ViewSampler : Node
    {
        internal Action Observe { get; init; }
        public override void _Process(double delta) => Observe();
    }

    private void ObserveSkeleton()
    {
        var root = _subject.GetGlobalTransformInterpolated().Origin;
        var lens = _subject.Lens.GetGlobalTransformInterpolated();
        var view = -lens.Basis.Z.Slide(Vector3.Up).Normalized();
        float speed = _subject.GetRealVelocity().Slide(Vector3.Up).Length();
        var world = _rig.GetGlobalTransformInterpolated();
        float floor = _floorHeight ?? root.Y;
        _frames.Add(new(root, view, _subject.CurrentMovement, speed, _subject.HasCurrentFloor,
            _rig.GetBoneGlobalPose(_head).Origin.Y, _rig.GetBoneGlobalPose(_pelvis).Origin.Y,
            _bootL.Read(world, floor), _bootR.Read(world, floor),
            ReadHand(_handL, KeeperHand.Left, _radio, _radioGrip), ReadHand(_handR, KeeperHand.Right, _lantern, _lanternGrip),
            _radio.IsUsing, _transmitKey.Position.DistanceTo(_transmitRest), LanternBottom() - floor,
            lens.Basis.GetEuler().X, _rig.GetBonePoseRotation(_head).GetEuler(), CountVisibleCollarPoints(world, lens),
            new(ProjectHousing(_radioHousing, lens), ProjectHousing(_lanternHousing, lens))));
    }

    private Rect2 ProjectHousing(MeshInstance3D mesh, Transform3D lens)
    {
        const float ReferenceAspect = 16f / 9;
        var camera = _subject.Lens;
        float slope = Mathf.Tan(Mathf.DegToRad(camera.Fov * .5f));
        var halfHeightFrame = new Vector2(slope * ReferenceAspect, -slope);
        var bounds = mesh.GetAabb();
        var toView = lens.AffineInverse() * mesh.GetGlobalTransformInterpolated();
        var smallest = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var largest = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        for (int corner = 0; corner < 8; corner++)
        {
            var point = toView * bounds.GetEndpoint(corner);
            if (-point.Z <= camera.Near) return default;
            var screen = Vector2.One * .5f + new Vector2(point.X, point.Y) / (halfHeightFrame * (-2 * point.Z));
            smallest = smallest.Min(screen);
            largest = largest.Max(screen);
        }
        return new(smallest, largest - smallest);
    }

    private int CountVisibleCollarPoints(Transform3D world, Transform3D lens)
    {
        var camera = _subject.Lens;
        var slope = camera.GetCameraProjection().GetViewportHalfExtents() / camera.Near;
        var toView = lens.AffineInverse() * world * _rig.GetBoneGlobalPose(_chest);
        return _collarRim.Count(point =>
        {
            var p = toView * point;
            float depth = -p.Z;
            return depth >= camera.Near && Mathf.Abs(p.X) <= depth * slope.X && Mathf.Abs(p.Y) <= depth * slope.Y;
        });
    }

    private static float NeckExtent(Vector3 radians)
    {
        var degrees = radians * (180f / Mathf.Pi);
        return new Vector3(degrees.X / (degrees.X < 0 ? 50 : 36), degrees.Y / 55, degrees.Z / 16).Length();
    }

    private float LanternBottom()
    {
        var box = _lanternHousing.GetAabb();
        var pose = _lanternHousing.GetGlobalTransformInterpolated();
        float bottom = float.PositiveInfinity;
        for (int corner = 0; corner < 8; corner++) bottom = Mathf.Min(bottom, (pose * box.GetEndpoint(corner)).Y);
        return bottom;
    }

    private Hand ReadHand(int bone, KeeperHand side, HandheldItem item, Marker3D grip)
    {
        var palm = _rig.GetBoneGlobalPose(bone) * KeeperArmSolver.SocketOffset(side, item.Profile.Grip);
        var held = _subject.Hands.GetHeld(side) == item;
        return new(palm, _rig.ToLocal(grip.GlobalPosition).DistanceTo(palm), held);
    }

    private async Task<Frame[]> Record(float seconds, string phase)
    {
        _frames.Clear();
        int ticks = Mathf.CeilToInt(seconds * Engine.PhysicsTicksPerSecond);
        for (int tick = 0; tick < ticks; tick++)
            await ToSignal(this, SignalName.PhysicsFrame);
        Require(_frames.Count >= Mathf.Max(1, ticks / 2), $"Too few SkeletonUpdated samples for {phase}: {_frames.Count}.");
        return _frames.ToArray();
    }

    private async Task<ViewFrame[]> RecordView(float seconds, string phase)
    {
        _viewFrames.Clear();
        _viewSampler.SetProcess(true);
        try { await Record(seconds, phase); }
        finally { _viewSampler.SetProcess(false); }
        return _viewFrames.ToArray();
    }

    private static void CheckSoles(Frame[] frames, string phase)
    {
        float lowest = frames.Min(frame => Mathf.Min(frame.LeftBoot.Clearance, frame.RightBoot.Clearance));
        float highestContact = frames.Max(frame => Mathf.Min(frame.LeftBoot.Clearance, frame.RightBoot.Clearance));
        float slip = frames.Zip(frames.Skip(1), PlantedSlip).Max();
        GD.Print($"{phase}: {frames.Length} skeleton samples, peak lift {PeakLift(frames):F3} m, " +
            $"contact {lowest:F3} to {highestContact:F3} m, planted displacement {slip:F3} m/frame.");
        Require(frames.All(frame => frame.Grounded) && lowest >= -SoleTolerance && highestContact <= SoleTolerance,
            $"{phase} lost boot support or penetrated the fixture floor.");
        Require(slip < SlipTolerance, $"A planted boot slid {slip * 1000:F1} mm in one {phase} sample.");
    }

    private static float PlantedSlip(Frame a, Frame b) =>
        Mathf.Max(PlantDisplacement(a.LeftBoot, b.LeftBoot), PlantDisplacement(a.RightBoot, b.RightBoot));

    private static float PlantDisplacement(Boot a, Boot b) =>
        Mathf.Max(a.Clearance, b.Clearance) > SlipContactBand ? 0 : (b.Anchor - a.Anchor).Slide(Vector3.Up).Length();

    private static float PeakLift(IEnumerable<Frame> frames) =>
        frames.Max(frame => Mathf.Max(frame.LeftBoot.Clearance, frame.RightBoot.Clearance));

    private static bool BothPlanted(Frame frame) =>
        Mathf.Abs(frame.LeftBoot.Clearance) <= SoleTolerance && Mathf.Abs(frame.RightBoot.Clearance) <= SoleTolerance;

    private static void CheckGripContinuity(IEnumerable<Frame> frames)
    {
        Require(frames.All(frame => frame.Lantern.Mounted && frame.Radio.Mounted),
            "A use pose changed the held item instance.");
        float gap = frames.Max(frame => Mathf.Max(frame.Lantern.Gap, frame.Radio.Gap));
        Require(gap < GripTolerance, $"An actual grip was {gap * 1000:F1} mm from its posed hand.");
        float step = frames.Zip(frames.Skip(1), (a, b) =>
            Mathf.Max(a.Lantern.Palm.DistanceTo(b.Lantern.Palm), a.Radio.Palm.DistanceTo(b.Radio.Palm))).Max();
        Require(step < MaximumPalmStep, $"A rendered palm moved {step * 1000:F1} mm in one sample.");
    }

    private sealed class BootProbe
    {
        private const float SoleBand = .060f, TreadBand = .005f;
        private readonly Skeleton3D _rig;
        private readonly int _bone;
        private readonly Vector3[] _sole;
        private readonly Vector3 _heel, _toe;

        internal BootProbe(Skeleton3D rig, Vector3[] vertices, bool left)
        {
            _rig = rig;
            _bone = KeeperBody.RequireBone(rig, left ? "BootL" : "BootR");
            var toBone = rig.GetBoneGlobalRest(_bone).AffineInverse();
            _sole = vertices.Where(p => (p.X < 0) == left && p.Y < SoleBand).Select(p => toBone * p).ToArray();
            float bottom = _sole.Min(p => p.Y);
            var tread = _sole.Where(p => p.Y <= bottom + TreadBand);
            _heel = tread.MaxBy(p => p.Z);
            _toe = tread.MinBy(p => p.Z);
        }

        internal Boot Read(Transform3D world, float floor)
        {
            var pose = world * _rig.GetBoneGlobalPose(_bone);
            float lowest = float.PositiveInfinity;
            foreach (var point in _sole) lowest = Mathf.Min(lowest, (pose * point).Y - floor);
            return new(lowest, FlatAnchor(pose), -pose.Basis.Z.Slide(Vector3.Up).Normalized());
        }

        private Vector3 FlatAnchor(Transform3D boot)
        {
            float pitch = Mathf.Atan2(-boot.Basis.Z.Y, boot.Basis.Y.Y);
            var pivot = pitch >= 0 ? _heel : _toe;
            var across = boot.Basis.X.Slide(Vector3.Up).Normalized();
            var flat = new Basis(across, Vector3.Up, across.Cross(Vector3.Up));
            // Compare the planted anchor even as the visible tread rolls from heel to toe.
            return boot.Origin - flat * (pivot - new Basis(Vector3.Right, pitch) * pivot);
        }
    }
}
