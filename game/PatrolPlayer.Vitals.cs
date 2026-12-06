using Watcher.Domain.Keeper;

public partial class PatrolPlayer
{
    internal KeeperVitals Vitals { get; } = new();
    internal bool VitalityEnabled { get; set; }
    private IslandClock _vitalityClock;
    private KeeperRagdoll _defeatRagdoll;
    internal KeeperRagdoll DefeatRagdoll => _defeatRagdoll ??= new(this);

    internal void BindVitalityClock(IslandClock clock) => _vitalityClock = clock;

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

    private void AdvanceVitals(float delta)
    {
        if (!VitalityEnabled || !HasControlInput) return;
        Vitals.Tension.Advance(delta);
        float gameHours = _vitalityClock != null
            ? _vitalityClock.GameHoursFor(delta)
            : IslandClock.GameHoursForDuration(delta);
        Vitals.AdvanceRegeneration(delta, gameHours);
    }

    private void ObserveWaterEntry(Medium previous)
    {
        if (VitalityEnabled && HasControlInput && previous == Medium.Land && CurrentMedium != Medium.Land)
            Vitals.Tension.EnterWater();
    }
}
