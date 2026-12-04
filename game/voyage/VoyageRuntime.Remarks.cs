using Godot;

internal sealed partial class VoyageRuntime
{
    private const float BoundaryRemarkMeters = 120f;
    private const float BoundaryRemarkRearmMeters = 180f;
    private const float MagneticRemarkThreshold = 0.35f;
    private const float MagneticRemarkRearmThreshold = 0.16f;
    private const float MagneticRemarkHoldSeconds = 1.2f;
    private bool _boundaryRemarkEmitted;
    private bool _magneticRemarkEmitted;
    private float _magneticExposureSeconds;

    internal PlayerRemarks Remarks { get; } = new();

    private void StepPlayerRemarks(float delta, Vector3 hullPosition, Vector2 hullVelocity, bool piloting)
    {
        if (!HasPatrolInput) return;
        Remarks.Advance(delta);
        StepMagneticAnomalyRemark(delta, piloting);
        var point = _frame.ChartPoint(Xz(hullPosition));
        if (_boundaryRemarkEmitted)
        {
            _boundaryRemarkEmitted = _boundary.DistanceToClosestSide(point) <= BoundaryRemarkRearmMeters;
            return;
        }
        if (!piloting || _boat.Mooring != BoatMooring.Free ||
            !_boundary.TryPredictSideDistance(point, hullVelocity, out float distance) || distance > BoundaryRemarkMeters)
            return;
        _boundaryRemarkEmitted = true;
        if (!Remarks.TryEmit(PlayerRemarkKind.VoyageBoundary, _player.Vitals.Tension.Current)) _boundaryRemarkEmitted = false;
    }

    private void StepMagneticAnomalyRemark(float delta, bool piloting)
    {
        bool observingCompass = piloting || _player.InspectingHooks || _player.IsHoldingCompass;
        if (!observingCompass)
        {
            _magneticExposureSeconds = 0f;
            return;
        }
        Vector3 probe = piloting ? _boat.GlobalPosition : _player.Lens.GlobalPosition;
        float anomaly = _station.MagneticField.SampleAtWorld(probe).AnomalyIntensity;
        if (_magneticRemarkEmitted)
        {
            if (anomaly <= MagneticRemarkRearmThreshold)
            {
                _magneticRemarkEmitted = false;
                _magneticExposureSeconds = 0f;
            }
            return;
        }
        if (anomaly < MagneticRemarkThreshold)
        {
            _magneticExposureSeconds = 0f;
            return;
        }
        _magneticExposureSeconds += delta;
        if (_magneticExposureSeconds < MagneticRemarkHoldSeconds) return;
        _magneticRemarkEmitted = true;
        if (!Remarks.TryEmit(PlayerRemarkKind.MagneticAnomaly, _player.Vitals.Tension.Current))
            _magneticRemarkEmitted = false;
    }
}
