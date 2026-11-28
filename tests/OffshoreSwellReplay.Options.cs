using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

internal enum ReplayCamera { Lighthouse, Helm }
internal enum ReplaySea { Breeze, NoWind, Squall, DeadCalm }
internal enum ReplayMode { Capture, Timing }

internal sealed record ReplayOptions(ReplayCamera Camera, ReplaySea Sea, ReplayMode Mode,
    SwellDomainSize Domain, Vector2I Resolution, string Output, int Frames, int AdaptationSeconds)
{
    internal const int FixedFps = 60;
    private const int DefaultFrameCount = 600;
    private const int DefaultAdaptationSeconds = 180;
    private const int MinimumFrameCount = 30;
    private static readonly string[] KnownOptions =
        ["--camera", "--sea", "--mode", "--domain", "--resolution", "--output", "--frames", "--adaptation-seconds"];

    internal bool Capture => Mode == ReplayMode.Capture;
    internal WeatherPreset Preset => Sea switch
    {
        ReplaySea.Breeze or ReplaySea.NoWind => WeatherPreset.SeaBreeze,
        ReplaySea.Squall => WeatherPreset.Squall,
        ReplaySea.DeadCalm => WeatherPreset.DeadCalm,
        _ => throw new ArgumentOutOfRangeException(nameof(Sea)),
    };

    internal static ReplayOptions Parse(string[] arguments)
    {
        if (arguments.Length == 0 || arguments[0] != "offshore-swell-replay")
            throw new ArgumentException("Start the replay with -- offshore-swell-replay.");
        var options = ReadOptions(arguments[1..]);
        var camera = Required(options, "--camera") switch
        {
            "lighthouse" => ReplayCamera.Lighthouse,
            "helm" => ReplayCamera.Helm,
            _ => throw new ArgumentException("Use --camera=lighthouse or --camera=helm."),
        };
        var sea = Required(options, "--sea") switch
        {
            "breeze" => ReplaySea.Breeze,
            "no-wind" => ReplaySea.NoWind,
            "squall" => ReplaySea.Squall,
            "dead-calm" => ReplaySea.DeadCalm,
            _ => throw new ArgumentException("Use --sea=breeze, no-wind, squall or dead-calm."),
        };
        var mode = Required(options, "--mode") switch
        {
            "capture" => ReplayMode.Capture,
            "timing" => ReplayMode.Timing,
            _ => throw new ArgumentException("Use --mode=capture or --mode=timing."),
        };
        return new(camera, sea, mode, ParseDomain(Required(options, "--domain")),
            ParseResolution(Required(options, "--resolution")), ParseOutput(Required(options, "--output")),
            ReadInt(options, "--frames", DefaultFrameCount, MinimumFrameCount),
            ReadInt(options, "--adaptation-seconds", DefaultAdaptationSeconds, 0));
    }

    private static Dictionary<string, string> ReadOptions(string[] arguments)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string argument in arguments)
        {
            var pair = argument.Split('=', 2);
            if (pair.Length != 2 || !Array.Exists(KnownOptions, key => key == pair[0]) || !options.TryAdd(pair[0], pair[1]))
                throw new ArgumentException($"Unknown, malformed or repeated replay option: {argument}.");
        }
        return options;
    }

    private static string Required(Dictionary<string, string> options, string key) => options.TryGetValue(key, out var value)
        ? value : throw new ArgumentException($"Missing replay option {key}=….");

    private static SwellDomainSize ParseDomain(string value) => value switch
    {
        "384" => SwellDomainSize.Meters384,
        "512" => SwellDomainSize.Meters512,
        _ => throw new ArgumentException("Use --domain=384 or --domain=512."),
    };

    private static Vector2I ParseResolution(string value)
    {
        var parts = value.Split('x');
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int width) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int height) || width < 1 || height < 1)
            throw new ArgumentException("Use --resolution=WIDTHxHEIGHT.");
        return new(width, height);
    }

    private static string ParseOutput(string value) => Path.IsPathFullyQualified(value) ? Path.GetFullPath(value)
        : throw new ArgumentException("--output must be an absolute filesystem path.");

    private static int ReadInt(Dictionary<string, string> options, string key, int defaultValue, int minimum)
    {
        if (!options.TryGetValue(key, out string value)) return defaultValue;
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < minimum)
            throw new ArgumentException($"{key} must be an integer at least {minimum}.");
        return number;
    }

    internal void CheckEngineClock()
    {
        // OS.GetCmdlineArgs omits switches read by Godot itself.
        var engine = System.Environment.GetCommandLineArgs();
        int end = Array.IndexOf(engine, "--");
        if (end < 0) end = engine.Length;
        int fps = Array.IndexOf(engine, "--fixed-fps", 0, end);
        bool includesFps = fps >= 0 || Array.Exists(engine[..end], arg => arg.StartsWith("--fixed-fps=", StringComparison.Ordinal));
        bool fixed60 = fps >= 0 && fps + 1 < end && engine[fps + 1] == FixedFps.ToString(CultureInfo.InvariantCulture);
        if ((Capture && !fixed60) || (!Capture && includesFps))
            throw new ArgumentException("Capture requires --fixed-fps 60. Timing requires the realtime engine clock.");
    }
}
