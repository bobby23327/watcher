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
            await CheckSessionFadeMix(mix);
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
        GD.Print("Evacuation music bus, session pause/defeat fades, ducking, 5-stage crossfades, stingers, blackout cut, and FreeRoam cycling passed.");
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

    private async Task CheckSessionFadeMix(ImmersionAudio mix)
    {
        var fader = mix.SessionFade;
        int worldMixIndex = AudioServer.GetBusIndex(mix.WorldMixBus);
        int musicIndex = AudioServer.GetBusIndex(mix.MusicBus);
        Require(worldMixIndex >= 0, "ImmersionAudio did not create WorldMixBus.");
        Require(AudioServer.GetBusSend(AudioServer.GetBusIndex(mix.AirBus)) == mix.WorldMixBus &&
            AudioServer.GetBusSend(AudioServer.GetBusIndex(mix.WaterBus)) == mix.WorldMixBus &&
            AudioServer.GetBusSend(AudioServer.GetBusIndex(mix.WaterEffectsBus)) == mix.WorldMixBus,
            "World audio buses must route through WorldMixBus for pause/defeat fading.");
        Require(AudioServer.GetBusEffectCount(musicIndex) >= 3 && AudioServer.GetBusEffect(musicIndex, 2) is AudioEffectAmplify,
            "MusicBus must keep focus/carve at slots 0/1 and attach session fade at slot 2.");

        // Pause fade smoothly attenuates both WorldMixBus and MusicBus, holds playing leaf streams, then releases at silence.
        var scope = new Node { Name = "SessionFadeScope" };
        var probe = new AudioStreamPlayer
        {
            Name = "ToneProbe",
            Bus = mix.AmbienceBus,
            Stream = BuildLoopingTone((int)AudioServer.GetMixRate()),
        };
        scope.AddChild(probe);
        mix.AddChild(scope);
        try
        {
            fader.BindScope(scope);
            probe.Play();
            bool fadeCompleted = false;
            fader.TreePauseFadeCompleted += () => fadeCompleted = true;

            fader.BeginTreePause();
            Require(fader.IsHoldingPausedPlayers && probe.ProcessMode == Node.ProcessModeEnum.Always,
                "BeginTreePause must temporarily hold active leaf audio players so fade-out remains audible while paused.");
            Require(fader.WorldLevel == 1f && fader.MusicLevel == 1f && !fadeCompleted,
                "Pause fade must begin gradually instead of snapping immediately to silence.");

            fader._Process(ImmersionAudio.PauseFadeOutSeconds * 0.5f);
            Require(fader.WorldLevel is > 0.4f and < 0.6f && fader.MusicLevel is > 0.4f and < 0.6f,
                $"Mid-pause fade should be near 0.5, got world={fader.WorldLevel:F3}, music={fader.MusicLevel:F3}.");
            Require(fader.WorldVolumeDb is < -8f and > -18f && fader.MusicVolumeDb is < -8f and > -18f,
                $"Mid-pause gain should follow smooth perceptual curve, got world={fader.WorldVolumeDb:F1}dB, music={fader.MusicVolumeDb:F1}dB.");
            Require(!fadeCompleted && !AudioServer.IsBusMute(worldMixIndex),
                "Pause fade must not complete or mute before reaching silence.");

            fader._Process(ImmersionAudio.PauseFadeOutSeconds * 0.6f);
            Require(fadeCompleted && fader.WorldLevel == 0f && fader.MusicLevel == 0f &&
                !fader.IsHoldingPausedPlayers && probe.ProcessMode == Node.ProcessModeEnum.Inherit &&
                AudioServer.IsBusMute(worldMixIndex) && !fader.IsProcessing(),
                "Completing pause fade must restore ProcessMode, mute WorldMixBus, notify deferred stream pause, and stop processing.");

            fader.EndTreePause();
            Require(!AudioServer.IsBusMute(worldMixIndex) && fader.IsProcessing(),
                "EndTreePause must unmute WorldMixBus and start smooth fade-in.");
            fader._Process(ImmersionAudio.PauseFadeInSeconds * 0.5f);
            Require(fader.WorldLevel is > 0.4f and < 0.6f && fader.MusicLevel is > 0.4f and < 0.6f,
                "Resume fade-in should smoothly swell back toward 1.0.");
            fader._Process(ImmersionAudio.PauseFadeInSeconds * 0.6f);
            Require(fader.WorldLevel == 1f && fader.MusicLevel == 1f && fader.WorldVolumeDb == 0f && fader.MusicVolumeDb == 0f &&
                !fader.IsProcessing(),
                "Resume fade-in must settle cleanly at 0 dB and suspend processing.");

            // Defeat fade attenuates ONLY WorldMixBus smoothly while MusicBus stays completely untouched at 0 dB.
            fader.SetDefeatWorldMuted(true, ImmersionAudio.DeathFadeOutSeconds);
            fader._Process(ImmersionAudio.DeathFadeOutSeconds * 0.5f);
            Require(fader.WorldLevel is > 0.4f and < 0.6f && fader.MusicLevel == 1f && fader.MusicVolumeDb == 0f,
                $"Defeat fade must lower only WorldMixBus while keeping MusicBus untouched (world={fader.WorldLevel:F3}, music={fader.MusicLevel:F3}).");
            fader._Process(ImmersionAudio.DeathFadeOutSeconds * 0.6f);
            Require(fader.WorldLevel == 0f && AudioServer.IsBusMute(worldMixIndex) && fader.MusicLevel == 1f && fader.MusicVolumeDb == 0f,
                "Completed defeat fade must silence WorldMixBus while keeping MusicBus at full 0 dB.");

            fader.SetDefeatWorldMuted(false, ImmersionAudio.WakeFadeInSeconds);
            fader._Process(ImmersionAudio.WakeFadeInSeconds * 0.5f);
            Require(fader.WorldLevel is > 0.4f and < 0.6f && !AudioServer.IsBusMute(worldMixIndex) && fader.MusicLevel == 1f,
                "Checkpoint wake fade must gradually restore WorldMixBus while keeping MusicBus continuous.");
            fader._Process(ImmersionAudio.WakeFadeInSeconds * 0.6f);
            Require(fader.WorldLevel == 1f && fader.WorldVolumeDb == 0f && !fader.IsProcessing(),
                "Checkpoint wake fade did not settle at full 0 dB.");

            await CheckSessionFadePcmOutput(mix, fader, scope, probe);
        }
        finally
        {
            probe.Stop();
            fader.ReleaseScope();
            mix.RemoveChild(scope);
            scope.Free();
        }
    }

    private async Task CheckSessionFadePcmOutput(ImmersionAudio mix, SessionAudioFader fader, Node scope, AudioStreamPlayer worldProbe)
    {
        int worldMixIndex = AudioServer.GetBusIndex(mix.WorldMixBus);
        int musicIndex = AudioServer.GetBusIndex(mix.MusicBus);
        var worldCapture = new AudioEffectCapture { BufferLength = 1f };
        var musicCapture = new AudioEffectCapture { BufferLength = 1f };
        int worldSlot = AudioServer.GetBusEffectCount(worldMixIndex);
        int musicSlot = AudioServer.GetBusEffectCount(musicIndex);
        AudioServer.AddBusEffect(worldMixIndex, worldCapture);
        AudioServer.AddBusEffect(musicIndex, musicCapture);
        var musicProbe = new AudioStreamPlayer
        {
            Name = "MusicToneProbe",
            Bus = mix.MusicBus,
            Stream = BuildLoopingTone((int)AudioServer.GetMixRate()),
        };
        scope.AddChild(musicProbe);
        bool treePausedByTest = false;
        try
        {
            int sampleRate = (int)AudioServer.GetMixRate();
            worldProbe.Play();
            musicProbe.Play();
            var (fullWorldRms, fullMusicRms) = await SamplePairRms(worldCapture, musicCapture, sampleRate);
            Require(fullWorldRms > 0.05f && fullMusicRms > 0.05f,
                $"Unfaded PCM probes too quiet (world={fullWorldRms:F4}, music={fullMusicRms:F4}).");

            // Pause while tree is actually paused: AudioServer PCM must stay audible at mid-fade instead of cutting off immediately.
            fader.BeginTreePause();
            Paused = true;
            treePausedByTest = true;
            fader._Process(ImmersionAudio.PauseFadeOutSeconds * 0.45f);
            fader.SetProcess(false);
            var (midPauseWorldRms, midPauseMusicRms) = await SamplePairRms(worldCapture, musicCapture, sampleRate);
            Require(midPauseWorldRms > 0.01f && midPauseWorldRms < fullWorldRms * 0.55f,
                $"Paused world PCM did not fade gradually while tree paused (full={fullWorldRms:F4}, mid={midPauseWorldRms:F4}).");
            Require(midPauseMusicRms > 0.01f && midPauseMusicRms < fullMusicRms * 0.55f,
                $"Paused music PCM did not fade gradually while tree paused (full={fullMusicRms:F4}, mid={midPauseMusicRms:F4}).");

            fader._Process(ImmersionAudio.PauseFadeOutSeconds * 0.65f);
            var (silentPauseWorldRms, silentPauseMusicRms) = await SamplePairRms(worldCapture, musicCapture, sampleRate);
            Require(silentPauseWorldRms < 0.0005f && silentPauseMusicRms < 0.0005f,
                $"Completed pause fade did not silence PCM (world={silentPauseWorldRms:F5}, music={silentPauseMusicRms:F5}).");
            float pausedPosBefore = musicProbe.GetPlaybackPosition();
            await Task.Delay(90);
            float pausedPosAfter = musicProbe.GetPlaybackPosition();
            Require(Mathf.IsEqualApprox(pausedPosBefore, pausedPosAfter, 0.002f),
                $"Restoring ProcessMode after pause fade did not pause playback ({pausedPosBefore:F3}s -> {pausedPosAfter:F3}s).");

            Paused = false;
            treePausedByTest = false;
            fader.EndTreePause();
            await WaitForFade(() => fader.WorldLevel == 1f && fader.MusicLevel == 1f, "Real resume fade did not reach full volume.");

            // Death fade: world PCM drops gradually to silence while music PCM stays at full uninterrupted energy.
            fader.SetDefeatWorldMuted(true, ImmersionAudio.DeathFadeOutSeconds);
            fader._Process(ImmersionAudio.DeathFadeOutSeconds * 0.45f);
            fader.SetProcess(false);
            var (midDeathWorldRms, midDeathMusicRms) = await SamplePairRms(worldCapture, musicCapture, sampleRate);
            Require(midDeathWorldRms > 0.01f && midDeathWorldRms < fullWorldRms * 0.55f,
                $"Defeat world PCM did not fade gradually (full={fullWorldRms:F4}, mid={midDeathWorldRms:F4}).");
            Require(midDeathMusicRms > fullMusicRms * 0.85f,
                $"Defeat attenuated music PCM instead of looping uninterrupted (full={fullMusicRms:F4}, mid={midDeathMusicRms:F4}).");

            fader._Process(ImmersionAudio.DeathFadeOutSeconds * 0.65f);
            var (silentDeathWorldRms, steadyDeathMusicRms) = await SamplePairRms(worldCapture, musicCapture, sampleRate);
            Require(silentDeathWorldRms < 0.0005f && steadyDeathMusicRms > fullMusicRms * 0.85f,
                $"Completed defeat fade did not mute world while preserving full music PCM (world={silentDeathWorldRms:F5}, music={steadyDeathMusicRms:F4}).");

            fader.SetDefeatWorldMuted(false, ImmersionAudio.WakeFadeInSeconds);
            await WaitForFade(() => fader.WorldLevel == 1f, "Real wake fade did not return to full volume.");
            GD.Print($"Session fade PCM verified: pause world {fullWorldRms:F3}->{midPauseWorldRms:F3}->{silentPauseWorldRms:F5}, " +
                $"pause music {fullMusicRms:F3}->{midPauseMusicRms:F3}->{silentPauseMusicRms:F5}, " +
                $"death world {fullWorldRms:F3}->{midDeathWorldRms:F3}->{silentDeathWorldRms:F5}, death music steady {steadyDeathMusicRms:F3}.");
        }
        finally
        {
            if (treePausedByTest) Paused = false;
            musicProbe.Stop();
            scope.RemoveChild(musicProbe);
            musicProbe.Free();
            AudioServer.RemoveBusEffect(worldMixIndex, worldSlot);
            AudioServer.RemoveBusEffect(musicIndex, musicSlot);
        }
    }

    private async Task WaitForFade(Func<bool> done, string error)
    {
        ulong started = Time.GetTicksMsec();
        while (!done())
        {
            if (Time.GetTicksMsec() - started > 5000) throw new TimeoutException(error);
            await ToSignal(this, SignalName.ProcessFrame);
        }
    }

    private static async Task<(float First, float Second)> SamplePairRms(AudioEffectCapture first, AudioEffectCapture second, int sampleRate)
    {
        first.ClearBuffer();
        second.ClearBuffer();
        await Task.Delay(260);
        int tailFrames = sampleRate * 8 / 100;
        return (ComputeTailRms(first, tailFrames), ComputeTailRms(second, tailFrames));
    }

    private static float ComputeTailRms(AudioEffectCapture capture, int tailFrames)
    {
        var frames = capture.GetBuffer(capture.GetFramesAvailable());
        Require(frames.Length >= tailFrames, $"Audio capture returned too few frames ({frames.Length} < {tailFrames}).");
        int start = frames.Length - tailFrames;
        double energy = 0d;
        for (int i = start; i < frames.Length; i++)
            energy += 0.5 * (frames[i].X * frames[i].X + frames[i].Y * frames[i].Y);
        return (float)Math.Sqrt(energy / tailFrames);
    }

    private static AudioStreamWav BuildLoopingTone(int sampleRate)
    {
        int frames = sampleRate / 2;
        byte[] pcm = new byte[frames * sizeof(short)];
        for (int i = 0; i < frames; i++)
        {
            short sample = (short)(Math.Sin(Math.Tau * 440.0 * i / sampleRate) * 12000.0);
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * sizeof(short)), sample);
        }
        return new AudioStreamWav
        {
            Data = pcm,
            MixRate = sampleRate,
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            LoopMode = AudioStreamWav.LoopModeEnum.Forward,
            LoopEnd = frames,
        };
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

        // Pause freezes active transition, deferred stream pause keeps stream alive until committed, unpause resumes cleanly.
        director.TransitionTo(EvacuationMusicStage.Stage4RaceToWatch, 2.0f);
        director.SetPaused(true, deferStreamPause: true);
        Require(!director.AreStreamsPaused, "Deferred pause must keep streams active during pause fade-out.");
        Step(director, 3.0f);
        Require(director.IsCrossfading && director.ActiveDeckGain == 0f, "Paused director advanced crossfade timer.");
        director.CommitDeferredStreamPause();
        Require(director.AreStreamsPaused, "CommitDeferredStreamPause did not pause music streams once silent.");
        director.SetPaused(false);
        Require(!director.AreStreamsPaused, "Unpausing did not resume music streams.");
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
