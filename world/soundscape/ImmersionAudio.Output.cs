using Godot;
using System;
using System.Buffers.Binary;
using Watcher.Domain.Acoustics;

public partial class ImmersionAudio
{
    private const float MasterPreGainDb = 4f;
    private const float MasterCeilingDb = -2f;
    private const float ThunderDuckSeconds = 0.12f;
    private const float ExteriorThunderDuckDb = -7f, ShelterThunderDuckDb = -3f, MusicThunderDuckDb = -2.5f;
    private const float DialogueCarveDb = -5f;
    private const float MusicDialogueDuckDb = -4.5f;
    private const float MusicDuckAttackSeconds = 0.12f, MusicDuckReleaseSeconds = 1.15f;
    private readonly AudioEffectEQ10 _carve = new();
    private readonly AudioEffectAmplify _exteriorFocus = new();
    private readonly AudioEffectAmplify _shelterFocus = new();
    private readonly AudioEffectAmplify _musicFocus = new();
    private float _thunderHold, _thunderTarget, _thunderFocus, _musicDialogueDuck;
    private const float VoiceNoteSeconds = 2.2f;
    private const float CodecLeadSeconds = 0.19f;
    private const float RadioStaticAttackSeconds = 0.18f, RadioStaticReleaseSeconds = 0.42f;
    private const float RadioStaticPeakDb = -17f, RadioSpeechDropDb = -5f;
    private const float RadioStaticCaptionThreshold = 0.3f;
    private AudioStreamPlayer3D _radio;
    private AudioStreamPlayer3D _radioStatic;
    private Node3D _radioSource;
    private AcousticCaptions _captions;
    private AcousticCue _radioCue;
    private byte _radioCuesShown;
    private bool _radioDecoded;
    private float _dialogueGain, _radioOutputLatency;
    private float _radioInterferenceTarget, _radioInterference;
    private StringName OutputBus { get; set; }
    internal StringName WorldEffectsBus { get; private set; }
    internal StringName RadioBus { get; private set; }
    internal StringName KeeperVoiceBus { get; private set; }
    internal StringName KeeperEffortBus { get; private set; }
    internal StringName MusicBus { get; private set; }
    internal bool StationReceptionActive { get; set; }
    internal bool DialogueActive { get; set; }
    internal event Action<float> ThunderAccented;

    private void CreateOutputMix()
    {
        // Parallel compression limits how far a peal can duck quiet details during release.
        var night = new AudioEffectCompressor
        {
            Threshold = -23f, Ratio = 2.6f, Mix = 0.65f, Gain = 3f, AttackUs = 1800, ReleaseMs = 210
        };
        OutputBus = AddBus("Diegetic", "Master", night);
        var limiter = new AudioEffectHardLimiter { PreGainDb = MasterPreGainDb, CeilingDb = MasterCeilingDb };
        AudioServer.AddBusEffect(AudioServer.GetBusIndex(OutputBus), limiter);
        _thunderHold = _thunderTarget = _thunderFocus = _musicDialogueDuck = 0;
        _exteriorFocus.VolumeDb = _shelterFocus.VolumeDb = _musicFocus.VolumeDb = 0;
    }

    private void CreateDialogueMix()
    {
        WorldEffectsBus = AddBus("WorldEffects", ExteriorBus);
        RadioBus = AddBus("Radio", AirBus, new AudioEffectHighPassFilter { CutoffHz = 340 });
        int radio = AudioServer.GetBusIndex(RadioBus);
        AudioServer.AddBusEffect(radio, new AudioEffectLowPassFilter { CutoffHz = 3200 });
        AudioServer.AddBusEffect(radio, new AudioEffectDistortion { Mode = AudioEffectDistortion.ModeEnum.Atan, Drive = 0.09f });
        KeeperVoiceBus = AddBus("KeeperVoice", AirBus);
        KeeperEffortBus = AddBus("KeeperEffort", LocalBus);
        // Route non-diegetic score straight to OutputBus so indoor shelter and underwater filters never muffle it.
        MusicBus = AddBus("Music", OutputBus, _musicFocus);
        AudioServer.AddBusEffect(AudioServer.GetBusIndex(MusicBus), _carve);
        AttachMusicSessionFade();
        AudioServer.AddBusEffect(AudioServer.GetBusIndex(AmbienceBus), _carve);
        AudioServer.AddBusEffect(AudioServer.GetBusIndex(ShelterAmbienceBus), _carve);
    }

    private void ApplyPreferences(AudioPreferences feel)
    {
        Adjust(OutputBus, feel.Master);
        Adjust(AmbienceBus, feel.Ambience);
        Adjust(ShelterAmbienceBus, feel.Ambience);
        Adjust(WaterBus, feel.Ambience);
        Adjust(WaterEffectsBus, feel.Effects);
        Adjust(LocalBus, feel.Effects);
        Adjust(WorldEffectsBus, feel.Effects);
        Adjust(ThunderBus, feel.Effects);
        Adjust(KeeperEffortBus, feel.Effects);
        Adjust(RadioBus, feel.Dialogue);
        Adjust(KeeperVoiceBus, feel.Dialogue);
        Adjust(MusicBus, feel.Music);
        AudioServer.SetBusEffectEnabled(AudioServer.GetBusIndex(OutputBus), 0, feel.DynamicRange == AudioDynamicRange.Night);
    }

    internal void AccentThunder(float strength)
    {
        if (strength <= 0) return;
        _thunderTarget = Mathf.Max(_thunderTarget, strength);
        _thunderHold = ThunderDuckSeconds;
        ThunderAccented?.Invoke(strength);
    }

    internal void UpdateThunderFocus(float delta)
    {
        float focus = Approach(_thunderFocus, _thunderTarget, delta, 0.018f, 1.1f);
        if (_thunderHold > 0 && (_thunderHold -= delta) <= 0) _thunderTarget = 0;
        if (focus == _thunderFocus) return;
        _thunderFocus = focus;
        _exteriorFocus.VolumeDb = ExteriorThunderDuckDb * focus;
        _shelterFocus.VolumeDb = ShelterThunderDuckDb * focus;
        _musicFocus.VolumeDb = MusicDialogueDuckDb * _musicDialogueDuck + MusicThunderDuckDb * focus;
    }

    private static void Adjust(StringName bus, float volume)
    {
        int index = AudioServer.GetBusIndex(bus);
        AudioServer.SetBusMute(index, volume <= 0);
        AudioServer.SetBusVolumeDb(index, Mathf.LinearToDb(Mathf.Max(0.0001f, volume)));
    }

    private void ReadyDialogue()
    {
        _radio ??= CreateRadioVoice("RadioSample");
        if (_radio.GetParent() == null) AddChild(_radio);
    }

    private AudioStreamPlayer3D CreateRadioVoice(string name) => new()
    {
        Name = name, Bus = RadioBus, MaxDistance = 14, UnitSize = 2, MaxPolyphony = 1,
    };

    internal void SetRadioInterference(float amount)
    {
        if (!float.IsFinite(amount) || amount is < 0f or > 1f) throw new ArgumentOutOfRangeException(nameof(amount));
        _radioInterferenceTarget = amount;
    }

    internal void AttachCaptions(AcousticCaptions captions) => _captions = captions;

    internal void CaptionKey(string key, Vector3 source, AcousticCaptionPriority priority = AcousticCaptionPriority.Environment,
        Camera3D eye = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!AudioPreferences.Current.Captions || !IsInstanceValid(_captions)) return;
        eye ??= GetViewport().GetCamera3D();
        if (eye != null) _captions.ShowCue(UiText.Label(key), eye, source, priority: priority);
    }

    internal void PlayRadioSample(Node3D source)
    {
        if (!_playback || _radio.Playing) return;
        _radioCue ??= GetParent<Soundscape>().Bank.Require("radio.sample");
        _radioSource = source;
        _radioCuesShown = 0;
        _radio.Stream = _radioCue.Select(0);
        _radio.VolumeDb = _radioCue.Level(1) + _radioInterference * RadioSpeechDropDb;
        _radio.GlobalPosition = source.GlobalPosition;
        _radioOutputLatency = (float)AudioServer.GetOutputLatency();
        Voices.Play(_radio, AcousticVoiceClass.Focus);
    }

    internal void UpdateDialogue(float delta)
    {
        bool playing = _radio.Playing;
        bool speechActive = (playing || StationReceptionActive || DialogueActive) && AudioPreferences.Current.Dialogue > 0;
        float target = speechActive ? DialogueCarveDb : 0;
        float gain = Approach(_dialogueGain, target, delta, 0.04f, 0.32f);
        if (gain != _dialogueGain)
        {
            _dialogueGain = gain;
            for (int band = 5; band <= 7; band++) _carve.SetBandGainDb(band, gain);
        }
        float musicDuck = Approach(_musicDialogueDuck, speechActive ? 1f : 0f, delta,
            MusicDuckAttackSeconds, MusicDuckReleaseSeconds);
        if (musicDuck != _musicDialogueDuck)
        {
            _musicDialogueDuck = musicDuck;
            _musicFocus.VolumeDb = MusicDialogueDuckDb * _musicDialogueDuck + MusicThunderDuckDb * _thunderFocus;
        }
        UpdateRadioInterference(delta, playing);
        if (playing) PresentRadioCue();
    }

    private void UpdateRadioInterference(float delta, bool playing)
    {
        float amount = Approach(_radioInterference, _radioInterferenceTarget, delta, RadioStaticAttackSeconds, RadioStaticReleaseSeconds);
        if (playing && amount != _radioInterference) _radio.VolumeDb = _radioCue.Level(1) + amount * RadioSpeechDropDb;
        _radioInterference = amount;

        bool sourceIsValid = IsInstanceValid(_radioSource);
        if (playing && sourceIsValid) _radio.GlobalPosition = _radioSource.GlobalPosition;
        if (sourceIsValid && amount > 0 && (playing || _radioSource is MarineRadioItem { IsUsing: true }))
            PresentRadioStatic(amount);
        else if (_radioStatic != null)
            Voices.Stop(_radioStatic);
    }

    private void PresentRadioStatic(float amount)
    {
        if (_radioStatic == null)
        {
            _radioStatic = CreateRadioVoice("RadioStatic");
            _radioStatic.Stream = CreateRadioStatic();
            AddChild(_radioStatic);
        }
        _radioStatic.GlobalPosition = _radioSource.GlobalPosition;
        _radioStatic.VolumeDb = RadioStaticPeakDb + Mathf.LinearToDb(amount);
        if (!_radioStatic.Playing) Voices.Play(_radioStatic, AcousticVoiceClass.Focus, loop: true);
    }

    private static AudioStreamWav CreateRadioStatic()
    {
        const int sampleRate = 24000, frames = sampleRate * 2;
        var pcm = new byte[frames * sizeof(short)];
        var random = new Random(815);
        for (int frame = 0; frame < frames; frame++)
        {
            float phase = Mathf.Tau * frame / sampleRate;
            float crackle = Mathf.Abs(Mathf.Sin(2f * phase) * Mathf.Cos(7f * phase));
            float envelope = 0.55f + 0.45f * crackle * crackle * crackle;
            short sample = (short)(random.Next(-28000, 28001) * envelope);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(frame * sizeof(short)), sample);
        }
        return new AudioStreamWav
        {
            Data = pcm, MixRate = sampleRate, Format = AudioStreamWav.FormatEnum.Format16Bits,
            LoopMode = AudioStreamWav.LoopModeEnum.Forward, LoopEnd = frames,
        };
    }

    private void PresentRadioCue()
    {
        float heard = (float)(_radio.GetPlaybackPosition() + AudioServer.GetTimeSinceLastMix()) - _radioOutputLatency;
        if (_radioCuesShown == 0 && heard >= 0)
        {
            _radioCuesShown = 1;
            string staticCue = _radioInterference >= RadioStaticCaptionThreshold ? "UI_CAPTION_RADIO_STATIC_RISE" : "UI_CAPTION_RADIO_STATIC";
            ShowRadioCaption(staticCue, 0.6f);
        }
        if (_radioCuesShown != 1 || heard < CodecLeadSeconds) return;
        _radioCuesShown = 2;
        ShowRadioCaption(_radioDecoded ? _radioCue.CaptionKey : "UI_CAPTION_RADIO_BROKEN", VoiceNoteSeconds);
        _radioDecoded = true;
    }

    private void ShowRadioCaption(string key, float seconds)
    {
        if (AudioPreferences.Current.Captions && IsInstanceValid(_captions))
            _captions.ShowCue(UiText.Label(key), seconds: seconds, priority: AcousticCaptionPriority.Dialogue);
    }
}
