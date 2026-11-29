#nullable enable
using System;
using System.Buffers.Binary;
using Godot;

public partial class StationRadioOutput : Node3D
{
    [Export] private AudioStreamWav English { get; set; } = null!;
    [Export] private float EnglishCueStartSeconds { get; set; }

    internal AudioStreamPlayer3D Speech { get; private set; } = null!;
    internal AudioStreamPlayer3D Carrier { get; private set; } = null!;

    internal readonly record struct Transmission(AudioStreamWav Voice, float CueStartSeconds)
    {
        internal StationRadioCaption? CaptionAt(double seconds) =>
            seconds >= CueStartSeconds ? new("RADIO_STATION_07_RADIO_CHECK") : null;
    }

    internal void RouteThrough(StringName bus)
    {
        if (AudioServer.GetBusIndex(bus) == -1) throw new InvalidOperationException("Missing station dialogue bus.");
        Speech = GetNode<AudioStreamPlayer3D>("Speech");
        Carrier = GetNode<AudioStreamPlayer3D>("Carrier");
        Speech.Bus = Carrier.Bus = bus;
        Carrier.Stream = CreateCarrier();
        ValidateVoice(English, EnglishCueStartSeconds);
    }

    internal Transmission ChooseVoice(string locale) => locale switch
    {
        // The initial transmission has one licensed voice recording for both settings.
        "en" or "en-US" or "en_US" or "zh" or "zh-CN" or "zh_CN" => new(English, EnglishCueStartSeconds),
        _ => throw new ArgumentOutOfRangeException(nameof(locale), locale, "Unsupported Station Seven voice locale."),
    };

    private static void ValidateVoice(AudioStreamWav stream, float cueStart)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (stream.LoopMode != AudioStreamWav.LoopModeEnum.Disabled ||
            !(cueStart > 0f && cueStart < stream.GetLength()))
            throw new InvalidOperationException($"Invalid Station Seven cue timing in '{stream.ResourcePath}'.");
    }

    private static AudioStreamWav CreateCarrier()
    {
        const int sampleRate = 24000;
        var data = new byte[sampleRate * sizeof(short)];
        var random = new Random(704);
        for (int frame = 0; frame < sampleRate; frame++)
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(frame * sizeof(short)), (short)random.Next(-24000, 24001));
        return new AudioStreamWav
        {
            MixRate = sampleRate,
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            Data = data,
            LoopMode = AudioStreamWav.LoopModeEnum.Forward,
            LoopEnd = sampleRate,
        };
    }
}
