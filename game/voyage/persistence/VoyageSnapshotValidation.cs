#nullable enable
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using Watcher.Domain.Environment;
using Watcher.Domain.Keeper;

internal static class VoyageSnapshotValidation
{
    private const double MinutesPerDay = IslandTime.HoursPerDay * IslandClock.MinutesPerHour;
    private const double MaximumHelmRestoreDistance = 5d;
    private const double MaximumAnchorDriftMeters = 12d;
    internal const float DroppedItemChartMarginMeters = 75f;
    private const float RadiansPerDegree = MathF.PI / 180f;
    private const float MaximumSearchlightYaw = 60f * RadiansPerDegree;
    private const float MinimumSearchlightPitch = -15f * RadiansPerDegree;
    private const float MaximumSearchlightPitch = 10f * RadiansPerDegree;
    private const float MaximumBilgeLiters = 300f;
    private const float MinimumOilTemperatureC = -50f;
    private const float MaximumOilTemperatureC = 200f;
    private const int FirstRetiringItemKind = 1;
    private const int LastRetiringItemKind = 4;

    internal static void ValidateStructure(VoyageSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Player == null || snapshot.Boat == null || snapshot.Environment == null)
            throw new InvalidDataException("Voyage snapshot requires player, boat and environment data.");
        if (string.IsNullOrWhiteSpace(snapshot.LastSafeBerthId))
            throw new InvalidDataException("Voyage snapshot requires a safe berth identifier.");
        ValidatePlayer(snapshot.Player);
        ValidateBoat(snapshot.Boat);
        ValidateEnvironment(snapshot.Environment);
        if (snapshot.EvacuationElapsedSeconds is { } elapsed && !IsElapsedTime(elapsed))
            throw new InvalidDataException("The saved evacuation elapsed time is invalid.");
        if (snapshot.Environment.WeatherResume is { } formal && snapshot.Offshore?.WeatherResume is { } legacy && formal != legacy)
            throw new InvalidDataException("The saved environment and offshore weather snapshots disagree.");
        snapshot.FormalWeatherResume?.Validate();
        snapshot.Journal?.Validate();
        snapshot.Supplies?.Validate();
        if (snapshot.Offshore is { } offshore) ValidateOffshore(offshore);
        snapshot.Keeper?.Validate();
    }

    internal static void ValidateChart(VoyageSnapshot snapshot, VoyageChart chart)
    {
        var player = snapshot.Player.Position;
        var boat = snapshot.Boat.Position;
        RequireInChart(chart.Bounds, player.X, player.Z, "player position");
        RequireInChart(chart.Bounds, boat.X, boat.Z, "boat position");
        RequireBerth(chart, snapshot.LastSafeBerthId, "safe berth");
        if (!Enum.IsDefined((WeatherPreset)snapshot.Environment.WeatherPreset))
            throw new InvalidDataException($"Unknown weather preset {snapshot.Environment.WeatherPreset}.");
        snapshot.FormalWeatherResume?.RequireCompatibleProgram(WeatherDirector.IsAuthoredAutomaticProgram);
        if (snapshot.Boat.Mooring == VoyageSaveMooring.Tied)
            RequireBerth(chart, snapshot.Boat.TiedBerthId, "tied berth");
        if (snapshot.Boat.Mooring == VoyageSaveMooring.Anchored)
            RequireInChart(chart.Bounds, snapshot.Boat.AnchorX, snapshot.Boat.AnchorZ, "anchor position");
        if (snapshot.Boat.BuoyMooring is { } mooring) RequireMooringBuoy(chart, mooring);
        if (snapshot.Boat.Equipment?.TunedBeaconId is { } id && !chart.TryGetBeacon(id, out _))
            throw new InvalidDataException($"Unknown saved bearing target '{id}'.");
        if (snapshot.Player.Driving && HelmTooFar(player, boat))
            throw new InvalidDataException("The saved pilot is too far from the boat.");
        if (snapshot.Offshore is { } offshore) ValidateOffshoreChart(offshore, chart.Bounds);
        if (snapshot.Keeper is { } keeper) ValidateKeeperChart(keeper, chart.Bounds);
    }

    private static void ValidateKeeperChart(KeeperVoyageState keeper, Rect2 bounds)
    {
        var dropBounds = bounds.Grow(DroppedItemChartMarginMeters);
        foreach (var item in keeper.Items)
            if (item.Drop is { BoatRelative: false } drop)
                RequireInChart(dropBounds, drop.Position.X, drop.Position.Z, $"dropped keeper item {item.Id}");
    }

    private static void ValidateOffshore(OffshoreVoyageState offshore)
    {
        if (offshore.StormCycle < 0 || !IsElapsedTime(offshore.StormCycleStartedAt) ||
            !IsElapsedTime(offshore.StormHighSeconds) || !IsElapsedTime(offshore.StormLowSeconds))
            throw new InvalidDataException("The saved offshore storm cycle or elapsed time is invalid.");
        if (offshore.BoatCondition is < 0 or > OffshoreVoyageState.MaximumBoatCondition ||
            offshore.RepairParts is < 0 or > OffshoreVoyageState.MaximumRepairParts ||
            !float.IsFinite(offshore.PropellerFouling) || offshore.PropellerFouling is < 0 or > 1 ||
            !Enum.IsDefined(offshore.CanisterProgress))
            throw new InvalidDataException("The saved offshore boat or canister progress is invalid.");
        ValidateCollectedIds(offshore.CollectedIds);
        if (offshore.PendingCanisterId is { } id && (id is 0 or ulong.MaxValue || Array.BinarySearch(offshore.CollectedIds, id) >= 0))
            throw new InvalidDataException("The saved hoisted canister has an invalid or already collected identifier.");
        ValidateRetiringItems(offshore.RetiringItems, offshore.CollectedIds);
        if (offshore.Drift is { } drift) ValidateDrift(drift, offshore.CollectedIds);
    }

    private static void ValidateDrift(OffshoreDriftState drift, ulong[] collected)
    {
        if (!float.IsFinite(drift.WindX) || !float.IsFinite(drift.WindZ) || drift.Sources == null ||
            drift.Sources.Length > StormDriftField.Capacity)
            throw new InvalidDataException("The saved storm drift exceeds its storage limit or contains invalid wind.");
        var seen = new HashSet<ulong>();
        foreach (var source in drift.Sources)
        {
            if (source.Id is 0 or ulong.MaxValue || !seen.Add(source.Id) || Array.BinarySearch(collected, source.Id) >= 0 ||
                !IsElapsedTime(source.ReleasedAt) || !float.IsFinite(source.X) || !float.IsFinite(source.Z) ||
                !float.IsFinite(source.WindX) || !float.IsFinite(source.WindZ) || !double.IsFinite(source.TideHour) ||
                source.TideHour is < 0d or >= IslandClock.HoursPerDay)
                throw new InvalidDataException("The saved storm drift source is invalid or was already collected.");
        }
    }

    private static bool IsElapsedTime(double seconds) => double.IsFinite(seconds) && seconds >= 0;

    private static void ValidateCollectedIds(ulong[] ids)
    {
        if (ids == null || ids.Length > OffshoreVoyageState.MaximumCollectedIds)
            throw new InvalidDataException("The saved offshore collected items exceed their storage limit or are missing.");
        ulong previous = 0;
        foreach (ulong id in ids)
        {
            if (id <= previous) throw new InvalidDataException("Saved collected offshore identifiers must be positive and increasing.");
            previous = id;
        }
    }

    private static void ValidateRetiringItems(OffshoreRetiringItem[] items, ulong[] collected)
    {
        if (items == null || items.Length > OffshoreVoyageState.MaximumRetiringItems)
            throw new InvalidDataException("The saved retiring offshore items exceed their storage limit or are missing.");
        if (items.Length == 0) return;
        var seen = new HashSet<ulong>();
        foreach (var item in items)
        {
            if (item == null || item.Id == 0 || !seen.Add(item.Id) || Array.BinarySearch(collected, item.Id) >= 0 ||
                item.Kind is < FirstRetiringItemKind or > LastRetiringItemKind ||
                !double.IsFinite(item.ChartX) || !double.IsFinite(item.ChartZ) ||
                !float.IsFinite(item.Radius) || item.Radius <= 0 || !float.IsFinite(item.Yaw) || !IsElapsedTime(item.Epoch))
                throw new InvalidDataException("A saved retiring offshore item has an invalid identifier, kind, geometry or time.");
        }
    }

    private static void ValidateOffshoreChart(OffshoreVoyageState offshore, Rect2 bounds)
    {
        foreach (var item in offshore.RetiringItems)
            RequireInChart(bounds, item.ChartX, item.ChartZ, "retiring offshore item position");
        if (offshore.Drift is not { } drift) return;
        foreach (var source in drift.Sources)
            RequireInChart(bounds, source.X, source.Z, "storm drift source position");
    }

    private static void RequireMooringBuoy(VoyageChart chart, VoyageBuoyMooringState mooring)
    {
        var layout = chart.BuoyLayout;
        if (layout == null || !string.Equals(layout.Revision, mooring.LayoutRevision, StringComparison.Ordinal))
            throw new InvalidDataException($"Buoy mooring requires layout '{mooring.LayoutRevision}'.");
        foreach (var placement in layout.Placements)
            if (placement.Id == mooring.BuoyId && placement.Kind == VoyageBuoyKind.MooringDrum) return;
        throw new InvalidDataException($"Unknown mooring buoy '{mooring.BuoyId}'.");
    }

    internal static VoyageBerth RequireBerth(VoyageChart chart, string? id, string subject)
    {
        foreach (var berth in chart.Berths)
            if (berth.Id == id) return berth;
        throw new InvalidDataException($"Unknown {subject} '{id}'.");
    }

    private static void RequireInChart(Rect2 bounds, double x, double z, string subject)
    {
        if (x < bounds.Position.X || x >= bounds.End.X || z < bounds.Position.Y || z >= bounds.End.Y)
            throw new InvalidDataException($"The saved {subject} ({x}, {z}) lies outside the chart.");
    }

    private static bool HelmTooFar(VoyageSavePosition player, VoyageSavePosition boat)
    {
        double east = player.X - boat.X;
        double south = player.Z - boat.Z;
        return east * east + south * south > MaximumHelmRestoreDistance * MaximumHelmRestoreDistance;
    }

    private static void ValidatePlayer(VoyagePlayerState player)
    {
        ValidateTransform(player.Position, player.Yaw, player.Velocity);
        if (!float.IsFinite(player.Pitch) || MathF.Abs(player.Pitch) > MathF.PI / 2)
            throw new InvalidDataException("The saved player pitch is outside the vertical look range.");
        if (player.DeckFeet is { } feet && (player.Driving || !SurveyBoat.IsDeckContactOffset(feet.LocalPosition)))
            throw new InvalidDataException("The saved deck feet require an on-foot player within reach of the hull.");
        if (player.Health is { } health && (!float.IsFinite(health) || health is <= 0f or > KeeperVitals.FullHealth))
            throw new InvalidDataException("A saved player requires finite, positive health within the keeper's health range.");
        if (player.KeeperSecondsSinceDamage is { } sinceDamage && !IsElapsedTime(sinceDamage))
            throw new InvalidDataException("The saved time since keeper damage is invalid.");
    }

    private static void ValidateBoat(VoyageBoatState boat)
    {
        ValidateTransform(boat.Position, boat.Yaw, boat.Velocity);
        if (!Enum.IsDefined(boat.Mooring))
            throw new InvalidDataException("The saved boat mooring mode is unknown.");
        ValidateAnchor(boat);
        if (boat.Mooring == VoyageSaveMooring.Tied && string.IsNullOrWhiteSpace(boat.TiedBerthId))
            throw new InvalidDataException("A tied boat requires a berth identifier.");
        ValidateBuoyMooring(boat);
        if (boat.HullCondition is < 0 or > SurveyBoat.MaximumHullCondition)
            throw new InvalidDataException("The saved hull condition is outside its valid range.");
        if (boat.Propulsion is { } fault && !fault.Resolve().IsValid)
            throw new InvalidDataException("The saved propulsion stage or duration is invalid.");
        ValidateHullMotion(boat);
        if (boat.Equipment is { } equipment) ValidateEquipment(equipment);
    }

    private static void ValidateAnchor(VoyageBoatState boat)
    {
        if (!double.IsFinite(boat.AnchorX) || !double.IsFinite(boat.AnchorZ) ||
            !float.IsFinite(boat.AnchorLength) || boat.AnchorLength < 0)
            throw new InvalidDataException("The saved boat anchor geometry is invalid.");
        if (boat.Mooring != VoyageSaveMooring.Anchored) return;
        if (boat.AnchorLength == 0f)
            throw new InvalidDataException("An anchored boat requires a positive anchor line length.");
        double east = boat.Position.X - boat.AnchorX, south = boat.Position.Z - boat.AnchorZ;
        double maximumReach = boat.AnchorLength + MaximumAnchorDriftMeters;
        if (east * east + south * south > maximumReach * maximumReach)
            throw new InvalidDataException("The saved hull is too far from its anchor position.");
    }

    private static void ValidateHullMotion(VoyageBoatState boat)
    {
        if (boat.Motion is { } motion &&
            (boat.Mooring == VoyageSaveMooring.Tied || !float.IsFinite(motion.Pitch) || !float.IsFinite(motion.Roll) ||
             !float.IsFinite(motion.AngularVelocity.X) || !float.IsFinite(motion.AngularVelocity.Y) ||
             !float.IsFinite(motion.AngularVelocity.Z)))
            throw new InvalidDataException("The saved hull motion requires an afloat boat and finite angles and speeds.");
        if (boat.Motion != null) RequireUprightHullBasis(boat);
    }

    internal static Basis RequireUprightHullBasis(VoyageBoatState boat)
    {
        var basis = boat.Motion is { } motion
            ? Basis.FromEuler(new(motion.Pitch, boat.Yaw, motion.Roll))
            : new Basis(Vector3.Up, boat.Yaw);
        if (basis.Y.Y <= 0f) throw new InvalidDataException("The saved hull attitude is capsized.");
        return basis;
    }

    private static void ValidateEquipment(VoyageBoatEquipmentState equipment)
    {
        if (!Enum.IsDefined(equipment.WiperMode))
            throw new InvalidDataException("The saved boat wiper mode is unknown.");
        if (!float.IsFinite(equipment.SearchlightYawRadians) ||
            equipment.SearchlightYawRadians is < -MaximumSearchlightYaw or > MaximumSearchlightYaw ||
            !float.IsFinite(equipment.SearchlightPitchRadians) ||
            equipment.SearchlightPitchRadians is < MinimumSearchlightPitch or > MaximumSearchlightPitch)
            throw new InvalidDataException("The saved boat searchlight aim exceeds its travel limits.");
        if (!float.IsFinite(equipment.BilgeLiters) || equipment.BilgeLiters is < 0f or > MaximumBilgeLiters)
            throw new InvalidDataException("The saved boat bilge volume exceeds its capacity.");
        if (!float.IsFinite(equipment.FuelLiters) ||
            equipment.FuelLiters is < 0f or > VoyageBoatEquipmentState.FuelCapacityLiters)
            throw new InvalidDataException("The saved boat fuel volume exceeds its capacity.");
        if (!float.IsFinite(equipment.OilTemperatureC) ||
            equipment.OilTemperatureC is < MinimumOilTemperatureC or > MaximumOilTemperatureC)
            throw new InvalidDataException("The saved boat oil temperature is outside its valid range.");
    }

    private static void ValidateBuoyMooring(VoyageBoatState boat)
    {
        if (boat.Mooring != VoyageSaveMooring.TiedToBuoy)
        {
            if (boat.BuoyMooring != null) throw new InvalidDataException("Only a buoy-moored boat can have a buoy tether.");
            return;
        }
        var mooring = boat.BuoyMooring;
        if (mooring == null || string.IsNullOrWhiteSpace(mooring.LayoutRevision) || string.IsNullOrWhiteSpace(mooring.BuoyId) ||
            !float.IsFinite(mooring.RopeLength) ||
            mooring.RopeLength is < VoyageBuoyMooringState.MinimumRopeLength or > VoyageBuoyMooringState.MaximumRopeLength)
            throw new InvalidDataException("A buoy-moored boat needs a layout revision, buoy identifier and valid rope length.");
        if (boat.Motion == null || boat.TiedBerthId != null || boat.AnchorLength != 0f || boat.AnchorX != 0d || boat.AnchorZ != 0d)
            throw new InvalidDataException("A buoy-moored boat requires hull motion and an exclusive buoy tether.");
    }

    private static void ValidateEnvironment(VoyageEnvironmentState environment)
    {
        if (!double.IsFinite(environment.MinuteOfDay) || environment.MinuteOfDay < 0 ||
            environment.MinuteOfDay >= MinutesPerDay || environment.WeatherPreset < 0)
            throw new InvalidDataException("The saved environment time or weather is invalid.");
        if (!IslandClock.SupportsPlaybackSeconds(environment.PlaybackSeconds))
            throw new InvalidDataException("The saved environment clock cannot be represented by the animation shader clock.");
        if (!Ocean.SupportsVoyageWaveTime(environment.WaveSeconds))
            throw new InvalidDataException("The saved wave clock is outside the FFT time range.");
        if (environment.CloudClockSeconds is { } cloudClock && !IslandClock.SupportsPlaybackSeconds(cloudClock) ||
            environment.AuroraClockSeconds is { } auroraClock && !IsElapsedTime(auroraClock) ||
            environment.LastMajorStormEndedAt is { } stormEnd && !IsElapsedTime(stormEnd))
            throw new InvalidDataException("The saved weather animation phase or storm cooldown time is invalid.");
        if (environment.ClimateShowers is { } climate)
            ValidateClimateShowers(climate, environment.PlaybackSeconds + climate.OffsetSeconds);
        if (environment.StoryTime is { } story &&
            (!double.IsFinite(story.MinuteOfDay) || story.MinuteOfDay < 0 || story.MinuteOfDay >= MinutesPerDay ||
             !double.IsFinite(story.LunarPhase) || story.LunarPhase < 0 || story.LunarPhase >= Math.Tau))
            throw new InvalidDataException("The saved story time is invalid.");
        if (environment.CloudWall is { } wall &&
            (!float.IsFinite(wall.FromDegrees) || wall.FromDegrees is < 0 or >= 360 ||
             !float.IsFinite(wall.SpeedMetersPerSecond) || wall.SpeedMetersPerSecond <= 0 ||
             !double.IsFinite(wall.AgeSeconds) || wall.AgeSeconds < 0 ||
             !double.IsFinite(wall.FormationSeconds) || wall.FormationSeconds < 0 ||
             !double.IsFinite(wall.InitialPlaneMeters + wall.SpeedMetersPerSecond * wall.AgeSeconds)))
            throw new InvalidDataException("The saved cloud wall has invalid time, direction, position or speed.");
        environment.OceanHills?.Validate(environment.WaveSeconds);
        if (environment.MagneticOverrides is { } overrides) ValidateMagneticOverrides(overrides);
    }

    private static void ValidateClimateShowers(VoyageClimateShowerState climate, double playback)
    {
        if (!IsElapsedTime(playback) || climate.LastWindowIndex < -1 || climate.Leases == null ||
            climate.Leases.Length > Weather.MaxEventStorms)
            throw new InvalidDataException("The saved climate shower clock or lease count is invalid.");
        var windows = new HashSet<int>();
        foreach (var lease in climate.Leases)
        {
            if (lease == null || lease.WindowIndex < 0 || lease.WindowIndex > climate.LastWindowIndex ||
                !windows.Add(lease.WindowIndex) || !IsElapsedTime(lease.BirthPlaybackSeconds) ||
                !IsElapsedTime(lease.LifetimeSeconds) || lease.LifetimeSeconds == 0d ||
                !float.IsFinite((float)lease.AnchorX) || !float.IsFinite((float)lease.AnchorZ) ||
                !float.IsFinite(lease.RainCapacity) || lease.RainCapacity < 0f ||
                lease.DissipationStartedAt is { } start && (!double.IsFinite(start) || start < lease.BirthPlaybackSeconds || start > playback))
                throw new InvalidDataException("A saved climate shower lease has invalid timing, anchor or rain capacity.");
        }
    }

    private static void ValidateMagneticOverrides(MagneticStoryOverride[] overrides)
    {
        if (overrides.Length > 32)
            throw new InvalidDataException("The saved magnetic story overrides exceed their limit.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in overrides)
        {
            if (entry == null) throw new InvalidDataException("A saved magnetic story override is null.");
            try { entry.Validate(); }
            catch (ArgumentException error) { throw new InvalidDataException(error.Message, error); }
            if (!seen.Add(entry.Id))
                throw new InvalidDataException($"Duplicate saved magnetic story override '{entry.Id}'.");
        }
    }

    private static void ValidateTransform(VoyageSavePosition position, float yaw, VoyageSaveVelocity velocity)
    {
        if (!double.IsFinite(position.X) || !float.IsFinite(position.Y) || !double.IsFinite(position.Z) ||
            !float.IsFinite(yaw) || !float.IsFinite(velocity.X) || !float.IsFinite(velocity.Y) ||
            !float.IsFinite(velocity.Z))
            throw new InvalidDataException("A saved position, orientation or velocity is not finite.");
    }
}
