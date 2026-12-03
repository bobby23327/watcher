using Godot;

internal sealed partial class VoyageRuntime
{
    private const float BoundaryRemarkMeters = 120f;
    private const float BoundaryRemarkRearmMeters = 180f;
    private bool _boundaryRemarkEmitted;

    internal PlayerRemarks Remarks { get; } = new();

    private void StepPlayerRemarks(float delta, Vector3 hullPosition, Vector2 hullVelocity, bool piloting)
    {
        if (!HasPatrolInput) return;
        Remarks.Advance(delta);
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
}
