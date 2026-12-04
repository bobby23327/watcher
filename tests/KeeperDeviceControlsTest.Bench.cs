using Godot;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperDeviceControlsTest
{
    private const float OffCenterStance = .15f;
    private const float BeyondArmReach = .45f;
    private const int BenchTravelTicks = 90;

    private async Task CheckStationWrists(FacilityBench[] benches)
    {
        foreach (var bench in benches) await CheckBenchWrist(bench, 0f);
        var sounding = benches.Single(b => b.Test == FacilityBench.Equipment.SoundingLine);
        await CheckBenchWrist(sounding, -OffCenterStance);
        await CheckBenchWrist(sounding, OffCenterStance);
        await CheckBenchRelease(sounding);
    }

    private async Task CheckBenchRelease(FacilityBench bench)
    {
        await Visit(bench);
        var readout = bench.GetChildren().OfType<Label3D>().Single();
        SendAction(Use, true);
        try
        {
            await Ticks(35);
            Require(HasBenchHand(), $"{bench.Test} must acquire a grip before the player backs away.");
            await Visit(bench, standBack: BeyondArmReach);
            Require(!HasBenchHand(), $"{bench.Test} retained a hand beyond arm reach.");
        }
        finally { SendAction(Use, false); }
        await Ticks(4);
        Require(readout.Text == bench.Legend, $"Losing a grip operated {bench.Test} on release.");
        await Tap(Use);
        Require(readout.Text != bench.Legend && !HasBenchHand(), $"The distant tap should operate {bench.Test} with no grip.");
    }

    private bool HasBenchHand() => Player.TryGetDeviceHand(KeeperHand.Left, out _) || Player.TryGetDeviceHand(KeeperHand.Right, out _);

    private async Task CheckBenchWrist(FacilityBench bench, float lateralOffset)
    {
        await Visit(bench, lateralOffset);
        var control = bench.GetNode<HandControl>("Control");
        control.PresentPosition(0f, 0f);
        SendAction(Use, true);
        try
        {
            await Ticks(35);
            bool left = Player.TryGetDeviceHand(KeeperHand.Left, out _);
            bool right = Player.TryGetDeviceHand(KeeperHand.Right, out _);
            Require(left != right, $"{bench.Test} at {lateralOffset:F2} m did not acquire a single grip.");
            var hand = left ? KeeperHand.Left : KeeperHand.Right;
            await MeasureBenchTravel(bench, control, hand, lateralOffset);
        }
        finally
        {
            Player.CancelInteractions();
            SendAction(Use, false);
        }
        await Ticks(4);
    }

    private async Task MeasureBenchTravel(FacilityBench bench, HandControl control, KeeperHand hand, float lateralOffset)
    {
        var label = $"{bench.Test} {hand} at {lateralOffset:+0.00;-0.00;0.00} m";
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        var grip = control.GetNode<Marker3D>("Travel/Grip");
        var probe = new BenchWristProbe(rig, grip, hand, bench.Contact(hand).Grip);
        rig.SkeletonUpdated += probe.Observe;
        try
        {
            for (int i = 0; i <= BenchTravelTicks; i++)
            {
                control.PresentPosition((float)i / BenchTravelTicks, 0f);
                await Ticks(1);
                Require(Player.TryGetDeviceHand(hand, out _), $"{label} lost contact at {i}/{BenchTravelTicks}.");
            }
        }
        finally { rig.SkeletonUpdated -= probe.Observe; }
        probe.RequireStable(label);
    }

    private sealed class BenchWristProbe
    {
        private const float PalmDriftLimit = .026f, WristEnvelopeTolerance = 1.08f;
        private const float TwistToleranceDegrees = 4f, StepLimitDegrees = 15f;
        private readonly Skeleton3D _rig;
        private readonly Marker3D _anchor;
        private readonly KeeperHand _hand;
        private readonly Vector3 _socket;
        private readonly int _wrist, _forearm;
        private readonly Quaternion _neutral;
        private readonly GloveCoverProbe _cover;
        private Quaternion? _last;
        private float _drift, _envelope, _twist, _step;
        private int _samples;

        internal BenchWristProbe(Skeleton3D rig, Marker3D anchor, KeeperHand hand, KeeperGrip grip)
        {
            (_rig, _anchor, _hand) = (rig, anchor, hand);
            _socket = KeeperArmSolver.SocketOffset(hand, grip);
            string suffix = hand == KeeperHand.Left ? "L" : "R";
            _wrist = KeeperBody.RequireBone(rig, "Hand" + suffix);
            _forearm = KeeperBody.RequireBone(rig, "Forearm" + suffix);
            var rest = rig.GetBoneGlobalRest(_forearm).Origin.DirectionTo(rig.GetBoneGlobalRest(_wrist).Origin);
            _neutral = new(Vector3.Forward, rest);
            _cover = new(rig, hand);
        }

        internal void Observe()
        {
            var wrist = _rig.GetBoneGlobalPose(_wrist);
            _cover.Observe(wrist);
            var palm = _rig.GetGlobalTransformInterpolated() * (wrist * _socket);
            _drift = Mathf.Max(_drift, palm.DistanceTo(_anchor.GetGlobalTransformInterpolated().Origin));
            var forearm = _rig.GetBoneGlobalPose(_forearm).Basis.GetRotationQuaternion();
            var relative = (forearm * _neutral).Inverse() * wrist.Basis.GetRotationQuaternion();
            var forward = relative * Vector3.Forward;
            float bend = forward.AngleTo(Vector3.Forward);
            var tangent = forward.Slide(Vector3.Forward).Normalized() * bend;
            float flexion = tangent.Dot(KeeperArmSolver.PalmFacing(_hand)) / KeeperArmSolver.BenchFlexion;
            float deviation = tangent.Dot(KeeperArmSolver.ThumbSide(_hand)) / KeeperArmSolver.BenchDeviation;
            _envelope = Mathf.Max(_envelope, new Vector2(flexion, deviation).Length());
            var roll = new Quaternion(forward, Vector3.Forward) * relative;
            _twist = Mathf.Max(_twist, Mathf.Abs(Mathf.Wrap(-2f * Mathf.Atan2(roll.Z, roll.W), -Mathf.Pi, Mathf.Pi)));
            if (_last is { } previous) _step = Mathf.Max(_step, previous.AngleTo(relative));
            _last = relative;
            _samples++;
        }

        internal void RequireStable(string label)
        {
            float twist = Mathf.RadToDeg(_twist), step = Mathf.RadToDeg(_step);
            GD.Print($"{label}: {_samples} poses, palm {_drift * 1000:F1} mm, bend {_envelope:P0} of limit, roll {twist:F1}°, step {step:F1}°.");
            Require(_samples >= BenchTravelTicks && _drift <= PalmDriftLimit, $"{label} slipped off the grip.");
            Require(_envelope <= WristEnvelopeTolerance && twist <= Mathf.RadToDeg(KeeperArmSolver.BenchForearmAndWristTwist) + TwistToleranceDegrees &&
                step <= StepLimitDegrees, $"{label} exceeded the wrist limits or snapped during the throw.");
            _cover.RequireRecess(label);
        }
    }

    private sealed class GloveCoverProbe
    {
        // The cuff rim ends about 9 mm behind the wrist joint in the hand's frame.
        private const float CapBand = .001f, MinimumRecess = .015f;
        private readonly record struct Influence(int Bone, Vector3 Local, float Weight);
        private readonly Skeleton3D _rig;
        private readonly Influence[][] _cap;
        private float _recess = float.PositiveInfinity;

        internal GloveCoverProbe(Skeleton3D rig, KeeperHand hand)
        {
            _rig = rig;
            var glove = rig.GetNode<MeshInstance3D>(hand == KeeperHand.Left ? "LeftGlove" : "RightGlove");
            var arrays = glove.Mesh.SurfaceGetArrays(0);
            var stations = arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
            var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var binds = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
            var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
            Require(points.Length > 0 && stations.Length == points.Length && weights.Length == binds.Length &&
                binds.Length % points.Length == 0, "The glove must expose skinned vertices and wrist coordinates.");
            float cap = stations.Min(p => p.X);
            int stride = binds.Length / points.Length;
            Require(stride is 4 or 8, "The glove must have a supported skin influence layout.");
            _cap = Enumerable.Range(0, points.Length).Where(i => stations[i].X <= cap + CapBand)
                .Select(i => ReadWeights(glove.Skin, points[i], binds, weights, i * stride, stride)).ToArray();
            Require(_cap.Length >= 3, "The glove cap must have a skinned surface.");
        }

        private Influence[] ReadWeights(Skin skin, Vector3 point, int[] binds, float[] weights, int start, int count) =>
            Enumerable.Range(start, count).Where(i => weights[i] > 0f).Select(i =>
            {
                int bind = binds[i];
                var name = skin.GetBindName(bind);
                int bone = name.IsEmpty ? skin.GetBindBone(bind) : KeeperBody.RequireBone(_rig, name);
                Require(bone >= 0, $"The glove refers to an unresolved bind slot {bind}.");
                return new Influence(bone, skin.GetBindPose(bind) * point, weights[i]);
            }).ToArray();

        internal void Observe(Transform3D wrist)
        {
            var forward = wrist.Basis * Vector3.Forward;
            foreach (var vertex in _cap)
            {
                var point = Vector3.Zero;
                foreach (var link in vertex) point += (_rig.GetBoneGlobalPose(link.Bone) * link.Local) * link.Weight;
                _recess = Mathf.Min(_recess, (wrist.Origin - point).Dot(forward));
            }
        }

        internal void RequireRecess(string label)
        {
            GD.Print($"{label}: glove cap {1000f * _recess:F1} mm behind the wrist.");
            Require(float.IsFinite(_recess) && _recess >= MinimumRecess, $"{label} pulled the glove cap toward the cuff opening.");
        }
    }
}
