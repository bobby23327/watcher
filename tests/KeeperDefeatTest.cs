using Godot;
using System;
using System.Threading.Tasks;
using Watcher.Domain.Keeper;

public partial class KeeperDefeatTest : WatchStartupTest
{
    private const string ClockPath = "LighthouseSite/Quarters/WatchRoom/ObservationDesk/SavePunchClock";
    private const string BreezePath = "res://world/weather/processes/sea_breeze.tres";
    private const int TimeLimitSeconds = 12;

    protected override async Task RunTest()
    {
        try
        {
            await OpenFromStartup();
            await WaitFor(() => Player.HasControlInput, "The opening did not release the keeper.");
            var opening = Game.Voyage.GlobalPlayerPosition;
            await DefeatAndRestore(KeeperVitals.FullHealth, opening);
            await CheckPunchCheckpoint();
        }
        finally { await ClosePatrol(); }
        GD.Print("Keeper defeat passed on the opening and punch checkpoints, with first-person eyelids and free-exit separation.");
        Quit();
    }

    private async Task CheckPunchCheckpoint()
    {
        Station.RequestFacility(ClockPath);
        await WaitFor(() => Station.HasNode(ClockPath), "The duty clock did not load.");
        var clock = Station.GetNode<SavePunchClock>(ClockPath);
        var eye = clock.GlobalPosition + clock.GlobalBasis.Z * .47f;
        eye.Y = clock.GetParent().GetParent<Node3D>().GlobalPosition.Y + Player.PostureHeight + .06f;
        Player.PlaceEye(eye);
        await AimAt(clock.Aim.GlobalPosition);
        await WaitFor(() => Player.InteractionFocus.Kind == PatrolInteractionKind.PunchSaveClock, "The duty clock could not be punched.");
        Require(Station.Clock.SetRateMultiplier(0d) == Error.Ok, "The fixture could not hold the saved weather stage time.");
        var weather = Station.Ocean;
        var automatic = new OffshoreWeatherResume(BreezePath, 0, 23.5d, 47210, OffshoreWeatherMode.Automatic);
        weather.RestoreFormalResume(automatic);
        Player.Vitals.ApplyDamage(30f);
        await Tap("patrol_interact");
        Require(clock.Stamping, "The duty clock did not save.");
        var position = Game.Voyage.GlobalPlayerPosition;
        Player.Vitals.TryHeal(KeeperVitals.FullHealth);
        weather.ReplayPreview(WeatherPreset.DeadCalm);
        Require(Game.Voyage.SaveNow(), "The free resume save failed.");
        await DefeatAndRestore(70f, position);
        Require(weather.ControlMode == WeatherControlMode.Automatic && weather.CaptureFormalResume() == automatic,
            "Defeat did not restore the punched weather program, placement seed and exact remaining stage time.");
        await CheckPreviewCheckpoint(clock, automatic);
    }

    private async Task CheckPreviewCheckpoint(SavePunchClock clock, OffshoreWeatherResume automatic)
    {
        var weather = Station.Ocean;
        var preset = weather.Preset;
        weather.ReplayPreview(preset);
        await AimAt(clock.Aim.GlobalPosition);
        await WaitFor(() => !clock.Stamping && Player.InteractionFocus.Kind == PatrolInteractionKind.PunchSaveClock,
            "The duty clock did not offer a second punch.");
        await Tap("patrol_interact");
        Require(clock.Stamping, "The preview checkpoint did not save.");
        var position = Game.Voyage.GlobalPlayerPosition;
        weather.RestoreFormalResume(automatic);
        Require(weather.Preset == preset && weather.ControlMode == WeatherControlMode.Automatic,
            "The fixture did not return to automatic weather with the same preset.");
        await DefeatAndRestore(70f, position);
        Require(weather.Preset == preset && weather.ControlMode == WeatherControlMode.PresetPreview,
            "Defeat kept automatic weather when the punched checkpoint used the same preset in preview mode.");
    }

    private async Task DefeatAndRestore(float health, VoyagePosition position)
    {
        var eyes = Game.GetNode<KeeperHealthOverlay>("KeeperHealthOverlay").Eyes;
        Player.Vitals.ApplyDamage(KeeperVitals.FullHealth);
        await WaitFor(() => Player.DefeatRagdoll.Active, "Zero health failed to start the ragdoll.");
        Require(!Player.HasControlInput && Player.Lens.Current, "Defeat did not preserve the first-person lens or stop input.");
        await WaitFor(() => eyes.IsClosed, "The keeper's eyes never closed.");
        await WaitFor(() => Player.HasControlInput, "The checkpoint did not hand control back.");
        Require(eyes.IsOpen && !Player.DefeatRagdoll.Active, "Control resumed with the eyes closed or the ragdoll active.");
        Require(Player.Vitals.Health == health, $"Restored {Player.Vitals.Health} health instead of {health}.");
        var restored = Game.Voyage.GlobalPlayerPosition;
        var offset = new Vector3((float)(restored.X - position.X), restored.Y - position.Y, (float)(restored.Z - position.Z));
        Require(offset.Length() < .55f, "Defeat did not return to the last checkpoint.");
    }

    private async Task WaitFor(Func<bool> ready, string failure)
    {
        ulong started = Time.GetTicksMsec();
        while (!ready())
        {
            if (Time.GetTicksMsec() - started >= TimeLimitSeconds * 1000) throw new TimeoutException(failure);
            await ToSignal(this, SignalName.PhysicsFrame);
        }
    }
}
