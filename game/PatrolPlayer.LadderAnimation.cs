public partial class PatrolPlayer
{
    internal float InterpolatedClimbPhase => _climb.InterpolatedRungPhase;
    internal float LadderFacingOffset => _climb.FacingOffset;

    internal bool TryGetLadderFoot(KeeperHand hand, out KeeperFootPose worldFoot) =>
        _climb.TryFoot(hand, out worldFoot);
}
