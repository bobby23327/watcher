using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperPatrolAnimationTest : WatchStartupTest
{
    private const float GripTolerance = .0001f, ButtonTravel = .0034f;
    private const float WalkingTime = 2.12f, StopTime = .80f;
    private readonly bool _capture = OS.GetCmdlineUserArgs().Contains("--capture");
    private Skeleton3D _rig;
    private HandheldItem _radio, _lantern;
    private Marker3D _radioGrip, _lanternGrip;
    private Node3D _key;
    private Camera3D _observer;
    private SoleProbe[] _feet;
    private Vector3 _keyRest;
    private float _maximumGripError, _highestBoot, _slip, _lowestLantern = float.PositiveInfinity;

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        try
        {
            await PrepareQuay();
            await WalkAndStop();
            await RaiseAndTransmit();
            GD.Print($"Formal Keeper sequence passed. Grip error {_maximumGripError * 1000:F4} mm, " +
                $"sole drift {_slip * 1000:F3} mm, peak ankle lift {_highestBoot * 1000:F1} mm, " +
                $"minimum lantern carry {_lowestLantern:F3} m, PTT 3.4 mm.");
        }
        finally { await ClosePatrol(); }
        Quit();
    }

    private async Task PrepareQuay()
    {
        Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot stage the harbour.");
        Require(Station.Clock.SetRateMultiplier(0) == Error.Ok && Station.Clock.SetHour(15.5) == Error.Ok,
            "Cannot set harbour light.");
        var berth = Game.Voyage.Chart.HomeBerth;
        Player.PlaceVoyager(berth.LandingFeet, 0, 0, Vector3.Zero);
        await Ticks(.65f);
        Require(Game.Voyage.AllowsHandInput && Player.HasCurrentFloor, "Patrol did not settle on the jetty.");
        _rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        _radio = Player.Hands.GetHeld(KeeperHand.Left);
        _lantern = Player.Hands.GetHeld(KeeperHand.Right);
        Require(_radio is MarineRadioItem && _lantern is HurricaneLanternItem, "Expected both production carry items.");
        _radioGrip = _radio.GetNode<Marker3D>("LeftGrip");
        _lanternGrip = _lantern.GetNode<Marker3D>("RightGrip");
        _key = _radio.GetNode<Node3D>("Model/LeftTransmitKey");
        _keyRest = _key.Position;
        var material = _rig.GetNode<MeshInstance3D>("Uniform").Mesh.SurfaceGetArrays(0);
        var points = material[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        _feet = [new(_rig, points, KeeperHand.Left), new(_rig, points, KeeperHand.Right)];
        if (_capture) CreateObserver();
        await Capture("idle", -36);
    }

    private async Task WalkAndStop()
    {
        float start = Player.GlobalPosition.Z;
        SendKey(Key.W, true);
        try
        {
            int count = Mathf.RoundToInt(WalkingTime * Engine.PhysicsTicksPerSecond);
            for (int i = 0; i < count; i++)
            {
                await ToSignal(this, SignalName.PhysicsFrame);
                CheckWalkFrame();
                if (i == count / 2) await Capture("walk", 58);
            }
        }
        finally { SendKey(Key.W, false); }
        Require(start - Player.GlobalPosition.Z > 4, "Player did not walk along the quay.");
        Require(_highestBoot > .04f && _lowestLantern > 1.34f, "The boots or carried lantern missed their patrol pose.");
        Require(_slip < .006f, $"The planted sole drifted {_slip * 1000:F1} mm between samples.");
        await Ticks(StopTime, CheckGrips);
        Require(Player.GetRealVelocity().Slide(Vector3.Up).Length() < .025f && Player.HasCurrentFloor,
            "Release did not settle the player on the quay.");
        await Capture("stop", 48);
    }

    private async Task RaiseAndTransmit()
    {
        float carry = RadioHeight;
        SendUse(true);
        try
        {
            await Ticks(.35f, () => Require(!_radio.IsUsing, "The radio keyed before it rose."));
            await Ticks(.83f, CheckGrips);
            Require(_radio.IsUsing && RadioHeight > carry + .045f, "The raised carry did not transmit.");
            Require(Mathf.Abs(_key.Position.DistanceTo(_keyRest) - ButtonTravel) < .0001f, "PTT did not complete its travel.");
            await Capture("transmit", -36);
        }
        finally { SendUse(false); }
        Require(!_radio.IsUsing && _key.Position.IsEqualApprox(_keyRest), "Release did not clear PTT immediately.");
        await Ticks(1.65f, CheckGrips);
        Require(Mathf.Abs(RadioHeight - carry) < .07f, "The radio did not settle back into carry after listening.");
    }

    private void CheckWalkFrame()
    {
        Require(Player.HasCurrentFloor, "Player lost the quay during the walk.");
        CheckGrips();
        bool grounded = false;
        foreach (var foot in _feet)
        {
            grounded |= foot.Sample(Player);
            _slip = Mathf.Max(_slip, foot.Drift);
            _highestBoot = Mathf.Max(_highestBoot, foot.Lift);
        }
        Require(grounded, "Both boot soles left the quay during an ordinary step.");
        _lowestLantern = Mathf.Min(_lowestLantern, Player.ToLocal(_lanternGrip.GlobalPosition).Y);
    }

    private void CheckGrips()
    {
        Require(Player.Hands.GetHeld(KeeperHand.Left) == _radio && Player.Hands.GetHeld(KeeperHand.Right) == _lantern,
            "The carry instance changed during animation.");
        _maximumGripError = Mathf.Max(_maximumGripError, Mathf.Max(GripError(_radio, _radioGrip), GripError(_lantern, _lanternGrip)));
        Require(_maximumGripError < GripTolerance, $"A grip drifted by {_maximumGripError * 1000:F3} mm.");
    }

    private float RadioHeight => Player.ToLocal(_radioGrip.GlobalPosition).Y;
    private static float GripError(HandheldItem item, Marker3D grip) => (item.Transform * grip.Transform).Origin.Length();

    private async Task Ticks(float seconds, Action sample = null)
    {
        for (int i = 0; i < Mathf.RoundToInt(seconds * Engine.PhysicsTicksPerSecond); i++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            sample?.Invoke();
        }
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Require(input.IsAction("survey_forward"), "W is not bound to patrol forward.");
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private static void SendUse(bool pressed)
    {
        using var input = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed };
        Require(input.IsAction("keeper_use_left"), "Left mouse is not bound to use the left-hand item.");
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private void CreateObserver()
    {
        Require(RenderingServer.GetRenderingDevice() != null, "Capture requires a Forward+ graphics device.");
        Root.HdrOutputRequested = false;
        _observer = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 2.22f, Near = .025f };
        Game.AddChild(_observer);
    }

    private async Task Capture(string name, float angle)
    {
        if (!_capture) return;
        var center = Player.GetGlobalTransformInterpolated().Origin + Vector3.Up * .86f;
        float yaw = Mathf.DegToRad(angle);
        _observer.LookAtFromPosition(center + new Vector3(Mathf.Sin(yaw), .12f, -Mathf.Cos(yaw)) * 3, center);
        _observer.MakeCurrent();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string directory = ProjectSettings.GlobalizePath("res://.godot/keeper-runtime-motion/quay");
        Directory.CreateDirectory(directory);
        using var image = SdrReferenceCapture.Read(Root);
        Require(image.SavePng(Path.Combine(directory, name + ".png")) == Error.Ok, $"Cannot save {name}.");
        Player.Lens.MakeCurrent();
    }

    private sealed class SoleProbe
    {
        private readonly Skeleton3D _rig;
        private readonly int _bone;
        private readonly Vector3[] _points;
        private readonly Vector3 _rest, _heel, _toe;
        private Vector3? _support;
        private Vector3 _normal;
        private Node _surface;
        internal float Drift { get; private set; }
        internal float Lift { get; private set; }

        internal SoleProbe(Skeleton3D rig, Vector3[] vertices, KeeperHand hand)
        {
            _rig = rig;
            bool left = hand == KeeperHand.Left;
            _bone = KeeperBody.RequireBone(rig, left ? "BootL" : "BootR");
            _rest = rig.GetBoneGlobalRest(_bone).Origin;
            _points = vertices.Where(p => (p.X < 0) == left && p.Y < .060f).Select(p => p - _rest).ToArray();
            float lowest = _points.Min(p => p.Y);
            var tread = _points.Where(p => p.Y <= lowest + .005f);
            _heel = tread.MaxBy(p => p.Z);
            _toe = tread.MinBy(p => p.Z);
        }

        internal bool Sample(PatrolPlayer player)
        {
            var pose = _rig.GetBoneGlobalPose(_bone);
            Lift = pose.Origin.Y - _rest.Y;
            var boot = _rig.GetGlobalTransformInterpolated() * pose;
            if (!FootContacts.TryPlant(player, boot.Origin, out var ground) ||
                _points.Min(p => (boot * p - ground.Position).Dot(ground.Normal)) > .002f)
            {
                _support = null;
                return false;
            }
            var normal = ground.Normal;
            var across = boot.Basis.X.Slide(normal).Normalized();
            var level = new Basis(across, normal, across.Cross(normal));
            float pitch = Mathf.Atan2(-boot.Basis.Z.Dot(normal), boot.Basis.Y.Dot(normal));
            var pivot = pitch >= 0 ? _heel : _toe;
            var anchor = boot.Origin - level * (pivot - new Basis(Vector3.Right, pitch) * pivot);
            if (_surface == ground.Collider && _support is { } previous && _normal.Dot(normal) > .9999f)
                Drift = Mathf.Max(Drift, (anchor - previous).Slide(normal).Length());
            (_support, _surface, _normal) = (anchor, ground.Collider, normal);
            return true;
        }
    }
}
