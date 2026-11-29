using Godot;
using Watcher.Domain.Environment;

internal sealed class VoyageReefGull(Node3D parent, Vector3 perch, Vector3 outward)
{
    private const float ModelRange = 76f;
    private const float StartleRange = 23f;
    private const float FlightSeconds = 8f;
    private const float CruiseSpeed = 10f;
    private readonly Vector3 _seat = perch + Vector3.Up * GullModel.FootHeight;
    private readonly Basis _facing = Basis.LookingAt(outward, Vector3.Up, true);
    private GullModel _model;
    private GullFlightCycle _motion;
    private float _start = float.PositiveInfinity;
    private float _previous = float.NaN;
    private bool _visible;

    internal void Present(Camera3D camera, float seconds)
    {
        if (seconds < _previous) _start = float.PositiveInfinity;
        float delta = float.IsFinite(_previous) ? Mathf.Max(0f, seconds - _previous) : 0f;
        _previous = seconds;
        float distance = camera.GlobalPosition.DistanceSquaredTo(parent.ToGlobal(_seat));
        float age = seconds - _start;
        if (distance > ModelRange * ModelRange || age >= FlightSeconds)
        {
            if (_visible) Hide();
            return;
        }
        if (_model == null) Install();
        if (age < 0f && distance <= StartleRange * StartleRange)
        {
            _start = seconds;
            age = 0f;
        }
        Draw(camera, age, delta);
    }

    private void Install()
    {
        _model = new GullModel(parent, 0);
        _motion = new GullFlightCycle(_model.Profile);
    }

    private void Hide()
    {
        _visible = false;
        _model.Present(_motion, default, 0f, false, default, default, 0f, default, false);
    }

    private void Draw(Camera3D camera, float age, float delta)
    {
        float airborne = Mathf.Max(0f, age - (float)_model.Profile.ToeOff);
        float launch = (float)_motion.Duration(GullClip.Takeoff);
        GullClip clip = age < 0f ? GullClip.Perch : age < launch ? GullClip.Takeoff : GullClip.Flap;
        _motion.Advance(clip, age == 0f ? 0f : delta);
        Vector3 position = _seat + outward * (CruiseSpeed * airborne * Mathf.SmoothStep(0f, 0.75f, airborne))
            + Vector3.Up * (2.75f * airborne);
        float scale = 1f - Mathf.SmoothStep(6f, FlightSeconds, age);
        var pose = new Transform3D(_facing.Scaled(Vector3.One * scale), position);
        _visible = true;
        _model.Present(_motion, pose, 0f, true, parent.ToGlobal(position), GullView.FromCamera(camera), delta, default, false);
    }
}
