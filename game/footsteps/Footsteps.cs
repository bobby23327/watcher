using Godot;
using System;
using Watcher.Domain.Acoustics;

public partial class Footsteps : Node
{
    private const float SplashDepth = 0.075f;
    private const float GainVariationDb = 1.25f, PitchVariation = 0.06f;
    [Export] public SurveyWalker Source { get; set; }
    [Export] public AcousticBank Bank { get; set; }
    private AcousticCue _stone, _wood, _sand, _shallows;
    private AudioStreamPlayer[] _feet;
    private SurveyWalker _walker;
    private ImmersionAudio _audio;

    internal void BindAudio(ImmersionAudio audio)
    {
        _audio = audio;
        foreach (var foot in _feet) foot.Bus = audio.LocalBus;
    }

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Bank);
        _stone = Bank.Require("foot.stone");
        _wood = Bank.Require("foot.wood");
        _sand = Bank.Require("foot.sand");
        _shallows = Bank.Require("foot.shallows");
        foreach (var cue in new[] { _stone, _wood, _sand, _shallows })
            if (cue.Clips.Length < 2) throw new InvalidOperationException($"Audio cue '{cue.Id}' needs both feet.");
        _feet = [GetNode<AudioStreamPlayer>("Left"), GetNode<AudioStreamPlayer>("Right")];
        _walker = Source;
        if (_walker != null) _walker.StrideTaken += Play;
    }

    private void Play(AudibleStride step)
    {
        int foot = step.Stride.Left ? 0 : 1;
        var cue = step.WaterDepth >= SplashDepth ? _shallows : step.Ground switch
        {
            SurfaceAcoustics.Wood => _wood,
            SurfaceAcoustics.Sand => _sand,
            SurfaceAcoustics.Stone => _stone,
            _ => throw new ArgumentOutOfRangeException(nameof(step))
        };
        var voice = _feet[foot];
        if (_audio != null) voice.Bus = _audio.NearBus;
        voice.Stream = cue.Select(foot);
        voice.VolumeDb = cue.Level(step.Stride.Pace) + (float)GD.RandRange(-GainVariationDb, GainVariationDb);
        voice.PitchScale = 1f + (float)GD.RandRange(-PitchVariation, PitchVariation);
        if (DisplayServer.GetName() == "headless") return;
        if (_audio != null) _audio.Voices.Play(voice, AcousticVoiceClass.Focus);
        else voice.Play();
    }

    public override void _ExitTree()
    {
        if (_walker != null) _walker.StrideTaken -= Play;
        _walker = null;
        RequestReady();
    }
}
