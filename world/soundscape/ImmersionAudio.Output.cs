using Godot;
using Watcher.Domain.Acoustics;

public partial class ImmersionAudio
{
    private const float MasterCeilingDb = -2f;
    private const float ThunderDuckSeconds = 0.12f;
    private const float ExteriorThunderDuckDb = -7f, ShelterThunderDuckDb = -3f;
    private const float DialogueCarveDb = -5f;
    private readonly AudioEffectEQ10 _carve = new();
    private readonly AudioEffectAmplify _exteriorFocus = new();
    private readonly AudioEffectAmplify _shelterFocus = new();
    private float _thunderHold, _thunderTarget, _thunderFocus;
    private const float VoiceNoteSeconds = 2.2f;
    private const float CodecLeadSeconds = 0.19f;
    private AudioStreamPlayer3D _radio;
    private Node3D _radioSource;
    private AcousticCaptions _captions;
    private AcousticCue _radioCue;
    private byte _radioCuesShown;
    private bool _radioDecoded;
    private float _dialogueGain, _radioOutputLatency;
    private StringName OutputBus { get; set; }
    internal StringName WorldEffectsBus { get; private set; }
    internal StringName RadioBus { get; private set; }
    internal bool StationReceptionActive { get; set; }

    private void CreateOutputMix()
    {
        // Parallel compression limits how far a peal can duck quiet details during release.
        var night = new AudioEffectCompressor
        {
            Threshold = -23f, Ratio = 2.6f, Mix = 0.65f, Gain = 3f, AttackUs = 1800, ReleaseMs = 210
        };
        OutputBus = AddBus("Diegetic", "Master", night);
        AudioServer.AddBusEffect(AudioServer.GetBusIndex(OutputBus), new AudioEffectHardLimiter { CeilingDb = MasterCeilingDb });
        _thunderHold = _thunderTarget = _thunderFocus = 0;
        _exteriorFocus.VolumeDb = _shelterFocus.VolumeDb = 0;
    }

    private void CreateDialogueMix()
    {
        WorldEffectsBus = AddBus("WorldEffects", ExteriorBus);
        RadioBus = AddBus("Radio", AirBus, new AudioEffectHighPassFilter { CutoffHz = 340 });
        int radio = AudioServer.GetBusIndex(RadioBus);
        AudioServer.AddBusEffect(radio, new AudioEffectLowPassFilter { CutoffHz = 3200 });
        AudioServer.AddBusEffect(radio, new AudioEffectDistortion { Mode = AudioEffectDistortion.ModeEnum.Atan, Drive = 0.09f });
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
        Adjust(RadioBus, feel.Dialogue);
        AudioServer.SetBusEffectEnabled(AudioServer.GetBusIndex(OutputBus), 0, feel.DynamicRange == AudioDynamicRange.Night);
    }

    internal void AccentThunder(float strength)
    {
        if (strength <= 0) return;
        _thunderTarget = Mathf.Max(_thunderTarget, strength);
        _thunderHold = ThunderDuckSeconds;
    }

    internal void UpdateThunderFocus(float delta)
    {
        float focus = Approach(_thunderFocus, _thunderTarget, delta, 0.018f, 1.1f);
        if (_thunderHold > 0 && (_thunderHold -= delta) <= 0) _thunderTarget = 0;
        if (focus == _thunderFocus) return;
        _thunderFocus = focus;
        _exteriorFocus.VolumeDb = ExteriorThunderDuckDb * focus;
        _shelterFocus.VolumeDb = ShelterThunderDuckDb * focus;
    }

    private static void Adjust(StringName bus, float volume)
    {
        int index = AudioServer.GetBusIndex(bus);
        AudioServer.SetBusMute(index, volume <= 0);
        AudioServer.SetBusVolumeDb(index, Mathf.LinearToDb(Mathf.Max(0.0001f, volume)));
    }

    private void ReadyDialogue()
    {
        _radio ??= new AudioStreamPlayer3D { Name = "RadioSample", MaxDistance = 14, UnitSize = 2, MaxPolyphony = 1 };
        _radio.Bus = RadioBus;
        if (_radio.GetParent() == null) AddChild(_radio);
    }

    internal void AttachCaptions(AcousticCaptions captions) => _captions = captions;

    internal void Caption(string text, Vector3 source, AcousticCaptionPriority priority = AcousticCaptionPriority.Environment)
    {
        if (string.IsNullOrEmpty(text) || !IsInstanceValid(_captions)) return;
        var eye = GetViewport().GetCamera3D();
        if (eye != null) _captions.ShowCue(text, eye, source, priority: priority);
    }

    internal void PlayRadioSample(Node3D source)
    {
        if (!_playback || _radio.Playing) return;
        _radioCue ??= GetParent<Soundscape>().Bank.Require("radio.sample");
        _radioSource = source;
        _radioCuesShown = 0;
        _radio.Stream = _radioCue.Select(0);
        _radio.VolumeDb = _radioCue.Level(1);
        _radio.GlobalPosition = source.GlobalPosition;
        _radioOutputLatency = (float)AudioServer.GetOutputLatency();
        Voices.Play(_radio, AcousticVoiceClass.Focus);
    }

    private void UpdateDialogue(float delta)
    {
        bool playing = _radio.Playing;
        float target = (playing || StationReceptionActive) && AudioPreferences.Current.Dialogue > 0 ? DialogueCarveDb : 0;
        float gain = Approach(_dialogueGain, target, delta, 0.04f, 0.32f);
        if (gain != _dialogueGain)
        {
            _dialogueGain = gain;
            for (int band = 5; band <= 7; band++) _carve.SetBandGainDb(band, gain);
        }
        if (!playing) return;
        if (IsInstanceValid(_radioSource)) _radio.GlobalPosition = _radioSource.GlobalPosition;
        PresentRadioCue();
    }

    private void PresentRadioCue()
    {
        float heard = (float)(_radio.GetPlaybackPosition() + AudioServer.GetTimeSinceLastMix()) - _radioOutputLatency;
        if (_radioCuesShown == 0 && heard >= 0)
        {
            _radioCuesShown = 1;
            _captions?.ShowCue("［无线电杂音］", seconds: 0.6f, priority: AcousticCaptionPriority.Dialogue);
        }
        if (_radioCuesShown != 1 || heard < CodecLeadSeconds) return;
        _radioCuesShown = 2;
        _captions?.ShowCue(_radioDecoded ? _radioCue.Caption : "［断续的无线电试音］",
            seconds: VoiceNoteSeconds, priority: AcousticCaptionPriority.Dialogue);
        _radioDecoded = true;
    }
}
