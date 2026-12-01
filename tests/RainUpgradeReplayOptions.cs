using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

internal enum RainUpgradeReplayMode { Visual, Gpu, Wall }
internal enum RainUpgradeReplayRoute { Squall, Thundershower, Supercell, CloudWall, WatchApproach, WatchDoor, WatchShore, Zero }

internal sealed record RainUpgradeReplayOptions(
    RainUpgradeReplayRoute Route, RainUpgradeReplayMode Mode, Vector2I Size, int Frames, int WarmupFrames,
    string Output, string Features, string Revision)
{
    private const int DefaultFrames = 240, DefaultWarmup = 120, MinimumFrames = 60;
    private static readonly Vector2I Native1080 = new(1920, 1080), Native1440 = new(2560, 1440);

    internal static RainUpgradeReplayOptions Parse()
    {
        var args = ReadOptions();
        var route = Value(args, "--route") switch
        {
            "squall" => RainUpgradeReplayRoute.Squall, "thundershower" => RainUpgradeReplayRoute.Thundershower,
            "supercell" => RainUpgradeReplayRoute.Supercell, "cloud-wall" => RainUpgradeReplayRoute.CloudWall,
            "watch-approach" => RainUpgradeReplayRoute.WatchApproach, "watch-door" => RainUpgradeReplayRoute.WatchDoor,
            "watch-shore" => RainUpgradeReplayRoute.WatchShore, "zero" => RainUpgradeReplayRoute.Zero,
            _ => throw new ArgumentException("Choose a rain route: squall, thundershower, supercell, cloud-wall, watch-approach, watch-door, watch-shore, zero.")
        };
        var mode = Value(args, "--mode") switch
        {
            "visual" => RainUpgradeReplayMode.Visual, "gpu" => RainUpgradeReplayMode.Gpu, "wall" => RainUpgradeReplayMode.Wall,
            _ => throw new ArgumentException("Choose --mode=visual|gpu|wall.")
        };
        string features = Value(args, "rain-upgrade");
        if (features is not ("off" or "sun" or "field" or "porch" or "all"))
            throw new ArgumentException("Choose rain-upgrade=off|sun|field|porch|all.");
        return new(route, mode, ReadDisplay(mode), Count(args, "--frames", DefaultFrames, MinimumFrames),
            Count(args, "--warmup", DefaultWarmup, MinimumFrames), ReadOutput(args), features,
            args.GetValueOrDefault("--revision", "unspecified"));
    }

    private static Dictionary<string, string> ReadOptions()
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string arg in OS.GetCmdlineUserArgs())
        {
            string[] pair = arg.Split('=', 2);
            if (pair.Length != 2 || pair[0] is not
                ("--route" or "--mode" or "--frames" or "--warmup" or "--output" or "--revision" or "rain-upgrade"))
                throw new ArgumentException($"Unknown rain replay argument '{arg}'.");
            if (!options.TryAdd(pair[0], pair[1])) throw new ArgumentException($"Repeated argument '{pair[0]}'.");
        }
        return options;
    }

    private static Vector2I ReadDisplay(RainUpgradeReplayMode mode)
    {
        string[] engine = System.Environment.GetCommandLineArgs().TakeWhile(x => x != "--").ToArray();
        int fixedFps = Array.IndexOf(engine, "--fixed-fps");
        bool wall = mode == RainUpgradeReplayMode.Wall;
        if (wall ? fixedFps >= 0 : fixedFps < 0 || engine.ElementAtOrDefault(fixedFps + 1) != "60")
            throw new ArgumentException(wall ? "20x wall sampling requires the true engine clock." : "Pass --fixed-fps 60 for visual or GPU replay.");
        if (engine.Contains("--gpu-profile") != (mode == RainUpgradeReplayMode.Gpu))
            throw new ArgumentException("--gpu-profile must be present exactly in GPU mode.");
        int index = Array.IndexOf(engine, "--resolution");
        string[] size = index >= 0 ? engine.ElementAtOrDefault(index + 1)?.Split('x') : null;
        if (size is not { Length: 2 } || !int.TryParse(size[0], out int width) || !int.TryParse(size[1], out int height) ||
            width <= 0 || height <= 0)
            throw new ArgumentException("Pass an explicit --resolution WIDTHxHEIGHT.");
        var result = new Vector2I(width, height);
        if (mode != RainUpgradeReplayMode.Visual && result != Native1080 && result != Native1440)
            throw new ArgumentException("GPU and wall sampling require native 1920x1080 or 2560x1440.");
        return result;
    }

    private static string ReadOutput(Dictionary<string, string> args)
    {
        string path = Value(args, "--output");
        if (path.StartsWith("res://", StringComparison.Ordinal) || path.StartsWith("user://", StringComparison.Ordinal))
            path = ProjectSettings.GlobalizePath(path);
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("--output needs an absolute directory.");
        return Path.GetFullPath(path);
    }

    private static int Count(Dictionary<string, string> args, string key, int fallback, int minimum)
    {
        if (!args.TryGetValue(key, out var value)) return fallback;
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count < minimum)
            throw new ArgumentException($"{key} needs a count of at least {minimum}.");
        return count;
    }

    private static string Value(Dictionary<string, string> args, string key) =>
        args.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value :
        throw new ArgumentException($"Missing rain replay argument '{key}'.");
}
