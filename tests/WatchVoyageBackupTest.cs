using Godot;
using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

public partial class WatchVoyageBackupTest : WatchStartupTest
{
    private const int MinutesPerHour = IslandClock.MinutesPerHour;
    private const double BackupMinute = 8 * MinutesPerHour;
    private const double PrimaryMinute = 11 * MinutesPerHour;
    private const double SaveMinute = 10 * MinutesPerHour;
    private const double HourTolerance = 0.1;
    private const string MissingBerth = "no_such_berth";
    private const string IncompatibleArchivePattern = ".incompatible-*";
    private static readonly TimeSpan PauseMenuTimeout = TimeSpan.FromSeconds(8);
    private static readonly Vector3 BlockedLandingOffset = Vector3.Right * 4f;
    private string PrimaryPath => ProjectSettings.GlobalizePath(SavePath);
    private string BackupPath => PrimaryPath + ".bak";
    private static readonly VoyageEnvironmentState BackupEnvironment =
        new(BackupMinute, (int)WeatherPreset.DeadCalm, 42d, 18f, new(6 * MinutesPerHour, 0.4d),
            new(270f, 3100d, 8f, 40352, 2d));
    private StaticBody3D _blockedBerth;

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length > 0)
        {
            await CheckClosing(ParseClosingCase(args));
            return;
        }
        try
        {
            await CheckRepeatedRecovery();
            await CheckInvalidClock("waveSeconds", 200_000_000f);
            await CheckInvalidClock("playbackSeconds", 1e100);
            await CheckBlockedLanding();
            await CheckFormationResume();
            GD.Print("F5 preserved the incompatible primary, recovered the 08:00 backup, and resumed an offshore wall during formation.");
        }
        finally
        {
            foreach (string archive in IncompatibleArchives()) File.Delete(archive);
            await ClosePatrol();
        }
        Quit();
    }

    private enum ClosingCase { PendingBerth, FuturePrimary }

    private static ClosingCase ParseClosingCase(string[] args) =>
        args switch
        {
            ["--close-pending"] => ClosingCase.PendingBerth,
            ["--close-future"] => ClosingCase.FuturePrimary,
            _ => throw new ArgumentException("Choose --close-pending or --close-future.", nameof(args)),
        };

    private async Task CheckClosing(ClosingCase scenario)
    {
        try
        {
            WriteClosingFixture(scenario);
            var primary = File.ReadAllBytes(PrimaryPath);
            var backup = File.ReadAllBytes(BackupPath);
            await OpenFromStartup();
            await AwaitPlacement();
            if (scenario == ClosingCase.PendingBerth) await StartMenuRecovery();
            await ExitWithoutSaving(scenario);
            Require(primary.AsSpan().SequenceEqual(File.ReadAllBytes(PrimaryPath)), $"Closing {scenario} replaced the primary.");
            Require(backup.AsSpan().SequenceEqual(File.ReadAllBytes(BackupPath)), $"Closing {scenario} replaced the backup.");
            GD.Print($"F5 close request preserved both {scenario} voyage files byte for byte.");
        }
        finally { File.Delete(PrimaryPath); File.Delete(BackupPath); }
        const double ExitTimeoutSeconds = 1d;
        await ToSignal(CreateTimer(ExitTimeoutSeconds), SceneTreeTimer.SignalName.Timeout);
        throw new TimeoutException($"The game ignored the {scenario} window close request.");
    }

    private async Task ExitWithoutSaving(ClosingCase scenario)
    {
        var prompt = LiquidPromptTestInput.Find(Game);
        Root.EmitSignal(Window.SignalName.CloseRequested);
        await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.VoyageExit);
        LiquidPromptTestInput.Choose(prompt, LiquidPromptSlot.Cancel);
        Require(prompt.Kind == null, $"Cancelling {scenario} did not return to the patrol.");
        Root.EmitSignal(Window.SignalName.CloseRequested);
        await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.VoyageExit);
        LiquidPromptTestInput.Choose(prompt, LiquidPromptSlot.Alternative);
    }

    private void WriteClosingFixture(ClosingCase scenario)
    {
        var chart = VoyageChart.Load();
        var storage = new VoyageStorage(SavePath, chart);
        var snapshot = HomeSnapshot(chart.HomeBerth);
        storage.Save(snapshot);
        storage.Save(snapshot with { Environment = BackupEnvironment with { MinuteOfDay = PrimaryMinute } });
        if (scenario != ClosingCase.FuturePrimary) return;
        var envelope = JsonNode.Parse(File.ReadAllText(PrimaryPath)).AsObject();
        envelope["version"] = (int)VoyageCoastRevision.WindowWatch + 1;
        File.WriteAllText(PrimaryPath, envelope.ToJsonString());
    }

    private async Task StartMenuRecovery()
    {
        LiquidPromptTestInput.Press(Root, Key.Escape);
        var recovery = Game.GetNode<Button>("%RecoverVoyage");
        await LiquidPromptTestInput.WaitFor(this, recovery.IsVisibleInTree, PauseMenuTimeout, "The pause menu did not open.");
        await ToSignal(this, SignalName.ProcessFrame);
        LiquidPromptTestInput.Click(recovery);
        var prompt = LiquidPromptTestInput.Find(Game);
        await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.ReturnToBerth);
        LiquidPromptTestInput.Choose(prompt, LiquidPromptSlot.Confirm);
        Require(Game.Voyage.IsPlacing, "The close fixture did not start menu recovery.");
    }

    private async Task CheckRepeatedRecovery()
    {
        WriteUnusablePrimary();
        byte[] originalPrimary = File.ReadAllBytes(PrimaryPath);
        byte[] originalBackup = File.ReadAllBytes(BackupPath);
        await OpenFromStartup();
        await AwaitPlacement();
        RequireBackupClock();
        Require(Station.Clock.SetHour(SaveMinute / MinutesPerHour) == Error.Ok, "Cannot set the new save time.");
        Require(Game.Voyage.SaveNow(), "The recovered patrol could not save.");
        var saved = new VoyageStorage(SavePath).Load();
        Require(saved.HasSnapshot, $"The recovered patrol did not leave a usable save. {saved.Detail}");
        Require(saved.Status == VoyageLoadStatus.Loaded && saved.Snapshot.Environment.MinuteOfDay == SaveMinute,
            $"The recovered patrol saved minute {saved.Snapshot.Environment.MinuteOfDay:R} from {saved.Source}, expected {SaveMinute}. {saved.Detail}");
        Require(originalBackup.AsSpan().SequenceEqual(File.ReadAllBytes(BackupPath)), "Saving changed the 08:00 backup.");
        var archives = IncompatibleArchives();
        Require(archives.Length == 1 && originalPrimary.AsSpan().SequenceEqual(File.ReadAllBytes(archives[0])),
            "Saving did not archive the original incompatible voyage byte for byte.");

        File.WriteAllText(PrimaryPath, "{");
        await OpenFromStartup();
        await AwaitPlacement();
        RequireBackupClock();
    }

    private string[] IncompatibleArchives() => Directory.GetFiles(Path.GetDirectoryName(PrimaryPath),
        Path.GetFileName(PrimaryPath) + IncompatibleArchivePattern);

    private void WriteUnusablePrimary()
    {
        var home = VoyageChart.Load().HomeBerth;
        new VoyageStorage(SavePath).Save(HomeSnapshot(home));
        File.Move(PrimaryPath, BackupPath);
        var envelope = JsonNode.Parse(File.ReadAllText(BackupPath)).AsObject();
        var snapshot = envelope["snapshot"].AsObject();
        snapshot["lastSafeBerthId"] = MissingBerth;
        snapshot["environment"]["minuteOfDay"] = PrimaryMinute;
        File.WriteAllText(PrimaryPath, envelope.ToJsonString());
    }

    private async Task CheckInvalidClock(string field, double seconds)
    {
        var envelope = JsonNode.Parse(File.ReadAllText(BackupPath)).AsObject();
        var environment = envelope["snapshot"]["environment"];
        environment["minuteOfDay"] = PrimaryMinute;
        environment[field] = seconds;
        File.WriteAllText(PrimaryPath, envelope.ToJsonString());
        await OpenFromStartup();
        await AwaitPlacement();
        RequireBackupClock();
        RequireSavedEnvironment();
    }

    private void RequireBackupClock()
    {
        Require(Math.Abs(Station.Clock.Hour - BackupMinute / MinutesPerHour) < HourTolerance,
            $"F5 did not restore the 08:00 backup. Island hour {Station.Clock.Hour:F3}.");
        Require(Station.Ocean.Preset == (WeatherPreset)BackupEnvironment.WeatherPreset,
            "The backup weather preset was lost.");
        Require(Station.Ocean.CloudWallStrength == 1f && Station.Ocean.CloudWallDistanceAt(Station.GlobalPosition) < -2000f,
            "Loading the backup cleared the wall or restarted its approach.");
    }

    private async Task CheckFormationResume()
    {
        var weather = Station.Ocean;
        weather.ClearCloudWall();
        weather.StartCloudWall(seed: 73);
        weather._Process(22.5);
        var saved = weather.CaptureCloudWall();
        Require(Mathf.IsEqualApprox(weather.CloudWallStrength, 0.15625f) && Game.Voyage.SaveNow(),
            "Could not save a partly formed offshore wall from the patrol.");
        await OpenFromStartup();
        await AwaitPlacement();
        var resumed = Station.Ocean.CaptureCloudWall();
        Require(resumed != null && resumed.Seed == saved.Seed && resumed.FromDegrees == saved.FromDegrees &&
            resumed.InitialPlaneMeters == saved.InitialPlaneMeters && resumed.FormationSeconds == saved.FormationSeconds &&
            resumed.AgeSeconds >= saved.AgeSeconds && resumed.AgeSeconds < saved.AgeSeconds + 1,
            "F5 lost the offshore wall's shape or its formation age.");
        Require(Station.Ocean.CloudWallStrength is >= 0.15625f and < 0.18f, "The resumed offshore wall jumped to full strength.");
    }

    private async Task CheckBlockedLanding()
    {
        var chart = VoyageChart.Load();
        var home = chart.HomeBerth;
        var snapshot = HomeSnapshot(home);
        var target = home.LandingFeet + BlockedLandingOffset;
        var player = snapshot.Player with { Position = new(target.X, target.Y, target.Z) };
        new VoyageStorage(SavePath, chart).Save(snapshot with { Player = player });
        var saved = File.ReadAllText(PrimaryPath);
        NodeAdded += AttachObstructions;
        try { await OpenFromStartup(); }
        finally { NodeAdded -= AttachObstructions; }

        const int CollisionRegistrationTicks = 4;
        for (int tick = 0; tick < CollisionRegistrationTicks; tick++) await ToSignal(this, SignalName.PhysicsFrame);
        Require(Game.Voyage.IsPlacing, "A blocked safe berth discarded the pending voyage.");
        Require(!Game.Voyage.SaveNow() && File.ReadAllText(PrimaryPath) == saved,
            "Saving before landing overwrote the pending voyage.");
        _blockedBerth.QueueFree();
        await Tap("patrol_interact");
        await AwaitPlacement();
        Require(Player.GlobalPosition.DistanceTo(home.Land) < 0.6f, "The blocked voyage missed the safe berth.");
        Require(Game.Voyage.Boat.Mooring == BoatMooring.Anchored, "The blocked voyage did not restore an anchored boat.");
        RequireBackupClock();
        RequireSavedEnvironment();
    }

    private void AttachObstructions(Node node)
    {
        if (node is Main game) game.Ready += () => BlockLandings(game);
    }

    private void BlockLandings(Main game)
    {
        var feet = game.Voyage.Chart.HomeBerth.LandingFeet;
        AddObstacle(game, feet + BlockedLandingOffset);
        _blockedBerth = AddObstacle(game, feet);
    }

    private static StaticBody3D AddObstacle(Main game, Vector3 feet)
    {
        const float height = 2f;
        var obstacle = new StaticBody3D();
        obstacle.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(1f, height, 1f) } });
        game.AddChild(obstacle);
        obstacle.GlobalPosition = feet + Vector3.Up * (height / 2);
        return obstacle;
    }

    private static VoyageSnapshot HomeSnapshot(VoyageBerth berth) =>
        new(WatchCoastMigration.OnDock(berth), VoyageOpeningPlan.AnchorAtLaunchStart(berth), berth.Id, BackupEnvironment);

    private async Task AwaitPlacement()
    {
        const int PlacementTimeoutSeconds = 3;
        for (int tick = 0; tick < PlacementTimeoutSeconds * Engine.PhysicsTicksPerSecond && Game.Voyage.IsPlacing; tick++)
            await ToSignal(this, SignalName.PhysicsFrame);
        Require(!Game.Voyage.IsPlacing, "F5 did not complete voyage placement.");
    }

    private void RequireSavedEnvironment()
    {
        const double SecondsTolerance = 0.5;
        var clock = Station.Clock;
        var waves = Station.Ocean.Sea.VoyageWaveSeconds;
        var story = BackupEnvironment.StoryTime;
        Require(Math.Abs(clock.PlaybackSeconds - BackupEnvironment.PlaybackSeconds) < SecondsTolerance,
            "Reberthing lost the saved playback time.");
        Require(Math.Abs(waves - BackupEnvironment.WaveSeconds) < SecondsTolerance,
            "Reberthing lost the saved wave clock.");
        Require(Math.Abs(clock.StoryTime.Hour - story.MinuteOfDay / MinutesPerHour) < HourTolerance
            && Math.Abs(clock.StoryTime.LunarPhase - story.LunarPhase) < 0.01,
            "Reberthing lost the saved story time or lunar phase.");
    }
}
