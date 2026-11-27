#nullable enable
using System;
using System.IO;
using Watcher.Domain.Environment;

internal static class VoyageSnapshotValidation
{
    private const double MinutesPerDay = IslandTime.HoursPerDay * IslandClock.MinutesPerHour;

    internal static void Validate(VoyageSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Player == null || snapshot.Boat == null || snapshot.Environment == null)
            throw new InvalidDataException("Voyage snapshot requires player, boat and environment data.");
        if (string.IsNullOrWhiteSpace(snapshot.LastSafeBerthId))
            throw new InvalidDataException("Voyage snapshot requires a safe berth identifier.");
        ValidatePlayer(snapshot.Player);
        ValidateBoat(snapshot.Boat);
        ValidateEnvironment(snapshot.Environment);
    }

    private static void ValidatePlayer(VoyagePlayerState player)
    {
        ValidateTransform(player.Position, player.Yaw, player.Velocity);
        if (!float.IsFinite(player.Pitch) || MathF.Abs(player.Pitch) > MathF.PI / 2)
            throw new InvalidDataException("The saved player pitch is outside the vertical look range.");
    }

    private static void ValidateBoat(VoyageBoatState boat)
    {
        ValidateTransform(boat.Position, boat.Yaw, boat.Velocity);
        if (!Enum.IsDefined(boat.Mooring))
            throw new InvalidDataException("The saved boat mooring mode is unknown.");
        if (!double.IsFinite(boat.AnchorX) || !double.IsFinite(boat.AnchorZ) ||
            !float.IsFinite(boat.AnchorLength) || boat.AnchorLength < 0)
            throw new InvalidDataException("The saved boat anchor geometry is invalid.");
        if (boat.Mooring == VoyageSaveMooring.Anchored && boat.AnchorLength <= 0)
            throw new InvalidDataException("An anchored boat requires a positive anchor line length.");
        if (boat.Mooring == VoyageSaveMooring.Tied && string.IsNullOrWhiteSpace(boat.TiedBerthId))
            throw new InvalidDataException("A tied boat requires a berth identifier.");
    }

    private static void ValidateEnvironment(VoyageEnvironmentState environment)
    {
        if (!double.IsFinite(environment.MinuteOfDay) || environment.MinuteOfDay < 0 ||
            environment.MinuteOfDay >= MinutesPerDay || environment.WeatherPreset < 0 ||
            !double.IsFinite(environment.PlaybackSeconds) || environment.PlaybackSeconds < 0 ||
            !float.IsFinite(environment.WaveSeconds) || environment.WaveSeconds < 0)
            throw new InvalidDataException("The saved environment time or weather is invalid.");
        if (environment.StoryTime is { } story &&
            (!double.IsFinite(story.MinuteOfDay) || story.MinuteOfDay < 0 || story.MinuteOfDay >= MinutesPerDay ||
             !double.IsFinite(story.LunarPhase) || story.LunarPhase < 0 || story.LunarPhase >= Math.Tau))
            throw new InvalidDataException("The saved story time is invalid.");
    }

    private static void ValidateTransform(VoyageSavePosition position, float yaw, VoyageSaveVelocity velocity)
    {
        if (!double.IsFinite(position.X) || !float.IsFinite(position.Y) || !double.IsFinite(position.Z) ||
            !float.IsFinite(yaw) || !float.IsFinite(velocity.X) || !float.IsFinite(velocity.Y) ||
            !float.IsFinite(velocity.Z))
            throw new InvalidDataException("A saved position, orientation or velocity is not finite.");
    }
}
