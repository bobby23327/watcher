using Godot;
using System;
using System.Runtime.CompilerServices;
using Watcher.Domain.Environment;

internal readonly record struct GullTrim(float WingSweep, float Flare, Vector3 LookDirection, float HeadTilt, float Call);

internal readonly struct GullView
{
    private const int FrustumPlaneCount = 6;
    private const float PatrolFieldOfView = 74;
    private static readonly float PatrolProjection = 1 / Mathf.Tan(Mathf.DegToRad(PatrolFieldOfView / 2));
    private static readonly ConditionalWeakTable<Camera3D, CameraView> CameraViews = new();
    private readonly Plane _near, _far, _left, _top, _right, _bottom;
    private readonly bool _hasCamera;
    private readonly Vector3 _position;
    private readonly float _geometryDistanceScaleSquared;

    private GullView(Vector3 position, Godot.Collections.Array planes, float geometryDistanceScale)
    {
        if (planes.Count != FrustumPlaneCount) throw new InvalidOperationException("Expected six gull view frustum planes.");
        _position = position;
        _hasCamera = true;
        _geometryDistanceScaleSquared = geometryDistanceScale * geometryDistanceScale;
        _near = planes[0].AsPlane();
        _far = planes[1].AsPlane();
        _left = planes[2].AsPlane();
        _top = planes[3].AsPlane();
        _right = planes[4].AsPlane();
        _bottom = planes[5].AsPlane();
    }

    private sealed class CameraView
    {
        private (Transform3D Pose, Projection Projection, Camera3D.ProjectionType Mode)? _camera;
        private GullView _view;

        internal GullView Read(Camera3D camera)
        {
            var frame = (Pose: camera.GetCameraTransform(), Projection: camera.GetCameraProjection(), Mode: camera.Projection);
            if (_camera == frame) return _view;
            using var planes = (Godot.Collections.Array)camera.GetFrustum();
            float geometryScale = frame.Mode == Camera3D.ProjectionType.Orthogonal ? 0 : PatrolProjection / frame.Projection.Y.Y;
            _view = new GullView(frame.Pose.Origin, planes, geometryScale);
            _camera = frame;
            return _view;
        }
    }

    internal static GullView FromCamera(Camera3D camera) =>
        camera == null ? default : CameraViews.GetValue(camera, static _ => new CameraView()).Read(camera);

    internal float DistanceSquared(Vector3 point) => _hasCamera ? _position.DistanceSquaredTo(point) : 0;
    internal float GeometryDistanceSquared(float distanceSquared) => distanceSquared * _geometryDistanceScaleSquared;

    internal bool ContainsGull(Vector3 point)
    {
        const float perchAndWingMargin = GullModel.HalfSpan * 1.1f;
        return !_hasCamera || (_near.DistanceTo(point) <= perchAndWingMargin && _far.DistanceTo(point) <= perchAndWingMargin
            && _left.DistanceTo(point) <= perchAndWingMargin && _top.DistanceTo(point) <= perchAndWingMargin
            && _right.DistanceTo(point) <= perchAndWingMargin && _bottom.DistanceTo(point) <= perchAndWingMargin);
    }
}

internal sealed class GullModel
{
    internal const float HalfSpan = 0.96f;
    internal const float FootHeight = 0.215f;
    internal const string DistantModelPath = "res://world/weather/gulls/art/silver_gull_distant.glb";
    private const float DistantGeometryEnterMeters = 50, DistantGeometryExitMeters = 44;
    private const float ModifierDistanceMeters = 18, ShadowDistanceMeters = 30, FullPoseDistanceMeters = 35;
    private const float DistantPoseInterval = 1f / 18;
    private const int DistantPoseStagger = 8;
    private const double ContactBlendSeconds = 0.06, FlightBlendSeconds = 0.14;
    private static readonly PackedScene Scene = GD.Load<PackedScene>("res://world/weather/gulls/silver_gull.tscn");
    private static readonly Mesh DistantGeometry = LoadDistantGeometry();
    private static readonly StringName[] Names = { "glide", "flap", "land", "settle", "perch", "turn", "takeoff" };
    private readonly AnimationPlayer _player;
    private readonly Skeleton3D _skeleton;
    private readonly GullPoseModifier _trim;
    private readonly Node3D _root;
    private readonly MeshInstance3D _mesh;
    private readonly Mesh _detailedGeometry;
    private readonly GullWingFold _wingFold;
    private readonly GeometryInstance3D.ShadowCastingSetting _authoredShadow;
    internal GullFlightProfile Profile { get; }
    private long _presentedRevision = -1;
    private GullFlightCycle _presentedMotion;
    private double _presentedTime;
    private float _distantPoseTime;
    private bool _visible, _needsSync = true, _castsShadow = true, _trimActive, _usesDistantGeometry;

    internal static string NodeName(int index) => $"Gull{index:D2}";

    internal GullModel(Node3D parent, int index)
    {
        _root = Scene.Instantiate<Node3D>();
        _root.Name = NodeName(index);
        _root.Visible = false;
        parent.AddChild(_root);
        _player = _root.GetNode<AnimationPlayer>("AnimationPlayer");
        _player.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual;
        _skeleton = _player.GetNode<Skeleton3D>(_player.RootNode);
        _skeleton.ModifierCallbackModeProcess = Skeleton3D.ModifierCallbackModeProcessEnum.Manual;
        _trim = new GullPoseModifier { Active = false };
        _skeleton.AddChild(_trim);
        _mesh = _skeleton.GetNode<MeshInstance3D>("SilverGull");
        _detailedGeometry = _mesh.Mesh;
        _wingFold = GullWingFold.Install(_player, _skeleton, _mesh);
        _authoredShadow = _mesh.CastShadow;
        _distantPoseTime = DistantPoseInterval * (index % DistantPoseStagger) / DistantPoseStagger;
        var lengths = new double[Names.Length];
        foreach (var clip in Enum.GetValues<GullClip>())
            lengths[(int)clip] = _player.GetAnimation(Names[(int)clip]).Length;
        Profile = new(lengths, Marker(GullClip.Takeoff, "toe_off"), Marker(GullClip.Flap, "power_start"), Marker(GullClip.Flap, "power_end"));
    }

    private static Mesh LoadDistantGeometry()
    {
        var scene = GD.Load<PackedScene>(DistantModelPath)
            ?? throw new InvalidOperationException($"Missing gull geometry {DistantModelPath}.");
        var model = scene.Instantiate<Node3D>();
        var geometry = model.GetNode<MeshInstance3D>("Skeleton3D/SilverGull").Mesh;
        model.Free();
        return geometry ?? throw new InvalidOperationException("Missing distant gull mesh.");
    }

    private double Marker(GullClip clip, StringName name)
    {
        var animation = _player.GetAnimation(Names[(int)clip]);
        if (!animation.HasMarker(name)) throw new InvalidOperationException($"Missing {name} in gull clip {clip}.");
        return animation.GetMarkerTime(name);
    }

    internal void GripRail(float amount) => _trim.RailGrip = amount;

    internal void Hide()
    {
        if (_visible) _root.Visible = _visible = false;
        _needsSync = true;
    }

    internal void Present(GullFlightCycle motion, Transform3D placement, float bank, bool visible,
        Vector3 worldPosition, in GullView view, float realDelta, in GullTrim trim, bool shadowEligible)
    {
        if (!visible) { Hide(); return; }
        if (!_visible) _root.Visible = _visible = true;
        _needsSync |= !ReferenceEquals(_presentedMotion, motion);
        _root.Transform = placement;
        float distance = view.DistanceSquared(worldPosition);
        UpdateShadow(shadowEligible && distance <= ShadowDistanceMeters * ShadowDistanceMeters);
        bool inView = view.ContainsGull(worldPosition);
        bool trimActive = inView && distance <= ModifierDistanceMeters * ModifierDistanceMeters;
        if (_trimActive != trimActive) _trim.Active = _trimActive = trimActive;
        if (!inView) { _needsSync = true; return; }
        UpdateGeometry(view.GeometryDistanceSquared(distance));
        if (!_needsSync && realDelta == 0) return;
        if (!PoseDue(distance, realDelta)) return;
        _trim.Bank = motion.Clip is GullClip.Glide or GullClip.Flap ? bank : 0;
        _trim.Input = trim;
        if (_needsSync) SynchronizePose(motion);
        else AdvancePose(motion);
        if (trimActive) _skeleton.Advance(realDelta);
        _presentedRevision = motion.Revision;
        _presentedMotion = motion;
        _presentedTime = motion.Time;
        _needsSync = false;
    }

    private void UpdateGeometry(float distanceSquared)
    {
        float threshold = _usesDistantGeometry ? DistantGeometryExitMeters : DistantGeometryEnterMeters;
        bool distant = distanceSquared > threshold * threshold;
        if (_usesDistantGeometry == distant) return;
        _wingFold.UseMesh(distant ? DistantGeometry : _detailedGeometry);
        _usesDistantGeometry = distant;
    }

    private void UpdateShadow(bool enabled)
    {
        if (_castsShadow == enabled) return;
        _mesh.CastShadow = enabled ? _authoredShadow : GeometryInstance3D.ShadowCastingSetting.Off;
        _castsShadow = enabled;
    }

    private bool PoseDue(float distanceSquared, float dt)
    {
        if (distanceSquared <= FullPoseDistanceMeters * FullPoseDistanceMeters) return true;
        _distantPoseTime += dt;
        if (_distantPoseTime < DistantPoseInterval) return _needsSync;
        _distantPoseTime %= DistantPoseInterval;
        return true;
    }

    private void SynchronizePose(GullFlightCycle motion)
    {
        var name = Names[(int)motion.Clip];
        var clip = _player.GetAnimation(name);
        double sample = clip.LoopMode == Animation.LoopModeEnum.Linear ? motion.Time % clip.Length : Math.Min(motion.Time, clip.Length);
        _player.Stop(keepState: true);
        _player.Play(name, 0);
        _player.Seek(sample, update: true, updateOnly: true);
    }

    private void AdvancePose(GullFlightCycle motion)
    {
        if (_presentedRevision != motion.Revision)
        {
            double blend = motion.Clip is GullClip.Takeoff or GullClip.Settle ? ContactBlendSeconds : FlightBlendSeconds;
            _player.Play(Names[(int)motion.Clip], _player.IsPlaying() ? blend : 0);
            _presentedTime = 0;
        }
        _player.Advance(motion.Time - _presentedTime);
    }
}
