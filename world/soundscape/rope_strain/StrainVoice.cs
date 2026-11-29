using Godot;
using System;
using Watcher.Domain.Acoustics;

public partial class StrainVoice : AudioStreamPlayer3D
{
    private ImmersionAudio _audio;

    internal void BindAudio(ImmersionAudio audio)
    {
        _audio = audio;
        Bus = audio.WorldEffectsBus;
    }

    internal void PauseSound(bool paused)
    {
        if (_audio == null) StreamPaused = paused;
        else _audio.Voices.Pause(this, paused);
    }
    [Export]
    public Godot.Collections.Array<AudioStream> Variations { get; set; }
    [Export(PropertyHint.Range, "0.0,0.4,0.01")]
    public float PitchSpread { get; set; } = 0.13f;
    private float _unloadedLevelDb;
    private int _lastVariation = -1;
    private RandomNumberGenerator _random = new RandomNumberGenerator();

    public override void _Ready()
    {
        _unloadedLevelDb = VolumeDb;
        if (!(Variations.Count != 0 && !Variations.Contains(null)))
            throw new InvalidOperationException("Strain voice requires audio samples.");
    }

    public void ReleaseAt(Vector3 deckPoint, float loadLevelDb, float pitch)
    {
        if (Playing)
            return;
        _lastVariation = ChooseVariation();
        Stream = Variations[_lastVariation];
        GlobalPosition = deckPoint;
        VolumeDb = _unloadedLevelDb + loadLevelDb;
        PitchScale = pitch * _random.RandfRange(1.0f - PitchSpread, 1.0f + PitchSpread);
        if (_audio == null) Play();
        else _audio.Voices.Play(this, AcousticVoiceClass.World);
    }

    private int ChooseVariation()
    {
        if (Variations.Count == 1)
            return 0;
        if (_lastVariation < 0)
            return _random.RandiRange(0, Variations.Count - 1);
        var advance = _random.RandiRange(1, Variations.Count - 1);
        return (_lastVariation + advance) % Variations.Count;
    }
}
