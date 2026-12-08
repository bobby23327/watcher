using Godot;
using System;

internal sealed class LeviathanSoftBodySpine
{
    internal const int JointCount = 16;
    private const int SegmentCount = JointCount - 1;
    private const int ConstraintIterations = 4;
    private const float BreachGravity = 10.6f;
    private const float MaxBendCos = 0.945f; // ~19 deg max angle per vertebra keeps curvature silky smooth.
    private const float FleshOmega = 5.2f;
    private const float FleshDamping = 0.72f;
    private const float FinOmega = 6.2f;
    private const float FinDamping = 0.52f;
    private const float ActionBreachSlam = 1;
    private const float ActionTailSlap = 2;

    // Anatomical flexibility from rigid spermaceti skull (0..4) -> supple torso (5..10) -> whip-like tail (11..15).
    private static readonly float[] SpringFollowRate =
    [
        26f, 23f, 20f, 18f, 16f,
        14f, 12.5f, 11.5f, 10.5f, 9.8f,
        9.2f, 8.5f, 8.0f, 7.5f, 7.0f, 6.6f,
    ];

    private static readonly float[] WaveAmpProfile =
    [
        0.04f, 0.06f, 0.10f, 0.16f, 0.25f,
        0.38f, 0.54f, 0.72f, 0.92f, 1.15f,
        1.40f, 1.68f, 1.98f, 2.30f, 2.65f, 3.00f,
    ];

    private readonly Vector3[] _joints = new Vector3[JointCount];
    private readonly Vector3[] _prevJoints = new Vector3[JointCount];
    private readonly Vector3[] _targets = new Vector3[JointCount];
    private readonly Vector3[] _tangents = new Vector3[JointCount];
    private readonly Vector3[] _ups = new Vector3[JointCount];
    private readonly float[] _rolls = new float[JointCount];
    private readonly float[] _fleshVal = new float[JointCount];
    private readonly float[] _fleshVel = new float[JointCount];
    private readonly float[] _finVal = new float[JointCount];
    private readonly float[] _finVel = new float[JointCount];
    private readonly bool[] _wasSubmerged = new bool[JointCount];
    private readonly Vector4[] _packedPos = new Vector4[JointCount];
    private readonly Vector4[] _packedUp = new Vector4[JointCount];

    private ulong _boundId;
    private bool _initialized;
    private float _bodyScale = 1f;
    private Vector3 _rootOrigin;
    private Aabb _bounds;

    internal Vector4[] PackedPositions => _packedPos;
    internal Vector4[] PackedUps => _packedUp;
    internal Vector3 RootOrigin => _rootOrigin;
    internal Aabb LocalBounds => _bounds;

    internal void Reset()
    {
        _initialized = false;
        _boundId = 0;
        Array.Clear(_fleshVal);
        Array.Clear(_fleshVel);
        Array.Clear(_finVal);
        Array.Clear(_finVel);
        Array.Clear(_rolls);
    }

    internal void Rebase(Vector3 shift)
    {
        if (!_initialized || shift == Vector3.Zero) return;
        _rootOrigin += shift;
        for (int i = 0; i < JointCount; i++)
        {
            _joints[i] += shift;
            _prevJoints[i] += shift;
        }
    }

    internal void Step(in LeviathanVisualPose pose, float delta, float clock)
    {
        float dt = Mathf.Clamp(delta, 1f / 240f, 0.05f);
        float length = Mathf.Max(10f, pose.BodyLengthMeters);
        float segLen = length / SegmentCount;
        _bodyScale = length / LeviathanMeshBuilder.LengthMeters;

        bool reinit = !_initialized || _boundId != pose.Id
            || _joints[7].DistanceSquaredTo(pose.LocalPosition) > length * length * 2.25f;

        BuildTargetCurve(in pose, segLen, clock);

        if (reinit)
        {
            SnapToTargets(in pose);
            _boundId = pose.Id;
            _initialized = true;
        }
        else
        {
            IntegrateSoftJoints(in pose, segLen, dt);
        }

        SolveFramesAndSprings(in pose, dt);
        PackUniforms(in pose);
    }

    internal Vector3 SampleWorldPoint(Vector3 restPoint)
    {
        if (!_initialized) return _rootOrigin + restPoint * _bodyScale;
        float s = Mathf.Clamp((restPoint.Z + LeviathanMeshBuilder.HalfLength) / LeviathanMeshBuilder.LengthMeters, 0f, 1f);
        float scaled = s * SegmentCount;
        int i = Math.Clamp((int)scaled, 0, SegmentCount - 1);
        float t = scaled - i;

        Vector3 p0 = _joints[Math.Max(0, i - 1)];
        Vector3 p1 = _joints[i];
        Vector3 p2 = _joints[i + 1];
        Vector3 p3 = _joints[Math.Min(SegmentCount, i + 2)];

        Vector3 center = CatmullRom(p0, p1, p2, p3, t);
        Vector3 deriv = CatmullRomTangent(p0, p1, p2, p3, t);
        Vector3 backAxis = deriv.LengthSquared() > 1e-6f ? deriv.Normalized() : _tangents[i];
        Vector3 fwd = -backAxis;
        Vector3 up = _ups[i].Lerp(_ups[i + 1], t);
        up = (up - fwd * up.Dot(fwd));
        up = up.LengthSquared() > 1e-6f ? up.Normalized() : Vector3.Up;
        Vector3 right = fwd.Cross(up).Normalized();
        return center + right * (restPoint.X * _bodyScale) + up * (restPoint.Y * _bodyScale);
    }

    private void BuildTargetCurve(in LeviathanVisualPose pose, float segLen, float clock)
    {
        Vector3 fwdHoriz = new(-Mathf.Sin(pose.YawRadians), 0f, -Mathf.Cos(pose.YawRadians));
        Vector3 rightHoriz = new(Mathf.Cos(pose.YawRadians), 0f, -Mathf.Sin(pose.YawRadians));

        if (pose.ActionKind == ActionBreachSlam)
        {
            BuildBreachTargets(in pose, fwdHoriz, rightHoriz, segLen);
            return;
        }
        if (pose.ActionKind == ActionTailSlap)
        {
            BuildTailSlapTargets(in pose, fwdHoriz, rightHoriz, segLen, clock);
            return;
        }
        BuildSwimTargets(in pose, fwdHoriz, rightHoriz, segLen, clock);
    }

    private void BuildBreachTargets(in LeviathanVisualPose pose, Vector3 fwdHoriz, Vector3 rightHoriz, float segLen)
    {
        float vh = MathF.Max(9.5f, MathF.Sqrt(pose.Velocity.X * pose.Velocity.X + pose.Velocity.Z * pose.Velocity.Z));
        float vyCenter = pose.Velocity.Y;
        float seaY = pose.WaterlineLocalY;

        // Walk forward (head) and backward (tail) from body center by EXACT arc length segLen along the ballistic curve!
        // Submerged segments gently flatten toward horizontal deep-sea glide, producing a living J -> Rainbow -> Dive arch.
        Vector3 center = pose.LocalPosition;
        float halfStep = segLen * 0.5f;
        Vector3 curPos = center;
        float curVy = vyCenter;
        StepBallisticArc(ref curPos, ref curVy, fwdHoriz, vh, +halfStep, seaY);
        _targets[7] = curPos;
        for (int j = 6; j >= 0; j--)
        {
            StepBallisticArc(ref curPos, ref curVy, fwdHoriz, vh, +segLen, seaY);
            _targets[j] = curPos;
        }

        curPos = center;
        curVy = vyCenter;
        StepBallisticArc(ref curPos, ref curVy, fwdHoriz, vh, -halfStep, seaY);
        _targets[8] = curPos;
        for (int j = 9; j < JointCount; j++)
        {
            StepBallisticArc(ref curPos, ref curVy, fwdHoriz, vh, -segLen, seaY);
            _targets[j] = curPos;
        }

        // Layer organic travelling cetacean muscle stroke + subtle 3D S-sway along the curved spine normal.
        for (int j = 0; j < JointCount; j++)
        {
            float s = (float)j / SegmentCount;
            Vector3 back = j == 0 ? _targets[1] - _targets[0]
                : j == SegmentCount ? _targets[j] - _targets[j - 1]
                : _targets[j + 1] - _targets[j - 1];
            Vector3 fwd = back.LengthSquared() > 1e-6f ? -back.Normalized() : fwdHoriz;
            Vector3 arcNormal = rightHoriz.Cross(fwd).Normalized();
            if (arcNormal.Y < 0f) arcNormal = -arcNormal;

            float wavePhase = pose.FlukePhase - 4.5f * s;
            float stroke = Mathf.Sin(wavePhase) * WaveAmpProfile[j] * (0.34f + 0.66f * pose.FlukeAmplitude) * _bodyScale;
            float lateral = Mathf.Sin(pose.FlukePhase * 0.52f - 3.4f * s + pose.Id * 0.7f)
                * (0.22f + 1.15f * s * s) * _bodyScale;
            _targets[j] += arcNormal * stroke + rightHoriz * lateral;
        }
    }

    private static void StepBallisticArc(ref Vector3 pos, ref float vy, Vector3 fwdHoriz, float vh, float signedStep, float seaY)
    {
        float sign = signedStep >= 0f ? 1f : -1f;
        float dist = MathF.Abs(signedStep);
        float subDepth = seaY - pos.Y;
        // Underwater segments curve gracefully toward horizontal swimming instead of shooting straight down vertically.
        float waterFlatten = Mathf.SmoothStep(2.0f, 16.0f, subDepth);
        float effVy = Mathf.Lerp(vy, vy * 0.32f, waterFlatten);
        float speed = MathF.Sqrt(vh * vh + effVy * effVy);
        float dt = dist / MathF.Max(speed, 4f);
        float effG = BreachGravity * (1f - 0.72f * waterFlatten);
        float midVy = effVy - 0.5f * effG * (sign * dt);
        Vector3 dir = new Vector3(fwdHoriz.X * vh, midVy, fwdHoriz.Z * vh).Normalized();
        pos += dir * (sign * dist);
        vy -= effG * (sign * dt);
    }

    private void BuildTailSlapTargets(in LeviathanVisualPose pose, Vector3 fwdHoriz, Vector3 rightHoriz, float segLen, float clock)
    {
        float p = Mathf.Clamp(pose.ActionProgress, 0f, 1f);
        float lift = Mathf.SmoothStep(0.04f, 0.34f, p);
        float whip = Mathf.SmoothStep(0.80f, 1.0f, p);
        float seaY = pose.WaterlineLocalY;

        // Forebody dives down underwater as anchor; rear lumbar & massive crescent fluke coil high up into the sky then crack down!
        for (int j = 0; j < JointCount; j++)
        {
            float s = (float)j / SegmentCount;
            float rear = Mathf.SmoothStep(0.32f, 1.0f, s);
            // Travelling whip delay: hips crack downward slightly before the fluke tip snaps onto the sea!
            float localWhip = Mathf.SmoothStep(0.76f + 0.08f * rear, 0.94f + 0.06f * rear, p);
            float archAngle = Mathf.Lerp(-0.78f * (1f - rear), (1.32f * lift - 1.55f * localWhip) * rear, rear);
            float dist = (7.5f - j) * segLen;
            float sway = Mathf.Sin(clock * 2.2f - s * 3.8f) * 0.9f * rear * _bodyScale;
            float y = seaY - 4.8f * (1f - rear) + Mathf.Sin(archAngle) * (MathF.Abs(dist) * 0.92f) * rear
                - 1.6f * (1f - rear) * lift;
            if (j < 6) y = seaY - 4.6f - (5 - j) * 1.15f * lift;
            float horiz = dist * Mathf.Cos(archAngle * 0.65f);
            _targets[j] = new Vector3(
                pose.LocalPosition.X + fwdHoriz.X * horiz + rightHoriz.X * sway,
                y,
                pose.LocalPosition.Z + fwdHoriz.Z * horiz + rightHoriz.Z * sway);
        }
    }

    private void BuildSwimTargets(in LeviathanVisualPose pose, Vector3 fwdHoriz, Vector3 rightHoriz, float segLen, float clock)
    {
        float halfLen = segLen * SegmentCount * 0.5f;
        float pitch = pose.PitchRadians;
        Vector3 headForward = (fwdHoriz * Mathf.Cos(pitch) + Vector3.Up * Mathf.Sin(pitch)).Normalized();
        Vector3 headUp = rightHoriz.Cross(headForward).Normalized();
        if (headUp.Y < 0f) headUp = -headUp;

        float latCurvature = pose.LateralBend * 0.085f;
        for (int j = 0; j < JointCount; j++)
        {
            float s = (float)j / SegmentCount;
            float dist = halfLen - j * segLen;
            float bend = latCurvature * (dist * dist) * 0.14f;
            float wave = Mathf.Sin(pose.FlukePhase - 4.6f * s) * WaveAmpProfile[j] * (0.35f + 0.65f * pose.FlukeAmplitude) * _bodyScale;
            float sway = Mathf.Sin(pose.FlukePhase * 0.58f - 3.6f * s + clock * 0.25f) * (0.20f + 1.15f * s * s) * _bodyScale;
            _targets[j] = pose.LocalPosition + headForward * dist + rightHoriz * (bend + sway) + headUp * wave;
        }
    }

    private void SnapToTargets(in LeviathanVisualPose pose)
    {
        for (int j = 0; j < JointCount; j++)
        {
            _joints[j] = _prevJoints[j] = _targets[j];
            _rolls[j] = pose.RollRadians;
            _wasSubmerged[j] = _joints[j].Y < pose.WaterlineLocalY;
            _fleshVal[j] = _fleshVel[j] = 0f;
            _finVal[j] = _finVel[j] = 0f;
        }
    }

    private void IntegrateSoftJoints(in LeviathanVisualPose pose, float segLen, float dt)
    {
        bool breach = pose.ActionKind == ActionBreachSlam;
        bool tailSlap = pose.ActionKind == ActionTailSlap;
        float inertiaKeep = breach ? 0.52f : (tailSlap ? 0.42f : 0.64f);

        for (int j = 0; j < JointCount; j++)
        {
            Vector3 vel = (_joints[j] - _prevJoints[j]) * inertiaKeep;
            _prevJoints[j] = _joints[j];

            // Verlet inertia + anatomically graded spring follow toward the target path (head leads, tail trails & whips!).
            Vector3 predicted = _joints[j] + vel;
            float follow = 1f - MathF.Exp(-SpringFollowRate[j] * (breach ? 1.15f : 0.85f) * dt);
            if (!breach && !tailSlap && j > 2) follow *= Mathf.Lerp(0.85f, 0.34f, (j - 2f) / (SegmentCount - 2f));
            _joints[j] = predicted.Lerp(_targets[j], follow);
        }

        // Exact follow-the-leader arc-length conservation + angular smoothness projection (ZERO stretching, ZERO kinks).
        for (int iter = 0; iter < ConstraintIterations; iter++)
        {
            _joints[0] = _joints[0].Lerp(_targets[0], breach ? 0.62f : 0.72f);
            for (int j = 1; j < JointCount; j++)
            {
                Vector3 delta = _joints[j] - _joints[j - 1];
                float len = delta.Length();
                if (len < 1e-4f) delta = Vector3.Back * segLen;
                else delta *= segLen / len;
                _joints[j] = _joints[j - 1] + delta;

                if (j >= 2) ClampJointAngle(j, segLen);
            }
        }
    }

    private void ClampJointAngle(int j, float segLen)
    {
        Vector3 prevDir = (_joints[j - 1] - _joints[j - 2]).Normalized();
        Vector3 curVec = _joints[j] - _joints[j - 1];
        float len = curVec.Length();
        if (len < 1e-4f) return;
        Vector3 curDir = curVec / len;
        float cos = prevDir.Dot(curDir);
        if (cos >= MaxBendCos) return;
        Vector3 perp = curDir - prevDir * cos;
        float perpLen = perp.Length();
        Vector3 clampedDir = perpLen > 1e-4f
            ? (prevDir * MaxBendCos + (perp / perpLen) * MathF.Sqrt(1f - MaxBendCos * MaxBendCos)).Normalized()
            : prevDir;
        _joints[j] = _joints[j - 1] + clampedDir * segLen;
    }

    private void SolveFramesAndSprings(in LeviathanVisualPose pose, float dt)
    {
        for (int j = 0; j < JointCount; j++)
        {
            Vector3 back = j == 0 ? _joints[1] - _joints[0]
                : j == SegmentCount ? _joints[j] - _joints[j - 1]
                : _joints[j + 1] - _joints[j - 1];
            _tangents[j] = back.LengthSquared() > 1e-6f ? back.Normalized() : Vector3.Back;
        }

        // Progressive head-to-tail helical torsional roll: head rolls into the breach flank-slam first, tail follows behind!
        for (int j = 0; j < JointCount; j++)
        {
            float s = (float)j / SegmentCount;
            float lagRate = Mathf.Lerp(11.5f, 3.4f, s);
            float targetRoll = pose.RollRadians * (1f - 0.22f * s);
            _rolls[j] = Mathf.Lerp(_rolls[j], targetRoll, 1f - MathF.Exp(-lagRate * dt));
        }

        // Parallel-transport (Bishop) twist-free up frame from head to tail, then apply local helical roll.
        Vector3 fwd0 = -_tangents[0];
        Vector3 baseUp = MathF.Abs(fwd0.Y) < 0.94f ? Vector3.Up : new Vector3(-Mathf.Cos(pose.YawRadians), 0f, Mathf.Sin(pose.YawRadians));
        Vector3 up0 = (baseUp - fwd0 * baseUp.Dot(fwd0)).Normalized();
        _ups[0] = RotateAroundAxis(up0, fwd0, _rolls[0]);

        Vector3 transportUp = up0;
        for (int j = 1; j < JointCount; j++)
        {
            Vector3 prevFwd = -_tangents[j - 1];
            Vector3 curFwd = -_tangents[j];
            transportUp = ParallelTransport(transportUp, prevFwd, curFwd);
            _ups[j] = RotateAroundAxis(transportUp, curFwd, _rolls[j]);
        }

        // Per-vertebra soft-body flesh impact jiggle & hydro-elastic fin flex springs.
        for (int j = 0; j < JointCount; j++)
        {
            bool submerged = _joints[j].Y < pose.WaterlineLocalY;
            Vector3 jointVel = (_joints[j] - _prevJoints[j]) / dt;
            if (submerged != _wasSubmerged[j])
            {
                _wasSubmerged[j] = submerged;
                float impactSpeed = MathF.Min(26f, MathF.Abs(jointVel.Y));
                float dir = submerged ? -1f : 0.65f; // Splashdown gently compresses blubber; breach rebounds smoothly.
                _fleshVel[j] += dir * (0.08f + 0.012f * impactSpeed);
                _finVel[j] += -MathF.Sign(jointVel.Y) * (0.38f + 0.045f * impactSpeed);
            }

            float accelY = -jointVel.Dot(_ups[j]);
            float targetFin = Mathf.Clamp(accelY * 0.032f, -0.78f, 0.78f);
            StepSpring(ref _fleshVal[j], ref _fleshVel[j], 0f, FleshOmega, FleshDamping, dt, 0.035f);
            StepSpring(ref _finVal[j], ref _finVel[j], targetFin, FinOmega, FinDamping, dt, 0.90f);
        }

        // Spatial coupling along adjacent vertebrae keeps soft-body blubber compression smooth with zero ribbed bands.
        for (int pass = 0; pass < 2; pass++)
        {
            float prev = _fleshVal[0];
            for (int j = 1; j < SegmentCount; j++)
            {
                float cur = _fleshVal[j];
                _fleshVal[j] = 0.25f * prev + 0.50f * cur + 0.25f * _fleshVal[j + 1];
                prev = cur;
            }
        }
    }

    private void PackUniforms(in LeviathanVisualPose pose)
    {
        _rootOrigin = _joints[7].Lerp(_joints[8], 0.5f);
        Vector3 min = Vector3.Zero;
        Vector3 max = Vector3.Zero;
        float pad = 7.2f * _bodyScale;

        for (int j = 0; j < JointCount; j++)
        {
            Vector3 local = (_joints[j] - _rootOrigin) / _bodyScale;
            if (j == 0) min = max = local;
            else
            {
                min = min.Min(local);
                max = max.Max(local);
            }
            _packedPos[j] = new Vector4(local.X, local.Y, local.Z, 1f + _fleshVal[j]);
            _packedUp[j] = new Vector4(_ups[j].X, _ups[j].Y, _ups[j].Z, _finVal[j]);
        }

        Vector3 margin = new(pad, pad, pad);
        _bounds = new Aabb(min - margin, (max - min) + margin * 2f);
    }

    private static void StepSpring(ref float value, ref float velocity, float target, float omega, float damping, float dt, float clamp)
    {
        float force = (target - value) * (omega * omega) - 2f * damping * omega * velocity;
        velocity += force * dt;
        value = Mathf.Clamp(value + velocity * dt, -clamp, clamp);
    }

    private static Vector3 ParallelTransport(Vector3 up, Vector3 fromFwd, Vector3 toFwd)
    {
        Vector3 axis = fromFwd.Cross(toFwd);
        float sin = axis.Length();
        if (sin > 1e-5f)
        {
            float angle = MathF.Atan2(sin, Mathf.Clamp(fromFwd.Dot(toFwd), -1f, 1f));
            up = RotateAroundAxis(up, axis / sin, angle);
        }
        up -= toFwd * up.Dot(toFwd);
        return up.LengthSquared() > 1e-6f ? up.Normalized() : Vector3.Up;
    }

    private static Vector3 RotateAroundAxis(Vector3 v, Vector3 axis, float angle)
    {
        if (MathF.Abs(angle) < 1e-5f) return v;
        var (s, c) = MathF.SinCos(angle);
        return (v * c + axis.Cross(v) * s + axis * (axis.Dot(v) * (1f - c))).Normalized();
    }

    private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        return 0.5f * (2f * p1
            + (-p0 + p2) * t
            + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
            + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    private static Vector3 CatmullRomTangent(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t;
        return 0.5f * ((-p0 + p2)
            + 2f * (2f * p0 - 5f * p1 + 4f * p2 - p3) * t
            + 3f * (-p0 + 3f * p1 - 3f * p2 + p3) * t2);
    }
}
