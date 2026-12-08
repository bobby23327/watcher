using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Environment;

public partial class ShoalGulls : Node3D
{
    public const string GroupName = "shoal_gulls";
    private const int MaxPerched = 10;
    private const int MaxSoaring = 6;
    private const float ActiveRangeMeters = 280f;
    private const float PerchVisibleRangeMeters = 96f;
    private const float PlayerStartleMeters = 21f;
    private const float HornStartleMeters = 92f;
    private const float ResetObserverMeters = 95f;
    private const float FlightDurationSeconds = 9.5f;
    private const float TakeoffSpeedMps = 10.5f;
    private const float ClimbSpeedMps = 2.6f;
    private const float MaxFrameSeconds = 0.1f;

    [Export(PropertyHint.Range, "0,6,1")] public int SoaringCount { get; set; } = 4;
    [Export(PropertyHint.Range, "20,200,1")] public float SoarRadius { get; set; } = 68f;
    [Export(PropertyHint.Range, "6,40,0.5")] public float SoarHeightMin { get; set; } = 13f;
    [Export(PropertyHint.Range, "10,60,0.5")] public float SoarHeightMax { get; set; } = 24f;
    [Export] public int ColonySeed { get; set; } = 101;
    [Export] public NodePath PerchesRoot { get; set; } = new("../GullPerches");

    private PerchedBird[] _perched = [];
    private SoaringBird[] _soaring = [];
    private float _clock;
    private bool _initialized, _presenting;

    private sealed class PerchedBird
    {
        public Vector3 Seat;
        public Vector3 Outward;
        public Basis Facing;
        public GullModel Model;
        public GullFlightCycle Motion;
        public float FlushedAt = float.PositiveInfinity;
        public float ReactionDelay;
        public bool Visible;
    }

    private sealed class SoaringBird
    {
        public Vector2 Center;
        public float RadiusX;
        public float RadiusZ;
        public float Height;
        public float VerticalAmp;
        public float AngularSpeed;
        public float Phase;
        public float BankScale;
        public float Direction;
        public GullModel Model;
        public GullFlightCycle Motion;
        public bool Visible;
    }

    public override void _EnterTree() => AddToGroup(GroupName);

    public override void _Ready()
    {
        if (DisplayServer.GetName() == "headless")
        {
            SetProcess(false);
            return;
        }
        BuildColony();
    }

    public override void _ExitTree()
    {
        SetProcessInternal(false);
        RemoveFromGroup(GroupName);
        _perched = [];
        _soaring = [];
        _initialized = false;
        _presenting = false;
    }

    public void StartleNearHorn(Vector3 worldSource)
    {
        if (!_initialized || !worldSource.IsFinite()) return;
        float maxSq = HornStartleMeters * HornStartleMeters;
        for (int i = 0; i < _perched.Length; i++)
        {
            var bird = _perched[i];
            if (float.IsFinite(bird.FlushedAt)) continue;
            float distSq = worldSource.DistanceSquaredTo(ToGlobal(bird.Seat));
            if (distSq > maxSq) continue;
            bird.FlushedAt = _clock + bird.ReactionDelay + Mathf.Sqrt(distSq) / 340f;
        }
    }

    public override void _Process(double delta)
    {
        if (!_initialized) return;
        var camera = GetViewport()?.GetCamera3D();
        if (camera == null) { SleepPresentation(); return; }
        float dt = FrameSeconds(delta);
        _clock += dt;
        var cameraPos = camera.GlobalPosition;
        if (!ObserverInRange(cameraPos))
        {
            HideDormantColony();
            SleepPresentation();
            return;
        }
        _presenting = true;
        var view = GullView.FromCamera(camera);
        UpdatePerched(cameraPos, in view, dt);
        UpdateSoaring(in view, dt);
    }

    public override void _Notification(int what)
    {
        if (what != NotificationInternalProcess) return;
        var camera = GetViewport()?.GetCamera3D();
        if (camera == null) return;
        if (ObserverInRange(camera.GlobalPosition))
        {
            // Godot runs the internal callback immediately before this node's regular callback.
            SetProcessInternal(false);
            SetProcess(true);
            return;
        }
        // Horn reactions and orbital motion keep their original render clock while presentation sleeps.
        _clock += FrameSeconds(GetProcessDeltaTime());
        HideDormantColony();
    }

    private static float FrameSeconds(double delta) => Mathf.Clamp((float)delta, 0f, MaxFrameSeconds);

    private bool ObserverInRange(Vector3 position) =>
        position.DistanceSquaredTo(GlobalPosition) <= ActiveRangeMeters * ActiveRangeMeters;

    private void SleepPresentation()
    {
        SetProcessInternal(true);
        SetProcess(false);
    }

    private void HideDormantColony()
    {
        if (!_presenting) return;
        HideAll();
        _presenting = false;
    }

    private void BuildColony()
    {
        using var rng = new RandomNumberGenerator { Seed = (uint)Mathf.Abs(ColonySeed) + 17u };
        _perched = BuildPerched(rng);
        _soaring = BuildSoaring(rng);
        _initialized = _perched.Length > 0 || _soaring.Length > 0;
        SetProcess(_initialized);
    }

    private PerchedBird[] BuildPerched(RandomNumberGenerator rng)
    {
        var root = GetNodeOrNull<Node3D>(PerchesRoot);
        if (root == null) return [];
        var list = new List<PerchedBird>(MaxPerched);
        foreach (var child in root.GetChildren())
        {
            if (child is not Marker3D marker || list.Count >= MaxPerched) continue;
            var outward = (-marker.Basis.Z).Slide(Vector3.Up);
            if (outward.LengthSquared() < 0.001f) outward = new Vector3(rng.RandfRange(-1f, 1f), 0f, rng.RandfRange(-1f, 1f));
            outward = outward.Normalized();
            list.Add(new PerchedBird
            {
                Seat = marker.Position + Vector3.Up * GullModel.FootHeight,
                Outward = outward,
                Facing = Basis.LookingAt(outward, Vector3.Up, true),
                ReactionDelay = rng.RandfRange(0.05f, 0.35f),
            });
        }
        return list.ToArray();
    }

    private SoaringBird[] BuildSoaring(RandomNumberGenerator rng)
    {
        int count = Mathf.Clamp(SoaringCount, 0, MaxSoaring);
        if (count == 0) return [];
        var birds = new SoaringBird[count];
        for (int i = 0; i < count; i++)
        {
            float radius = SoarRadius * rng.RandfRange(0.55f, 1.15f);
            float dir = (i & 1) == 0 ? 1f : -1f;
            birds[i] = new SoaringBird
            {
                Center = new Vector2(rng.RandfRange(-18f, 18f), rng.RandfRange(-18f, 18f)),
                RadiusX = radius,
                RadiusZ = radius * rng.RandfRange(0.68f, 1.08f),
                Height = rng.RandfRange(SoarHeightMin, SoarHeightMax),
                VerticalAmp = rng.RandfRange(1.2f, 3.4f),
                AngularSpeed = rng.RandfRange(0.11f, 0.19f),
                Phase = rng.RandfRange(0f, Mathf.Tau),
                BankScale = rng.RandfRange(0.32f, 0.52f),
                Direction = dir,
            };
        }
        return birds;
    }

    private void UpdatePerched(Vector3 cameraPos, in GullView view, float dt)
    {
        float visibleSq = PerchVisibleRangeMeters * PerchVisibleRangeMeters;
        float startleSq = PlayerStartleMeters * PlayerStartleMeters;
        float resetSq = ResetObserverMeters * ResetObserverMeters;
        for (int i = 0; i < _perched.Length; i++)
        {
            var bird = _perched[i];
            float distSq = cameraPos.DistanceSquaredTo(ToGlobal(bird.Seat));
            float age = _clock - bird.FlushedAt;
            if (age >= FlightDurationSeconds && distSq >= resetSq)
            {
                bird.FlushedAt = float.PositiveInfinity;
                age = float.NegativeInfinity;
            }
            if (distSq > visibleSq || age >= FlightDurationSeconds)
            {
                HideBird(bird);
                continue;
            }
            EnsureModel(bird, i);
            if (!float.IsFinite(bird.FlushedAt) && distSq <= startleSq)
                bird.FlushedAt = _clock + bird.ReactionDelay;
            PresentPerched(bird, _clock - bird.FlushedAt, in view, dt);
        }
    }

    private void PresentPerched(PerchedBird bird, float age, in GullView view, float dt)
    {
        float airborne = Mathf.Max(0f, age - (float)bird.Model.Profile.ToeOff);
        float launch = (float)bird.Motion.Duration(GullClip.Takeoff);
        var clip = age < 0f ? GullClip.Perch : age < launch ? GullClip.Takeoff : age < 3.5f ? GullClip.Flap : GullClip.Glide;
        bird.Motion.Advance(clip, dt);
        Vector3 position = bird.Seat
            + bird.Outward * (TakeoffSpeedMps * airborne * Mathf.SmoothStep(0f, 0.8f, airborne))
            + Vector3.Up * (ClimbSpeedMps * airborne);
        float scale = 1f - Mathf.SmoothStep(FlightDurationSeconds - 2f, FlightDurationSeconds, age);
        var pose = new Transform3D(bird.Facing.Scaled(Vector3.One * scale), position);
        bird.Visible = true;
        bird.Model.Present(bird.Motion, pose, 0f, true, ToGlobal(position), in view, dt, default, true);
    }

    private void UpdateSoaring(in GullView view, float dt)
    {
        for (int i = 0; i < _soaring.Length; i++)
        {
            var bird = _soaring[i];
            EnsureSoaringModel(bird, MaxPerched + i);
            float angle = bird.Phase + _clock * bird.AngularSpeed * bird.Direction;
            float cosA = Mathf.Cos(angle);
            float sinA = Mathf.Sin(angle);
            Vector3 localPos = new(
                bird.Center.X + cosA * bird.RadiusX,
                bird.Height + Mathf.Sin(angle * 2f + bird.Phase) * bird.VerticalAmp,
                bird.Center.Y + sinA * bird.RadiusZ);
            Vector3 tangent = new(
                -sinA * bird.RadiusX * bird.Direction,
                Mathf.Cos(angle * 2f + bird.Phase) * bird.VerticalAmp * 0.25f,
                cosA * bird.RadiusZ * bird.Direction);
            var facing = Basis.LookingAt(tangent.Normalized(), Vector3.Up, true);
            bool flap = Mathf.Sin(angle * 3f + bird.Phase * 1.7f) > 0.65f;
            bird.Motion.Advance(flap ? GullClip.Flap : GullClip.Glide, dt);
            bird.Visible = true;
            bird.Model.Present(bird.Motion, new Transform3D(facing, localPos), bird.BankScale * bird.Direction,
                true, ToGlobal(localPos), in view, dt, default, false);
        }
    }

    private void EnsureModel(PerchedBird bird, int index)
    {
        if (bird.Model != null) return;
        bird.Model = new GullModel(this, index);
        bird.Motion = new GullFlightCycle(bird.Model.Profile);
    }

    private void EnsureSoaringModel(SoaringBird bird, int index)
    {
        if (bird.Model != null) return;
        bird.Model = new GullModel(this, index);
        bird.Motion = new GullFlightCycle(bird.Model.Profile);
    }

    private void HideAll()
    {
        foreach (var bird in _perched) HideBird(bird);
        foreach (var bird in _soaring)
        {
            if (!bird.Visible || bird.Model == null) continue;
            bird.Visible = false;
            bird.Model.Hide();
        }
    }

    private static void HideBird(PerchedBird bird)
    {
        if (!bird.Visible || bird.Model == null) return;
        bird.Visible = false;
        bird.Model.Hide();
    }
}
