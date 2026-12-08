#nullable enable
using System;
using System.Buffers.Binary;
using Godot;
using Watcher.Domain.Investigation;

public partial class StationRadioOutput : Node3D
{
    internal AudioStreamPlayer3D Speech { get; private set; } = null!;
    internal AudioStreamPlayer3D Carrier { get; private set; } = null!;

    internal readonly record struct Transmission(string Id, string SpeakerKey, AudioStream Voice, VoiceTrackDefinition Track);

    internal struct SubtitleCursor
    {
        private int _index;
        private double _lastSeconds;

        internal StationRadioCaption? CaptionAt(Transmission transmission, double seconds)
        {
            var cues = transmission.Track.Cues;
            if (seconds < 0 || !double.IsFinite(seconds) || cues.IsDefaultOrEmpty) return null;
            if (seconds < _lastSeconds) _index = 0;
            _lastSeconds = seconds;
            // Shared end/start timestamps belong to the earlier cue, as in VoiceTrackDefinition.CueAt.
            while (_index < cues.Length && seconds > cues[_index].EndSeconds) _index++;
            if (_index >= cues.Length || seconds < cues[_index].StartSeconds) return null;
            return new(transmission.SpeakerKey, cues[_index].TextKey);
        }
    }

    internal void RouteThrough(StringName bus)
    {
        if (AudioServer.GetBusIndex(bus) == -1) throw new InvalidOperationException("Missing station dialogue bus.");
        Speech = GetNode<AudioStreamPlayer3D>("Speech");
        Carrier = GetNode<AudioStreamPlayer3D>("Carrier");
        Speech.Bus = Carrier.Bus = bus;
        Carrier.Stream = CreateCarrier();
    }

    internal Transmission LoadTransmission(TransmissionDefinition definition, string locale, string defaultVoiceLocale)
    {
        var track = definition.ResolveVoice(locale, defaultVoiceLocale);
        if (track.Status != VoiceAssetStatus.InUse || string.IsNullOrWhiteSpace(track.AudioPath))
            throw new InvalidOperationException($"Transmission '{definition.Id}' has no recorded voice for '{track.Locale}'.");
        var voice = ResourceLoader.Load<AudioStream>(track.AudioPath, cacheMode: ResourceLoader.CacheMode.Ignore)
            ?? throw new InvalidOperationException($"Cannot load voice '{track.AudioPath}'.");
        try
        {
            if (IsLooping(voice))
                throw new InvalidOperationException($"Transmission voice '{track.AudioPath}' must finish after one play.");
            NarrativeCatalogLoader.ValidateCueBounds(track, voice);
            return new(definition.Id, definition.SpeakerKey, voice, track);
        }
        catch
        {
            voice.Dispose();
            throw;
        }
    }

    internal Transmission ChooseVoice(string locale)
    {
        var catalog = NarrativeCatalog.Default;
        return LoadTransmission(catalog.RequireTransmission(StationRadio.DefaultTransmissionId), locale, catalog.DefaultVoiceLocale);
    }

    private static bool IsLooping(AudioStream voice) => voice switch
    {
        AudioStreamWav wav => wav.LoopMode != AudioStreamWav.LoopModeEnum.Disabled,
        AudioStreamOggVorbis ogg => ogg.Loop,
        AudioStreamMP3 mp3 => mp3.Loop,
        _ => throw new InvalidOperationException($"Voice '{voice.ResourcePath}' must be a WAV, Ogg Vorbis, or MP3 recording."),
    };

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
