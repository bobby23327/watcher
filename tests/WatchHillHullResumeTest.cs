using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

public partial class WatchHillHullResumeTest : WatchStartupTest
{
    private readonly record struct HelmFrame(Basis Basis, Vector3 Hull, Vector3 Linear, Vector3 Angular,
        Vector3 Seat, Transform3D Camera);
    private HelmFrame? _firstPlacement;
    private VoyageStorage Storage => new(SavePath);

    protected override async Task RunTest()
    {
        WriteLegacyHelm();
        SceneChanged += ObserveFirstPlacement;
        try
        {
            await OpenFromStartup(waitForHome: false);
            var legacy = _firstPlacement ?? throw new InvalidDataException("The legacy open-water helm missed its first placement.");
            Require(legacy.Basis.Y.DistanceTo(Vector3.Up) < 0.0001f && legacy.Angular == Vector3.Zero && legacy.Linear.Y == 0,
                "A legacy voyage acquired a new tilt, spin or heave.");
            var before = await SaveOnMovingHill();
            float hullMass = Game.Voyage.Boat.Mass;
            var equipment = StageSavedEquipment();
            string path = ProjectSettings.GlobalizePath(SavePath);
            byte[] voyage = File.ReadAllBytes(path);
            await ClosePatrol();
            File.WriteAllBytes(path, voyage);
            _firstPlacement = null;
            await OpenFromStartup(waitForHome: false);
            var after = _firstPlacement ?? throw new InvalidDataException("The moving hull was unavailable on the first placement.");
            CompareFirstFrame(before, after);
            await CheckRestoredEquipment(equipment, hullMass);
            await CheckFlatSeaAndBerth();
        }
        finally { SceneChanged -= ObserveFirstPlacement; await ClosePatrol(); }
        Quit();
    }

    private VoyageBoatEquipmentState StageSavedEquipment()
    {
        var saved = Storage.Load().Snapshot;
        var equipment = new VoyageBoatEquipmentState(false, VoyageSaveWiperMode.High, true, true, .28f, -.07f,
            12.5f, 64f, 42f);
        Storage.Save(saved with { Boat = saved.Boat with { Equipment = equipment } });
        return equipment;
    }

    private async Task CheckRestoredEquipment(VoyageBoatEquipmentState expected, float hullMass)
    {
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        var boat = Game.Voyage.Boat;
        var glass = boat.GetNode<BoatWindscreen>("Deck/Windshield");
        Require(boat.Engine.Mode == BoatEngineMode.Off && boat.Telemetry.Throttle == 0f &&
            Mathf.IsZeroApprox(boat.LeverDemand), "The saved engine must be off with the controls in neutral.");
        Require(glass.Mode == WiperMode.High && glass.Defrost && boat.Panel.Powered &&
            boat.DeckDevices.Aim.IsEqualApprox(new(expected.SearchlightYawRadians, expected.SearchlightPitchRadians)),
            "The saved wiper, defrost and lamp settings must reach the installed hardware.");
        Require(Mathf.IsEqualApprox(boat.Engine.FuelLiters, expected.FuelLiters) &&
            Mathf.Abs(boat.Engine.OilTemperatureC - expected.OilTemperatureC) < .05f,
            "The saved engine readings must reach the moving hull.");
        Require(boat.Telemetry.BilgeLiters == 0f && boat.Mass == hullMass,
            "Archived bilge water must not reach the live equipment or hull mass.");
        Require(Game.Voyage.SaveNow() && Storage.Load().Snapshot?.Boat.Equipment?.BilgeLiters == expected.BilgeLiters,
            "Saving a voyage must preserve its archived bilge water.");
    }

    private void WriteLegacyHelm()
    {
        var chart = VoyageChart.Load();
        var site = new VoyageSavePosition(4320, 0, -2800);
        var player = new VoyagePlayerState(site, 1f, -0.06f, default, true);
        var boat = new VoyageBoatState(site, 1f, default, VoyageSaveMooring.Free, 0, 0, 0, null);
        Storage.Save(new(player, boat, chart.HomeBerth.Id, new(590, (int)WeatherPreset.Squall, 70, 70)));
    }

    private void ObserveFirstPlacement()
    {
        if (CurrentScene is Main game && game.Voyage != null && !game.Voyage.IsPlacing && game.Player.Piloting)
            _firstPlacement = Measure(game);
    }

    private static HelmFrame Measure(Main game)
    {
        var voyage = game.Voyage;
        var boat = voyage.Boat;
        var offset = new Vector3(voyage.Origin.X, 0, voyage.Origin.Y);
        var camera = game.Player.Lens.GlobalTransform;
        camera.Origin += offset;
        return new(boat.GlobalBasis.Orthonormalized(), boat.GlobalPosition + offset, boat.LinearVelocity,
            boat.AngularVelocity, boat.Seat.GlobalPosition + offset, camera);
    }

    private async Task<HelmFrame> SaveOnMovingHill()
    {
        var sea = Station.Ocean.Sea;
        var boat = Game.Voyage.Boat;
        var site = FindSlope(sea, boat.GlobalPosition);
        var field = sea.SampleMacroHeightAndGradient(site);
        float yaw = Mathf.Atan2(-field.Y, -field.Z) + Mathf.Pi * 0.25f;
        var position = new Vector3(site.X, sea.SampleVoyageHeight(site), site.Y);
        boat.Place(position, yaw, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0);
        for (int i = 0; i < 240; i++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            var tilt = boat.GlobalBasis.GetEuler();
            if (i < 6 || Mathf.Abs(tilt.X) < 0.015f || Mathf.Abs(tilt.Z) < 0.015f ||
                Mathf.Abs(boat.LinearVelocity.Y) < 0.08f || boat.AngularVelocity.Length() < 0.04f) continue;
            // Re-seat to capture the same neutral helm view used on a fresh voyage, without lingering spray or head shake.
            Player.TakeHelm(boat.Seat, Player.VoyageYaw, Player.VoyagePitch);
            var frame = Measure(Game);
            Require(Game.Voyage.SaveNow() && Storage.Load().Snapshot?.Boat.Motion != null,
                "The boat crossed a physical hill without saving its present motion.");
            GD.Print($"Afloat grade={Mathf.RadToDeg(Mathf.Atan(new Vector2(field.Y, field.Z).Length())):F2} deg, " +
                $"pitch={Mathf.RadToDeg(tilt.X):F2}, roll={Mathf.RadToDeg(tilt.Z):F2}, heave={frame.Linear.Y:F3} m/s, spin={frame.Angular}.");
            return frame;
        }
        throw new InvalidOperationException($"Eight-point buoyancy never crossed the checked slope at {site}, macro={field}.");
    }

    private static Vector2 FindSlope(Ocean sea, Vector3 hull)
    {
        var start = new Vector2(hull.X, hull.Z);
        float best = 0;
        var choice = start;
        for (int z = -32; z <= 32; z++)
        for (int x = -32; x <= 32; x++)
        {
            var site = start + new Vector2(x, z) * 24;
            var field = sea.SampleMacroHeightAndGradient(site);
            float grade = field.Y * field.Y + field.Z * field.Z;
            if (grade <= best) continue;
            (choice, best) = (site, grade);
        }
        Require(best > 0.0004f, "The loaded storm did not place a macro slope near the offshore route.");
        return choice;
    }

    private static void CompareFirstFrame(HelmFrame before, HelmFrame after)
    {
        float pitchRollError = before.Basis.GetRotationQuaternion().AngleTo(after.Basis.GetRotationQuaternion());
        float cameraAngleError = before.Camera.Basis.GetRotationQuaternion().AngleTo(after.Camera.Basis.GetRotationQuaternion());
        float hullError = before.Hull.DistanceTo(after.Hull), eyeError = before.Camera.Origin.DistanceTo(after.Camera.Origin);
        Require(pitchRollError < 0.001f && cameraAngleError < 0.0015f && hullError < 0.005f &&
            eyeError < 0.005f && before.Seat.DistanceTo(after.Seat) < 0.005f, "The first restored hull, seat or camera changed pose.");
        Require(before.Linear.DistanceTo(after.Linear) < 0.0001f && before.Angular.DistanceTo(after.Angular) < 0.0001f,
            "The restored hull lost its instantaneous linear or angular velocity.");
        GD.Print($"First placement hull_delta={hullError:F6} m, tilt_delta={Mathf.RadToDeg(pitchRollError):F5} deg, " +
            $"eye_delta={eyeError:F6} m, lens_delta={Mathf.RadToDeg(cameraAngleError):F5} deg.");
    }

    private async Task CheckFlatSeaAndBerth()
    {
        Station.Ocean.Sea.SetSeaState(Vector2.Down);
        Station.Ocean.Sea._Process(0);
        Require(Game.Voyage.SaveNow() && Storage.Load().Snapshot.Boat.Motion != null,
            "Open-water hull motion must also be preserved in a flat anomalous sea.");
        Game.Voyage.RequestBerthFromMenu();
        var timer = Stopwatch.StartNew();
        while (Game.Voyage.IsPlacing)
        {
            if (timer.Elapsed > TimeSpan.FromMinutes(3)) throw new TimeoutException("The default safe berth failed to stream.");
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        Require(Game.Voyage.SaveNow(), "The safe-berth placement did not permit a save.");
        var anchored = Storage.Load().Snapshot.Boat;
        var start = VoyageOpeningPlan.LaunchWaterPosition(Game.Voyage.Chart.HomeBerth);
        Require(anchored.Mooring == VoyageSaveMooring.Anchored && !Player.Piloting &&
            new Vector2((float)anchored.AnchorX, (float)anchored.AnchorZ).DistanceTo(new(start.X, start.Z)) < .01f,
            "WATCH recovery did not set the launch anchor at the opening position.");
    }
}
