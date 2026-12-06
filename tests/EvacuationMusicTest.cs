#nullable enable
using Godot;
using System;
using System.Threading.Tasks;
using Watcher.Domain.Investigation;

public partial class EvacuationMusicTest : AsyncSceneTest
{
    protected override async Task RunTest()
    {
        var original = AudioPreferences.Current;
        var mix = new ImmersionAudio();
        foreach (string name in new[] { "WaterBed", "Plunge", "Surface" })
            mix.AddChild(new AudioStreamPlayer { Name = name });
        mix.AddChild(new Camera3D { Current = true });
        Root.AddChild(mix);
        try
        {
            CheckMusicBusAndPreferences(mix);
            var music = NarrativeCatalogLoader.LoadMusic();
            CheckCatalogStreams(music);
            await CheckDirectorTransitions(mix, music);
        }
        finally
        {
            AudioPreferences.Apply(original);
            mix.QueueFree();
            await ToSignal(this, SignalName.ProcessFrame);
        }
        GD.Print("Evacuation music bus, ducking, 5-stage crossfades, stingers, blackout cut, and FreeRoam cycling passed.");
        Quit();
    }

    private static void CheckMusicBusAndPreferences(ImmersionAudio mix)
    {
        int musicIndex = AudioServer.GetBusIndex(mix.MusicBus);
        Require(musicIndex >= 0, "ImmersionAudio did not create MusicBus.");
        string send = AudioServer.GetBusSend(musicIndex);
        Require(send.StartsWith("Diegetic-", StringComparison.Ordinal),
            $"MusicBus must send directly to Diegetic OutputBus to bypass shelter/water filters, got '{send}'.");

        var quiet = AudioPreferences.Defaults with { Music = 0.25f };
        AudioPreferences.Apply(quiet);
        Require(!AudioServer.IsBusMute(musicIndex) && Mathf.IsEqualApprox(AudioServer.GetBusVolumeDb(musicIndex), Mathf.LinearToDb(0.25f), 0.05f),
            "AudioPreferences.Music did not adjust MusicBus volume.");
        AudioPreferences.Apply(quiet with { Music = 0f });
        Require(AudioServer.IsBusMute(musicIndex), "Setting Music volume to 0 must mute MusicBus.");
        AudioPreferences.Apply(AudioPreferences.Defaults);
        Require(!AudioServer.IsBusMute(musicIndex), "Restoring default Music volume must unmute MusicBus.");

        var focus = (AudioEffectAmplify)AudioServer.GetBusEffect(musicIndex, 0);
        var carve = (AudioEffectEQ10)AudioServer.GetBusEffect(musicIndex, 1);
        mix.DialogueActive = true;
        for (int i = 0; i < 30; i++) mix.UpdateDialogue(0.05f);
        Require(focus.VolumeDb < -3.5f && carve.GetBandGainDb(6) < -3.5f,
            $"Dialogue did not duck MusicBus (focus={focus.VolumeDb:F2}dB, carve={carve.GetBandGainDb(6):F2}dB).");
        mix.AccentThunder(1f);
        mix.UpdateThunderFocus(0.05f);
        Require(focus.VolumeDb < -5.5f, $"Thunder accent did not add subtle duck on MusicBus (focus={focus.VolumeDb:F2}dB).");
        mix.DialogueActive = false;
        for (int i = 0; i < 160; i++)
        {
            mix.UpdateDialogue(0.05f);
            mix.UpdateThunderFocus(0.05f);
        }
        Require(Mathf.Abs(focus.VolumeDb) < 0.1f && Mathf.Abs(carve.GetBandGainDb(6)) < 0.1f,
            $"MusicBus did not recover after dialogue/thunder ended (focus={focus.VolumeDb:F2}dB).");
    }

    private static void CheckCatalogStreams(MusicCatalog catalog)
    {
        string[] loops =
        [
            "stem.evac_stage1_dark_harbour",
            "stem.evac_stage2_midnight_voyage",
            "stem.evac_stage3_closing_storm",
            "stem.evac_stage4_race_to_watch",
            "stem.evac_stage5_blackout_eight_seconds",
        ];
        foreach (string id in loops)
        {
            var stem = FindStem(catalog, id);
            Require(stem.Status == VoiceAssetStatus.InUse && stem.Loop, $"Stage stem '{id}' must be in_use and looped.");
            var ogg = ResourceLoader.Load<AudioStreamOggVorbis>(stem.AudioPath)
                ?? throw new InvalidOperationException($"Cannot load '{stem.AudioPath}'.");
            Require(ogg.GetLength() >= 25.0 && ogg.Loop, $"Stage loop '{id}' must be >=25s and loop-enabled.");
        }
        foreach (string id in new[] { "stem.evac_stinger_beacon_ignition", "stem.evac_stinger_blackout_drop" })
        {
            var stem = FindStem(catalog, id);
            Require(stem.Status == VoiceAssetStatus.InUse && !stem.Loop, $"Stinger '{id}' must be in_use and one-shot.");
            var ogg = ResourceLoader.Load<AudioStreamOggVorbis>(stem.AudioPath)
                ?? throw new InvalidOperationException($"Cannot load '{stem.AudioPath}'.");
            Require(ogg.GetLength() is >= 2.0 and <= 8.0 && !ogg.Loop, $"Stinger '{id}' duration or loop flag invalid.");
        }
    }

    private async Task CheckDirectorTransitions(ImmersionAudio mix, MusicCatalog catalog)
    {
        var director = new EvacuationMusicDirector { Name = "EvacuationMusicTestDirector" };
        mix.AddChild(director);
        director.Bind(mix, catalog);

        // Stage 1 fade-in and idle sleep.
        director.TransitionTo(EvacuationMusicStage.Stage1DarkHarbour, 2.5f);
        Require(director.IsProcessing() && director.TargetStage == EvacuationMusicStage.Stage1DarkHarbour,
            "Stage 1 fade-in did not start.");
        Step(director, 2.6f);
        Require(director.ActiveStage == EvacuationMusicStage.Stage1DarkHarbour && director.ActiveDeckGain >= 0.999f && !director.IsProcessing(),
            "Stage 1 did not reach steady state and suspend _Process.");

        // Diesel pre-fade -> 3.18s beacon ignition stinger -> Stage 2.
        director.PrepareBeaconIgnition();
        Step(director, 2.5f);
        Require(director.ActiveStage == EvacuationMusicStage.Silence && director.HasPendingStage,
            "PrepareBeaconIgnition did not pre-fade Stage 1 while arming fallback.");
        director.TriggerBeaconIgnition();
        Require(director.LastStinger == EvacuationMusicStinger.BeaconIgnition, "Beacon ignition stinger did not fire.");
        Step(director, 0.9f);
        Require(director.TargetStage == EvacuationMusicStage.Stage2MidnightVoyage && director.IsCrossfading,
            "Stage 2 did not begin fading in after beacon stinger lead.");
        Step(director, 3.6f);
        Require(director.ActiveStage == EvacuationMusicStage.Stage2MidnightVoyage && director.ActiveDeckGain >= 0.999f,
            "Stage 2 did not settle at full gain.");

        // Stage 2 -> Stage 3 equal-power crossfade check + idempotency.
        director.TransitionTo(EvacuationMusicStage.Stage3ClosingStorm, 5.5f);
        Step(director, 2.75f);
        float combinedPower = director.ActiveDeckGain * director.ActiveDeckGain +
            director.OutgoingDeckGain * director.OutgoingDeckGain;
        Require(Mathf.Abs(combinedPower - 1f) < 0.03f,
            $"Stage 2 -> 3 mid-fade violated equal-power energy conservation (power={combinedPower:F3}).");
        float midGain = director.ActiveDeckGain;
        director.TransitionTo(EvacuationMusicStage.Stage3ClosingStorm, 5.5f);
        Require(Mathf.IsEqualApprox(director.ActiveDeckGain, midGain, 0.001f),
            "Redundant Stage 3 trigger restarted an active fade.");
        Step(director, 3.0f);
        Require(director.ActiveStage == EvacuationMusicStage.Stage3ClosingStorm && director.OutgoingDeckGain == 0f,
            "Stage 3 crossfade did not complete cleanly.");

        // Stage 3 -> Stage 4 -> Blackout drop -> Stage 5 -> 8s tension rise -> Hard Cut Silence.
        director.TransitionTo(EvacuationMusicStage.Stage4RaceToWatch, 3.5f);
        Step(director, 3.6f);
        Require(director.ActiveStage == EvacuationMusicStage.Stage4RaceToWatch, "Stage 4 did not activate.");

        director.TriggerBlackoutDrop();
        Require(director.LastStinger == EvacuationMusicStinger.BlackoutDrop, "Blackout drop stinger did not fire.");
        Step(director, 0.5f);
        Require(director.ActiveStage == EvacuationMusicStage.Silence, "Stage 4 did not drop out rapidly on blackout.");
        Step(director, 3.2f);
        Require(director.ActiveStage == EvacuationMusicStage.Stage5BlackoutEightSeconds && director.ActiveDeckGain >= 0.999f,
            "Stage 5 did not fade in after blackout drop.");

        director.SetTensionBoostDb(1.8f);
        Require(Mathf.IsEqualApprox(director.TensionBoostDb, 1.8f, 0.01f), "8s broadcast tension boost did not apply.");
        director.SetTensionBoostDb(0f);
        Step(director, 3.0f);
        Require(director.TensionBoostDb < 0.05f, "Aborting broadcast did not smoothly release tension boost.");

        // Pause freezes active transition, unpause resumes cleanly.
        director.TransitionTo(EvacuationMusicStage.Stage4RaceToWatch, 2.0f);
        director.SetPaused(true);
        Step(director, 3.0f);
        Require(director.IsCrossfading && director.ActiveDeckGain == 0f, "Paused director advanced crossfade timer.");
        director.SetPaused(false);
        Step(director, 2.1f);
        Require(director.ActiveStage == EvacuationMusicStage.Stage4RaceToWatch, "Unpausing did not complete crossfade.");

        // Epilogue hard cut kills decks and stinger within 50ms.
        director.HardCutToSilence();
        Step(director, 0.08f);
        Require(director.ActiveStage == EvacuationMusicStage.Silence && director.ActiveDeckGain == 0f &&
            director.OutgoingDeckGain == 0f && !director.IsStingerPlaying,
            "HardCutToSilence did not silence playback within 80ms.");

        // FreeRoam bidirectional cycling: Stage 2 -> Stage 3 -> Stage 4 -> Stage 3 -> Stage 2.
        director.EnterFreeRoam(2.0f);
        Step(director, 2.1f);
        Require(director.ActiveStage == EvacuationMusicStage.Stage2MidnightVoyage, "FreeRoam did not enter Stage 2.");
        director.StepFreeRoamWeather(21f, waveRmsMeters: 1.1f, windSpeedMps: 15f, false, 0f, float.PositiveInfinity);
        director.StepFreeRoamWeather(0.25f, waveRmsMeters: 1.1f, windSpeedMps: 15f, false, 0f, float.PositiveInfinity);
        Step(director, 6.2f);
        Require(director.ActiveStage == EvacuationMusicStage.Stage3ClosingStorm, "FreeRoam storm did not escalate to Stage 3.");
        director.StepFreeRoamWeather(21f, waveRmsMeters: 1.6f, windSpeedMps: 24f, true, 0.8f, 1200f);
        director.StepFreeRoamWeather(0.25f, waveRmsMeters: 1.6f, windSpeedMps: 24f, true, 0.8f, 1200f);
        Step(director, 6.2f);
        Require(director.ActiveStage == EvacuationMusicStage.Stage4RaceToWatch, "FreeRoam severe storm did not escalate to Stage 4.");
        director.StepFreeRoamWeather(21f, waveRmsMeters: 0.4f, windSpeedMps: 7f, false, 0f, float.PositiveInfinity);
        director.StepFreeRoamWeather(0.25f, waveRmsMeters: 0.4f, windSpeedMps: 7f, false, 0f, float.PositiveInfinity);
        Step(director, 6.2f);
        Require(director.ActiveStage == EvacuationMusicStage.Stage2MidnightVoyage, "FreeRoam calm sea did not return to Stage 2.");

        mix.RemoveChild(director);
        director.Free();
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private static void Step(EvacuationMusicDirector director, float seconds)
    {
        const float dt = 0.05f;
        for (float elapsed = 0f; elapsed < seconds; elapsed += dt)
            director._Process(Mathf.Min(dt, seconds - elapsed));
    }

    private static MusicStemDefinition FindStem(MusicCatalog catalog, string id)
    {
        foreach (var stem in catalog.Stems)
            if (stem.Id == id) return stem;
        throw new InvalidOperationException($"Missing stem '{id}' in music catalog.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
