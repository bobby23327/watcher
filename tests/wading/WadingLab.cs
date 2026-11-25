using Godot;
using System;
using System.Diagnostics;

public partial class WadingLab : Node3D
{
    private const int ReplaySeed = 40352, HalfTraverseTicks = 54;
    private const float BeachX = -10f, BeachStartZ = 24f, BeachEndZ = 48f, BeachSurveyStep = 0.25f;
    private const float WadingBedHeight = -0.29f, SurveyTop = 5f, SurveyBottom = -5f;
    private SurveyWalker _walker;
    private WatchStation _station;
    private Camera3D _camera;
    private PlayerWadingRipples _ripples;
    private bool _manual, _placed;
    private int _ticks;
    private bool _timing, _holdHeight;
    public double RippleCpuUs { get; private set; }
    public int Gen0Collections => GC.CollectionCount(0);
    public double ManagedPauseUs => GC.GetTotalPauseDuration().TotalMicroseconds;
    public int SolveCount => _ripples?.StepsPublished ?? 0;
    public int SourceTicks { get; private set; }
    public Vector3 ViewPosition => _camera.GlobalPosition;
    public float PlayerDepth => _walker.WaterDepth;

    public override void _EnterTree() => GD.Seed(ReplaySeed);

    public override void _Ready()
    {
        _station = GetNode<WatchStation>("Station");
        _walker = GetNode<SurveyWalker>("Walker");
        _camera = GetNode<Camera3D>("Camera");
        _walker.ConfigureWater(_station.SeaHeightAt);
        var sea = _station.GetNode<Ocean>("Weather/Sea");
        var water = sea.MaterialOverride as ShaderMaterial ?? throw new InvalidOperationException("Missing ocean material.");
        if (!water.ResourceLocalToScene) throw new InvalidOperationException("Wading needs a station-private material.");
        var arguments = OS.GetCmdlineUserArgs();
        _manual = Array.IndexOf(arguments, "--manual") >= 0;
        if (Array.IndexOf(arguments, "--swe-off") < 0)
        {
            RippleSurfaceVariant.Install(water, Array.IndexOf(arguments, "--solve-only") < 0);
            _ripples = new PlayerWadingRipples(_walker, sea, water);
        }
        ProcessPriority = 1;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_placed) PlaceAtBeach();
        var direction = _manual ? ManualDirection() : ReplayDirection();
        _walker.AdvanceMotion(direction, false, false, 0, (float)delta);
        if (_walker.WaterDepth > 0 && _walker.CurrentMedium == SurveyWalker.Medium.Land
                && _walker.GetRealVelocity().LengthSquared() > 0.05f) SourceTicks++;
        _ticks++;
    }

    private static Vector3 ManualDirection()
    {
        var input = Input.GetVector("survey_left", "survey_right", "survey_forward", "survey_back");
        return new(-input.X, 0, -input.Y);
    }

    private Vector3 ReplayDirection() =>
        (_ticks / HalfTraverseTicks) % 2 == 0 ? Vector3.Right : Vector3.Left;

    private void PlaceAtBeach()
    {
        var space = GetWorld3D().DirectSpaceState;
        using var ray = PhysicsRayQueryParameters3D.Create(Vector3.Up, Vector3.Down);
        for (float z = BeachStartZ; z <= BeachEndZ; z += BeachSurveyStep)
        {
            ray.From = new(BeachX, SurveyTop, z);
            ray.To = new(BeachX, SurveyBottom, z);
            using var hit = space.IntersectRay(ray);
            if (!hit.ContainsKey("position")) continue;
            var ground = hit["position"].AsVector3();
            if (ground.Y > WadingBedHeight) continue;
            _walker.PlaceEye(ground + Vector3.Up * (SurveyWalker.EyeHeight + 0.02f));
            var target = ground + Vector3.Right * 1.2f;
            _camera.LookAtFromPosition(target + new Vector3(0, SurveyWalker.EyeHeight + 0.3f, -2.5f), target);
            _placed = true;
            return;
        }
        throw new InvalidOperationException("No shallow beach floor on the wading replay transect.");
    }

    public override void _Process(double delta)
    {
        if (!_placed || _holdHeight) return;
        long start = _timing ? Stopwatch.GetTimestamp() : 0;
        _ripples?.Advance(delta, _station.Clock.RateMultiplier);
        if (_timing) RippleCpuUs = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
    }

    public void StartProfiling(bool holdActiveHeight)
    {
        if (holdActiveHeight && SolveCount == 0) throw new InvalidOperationException("An active ripple field is required.");
        _timing = true;
        _holdHeight = holdActiveHeight;
        if (_ripples != null) _ripples.MeasureDispatch = true;
    }

    public override void _ExitTree()
    {
        _ripples?.Dispose();
        _ripples = null;
    }
}
