using Watcher.Domain.Keeper;

public partial class PatrolPlayer
{
    internal KeeperVitals Vitals { get; } = new();
    internal bool VitalityEnabled { get; set; }
    private KeeperRagdoll _defeatRagdoll;
    internal KeeperRagdoll DefeatRagdoll => _defeatRagdoll ??= new(this);

    internal void ReleaseKeeperForDefeat()
    {
        ResetLensPresentation();
        if (!Piloting) return;
        var seated = GlobalTransform;
        ClearBoatTransfer();
        LeaveHelm();
        GlobalTransform = seated;
    }

    internal void PresentRecoveredKeeper()
    {
        // The checkpoint is visible before player physics gets its first chance to report floor contact.
        if (!Piloting && CurrentMedium == Medium.Land) CurrentMovement = Movement.Standing;
        _keeper.ResetRecoveryPose();
    }

    protected override bool MeasuresSupportImpact => VitalityEnabled && HasControlInput &&
        !PresentingBoatTransfer && !Vitals.IsDown;

    protected override void OnSupportImpact(float speed) => Vitals.ApplyImpact(speed);

    private void AdvanceTension(float delta)
    {
        if (VitalityEnabled && HasControlInput) Vitals.Tension.Advance(delta);
    }

    private void ObserveWaterEntry(Medium previous)
    {
        if (VitalityEnabled && HasControlInput && previous == Medium.Land && CurrentMedium != Medium.Land)
            Vitals.Tension.EnterWater();
    }
}
