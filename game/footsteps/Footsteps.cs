using Godot;
using System;

public partial class Footsteps : Node
{
    private const float SplashDepth = 0.075f;
    private const float BaseGainDb = -8.0f, GainVariationDb = 1.25f, PitchVariation = 0.06f;
    [Export] public SurveyWalker Source { get; set; }
    [Export] public AudioStream[] Stone { get; set; } = [];
    [Export] public AudioStream[] Wood { get; set; } = [];
    [Export] public AudioStream[] Sand { get; set; } = [];
    [Export] public AudioStream[] Shallows { get; set; } = [];
    private AudioStreamPlayer[] _feet;
    private SurveyWalker _walker;

    internal void BindAudio(ImmersionAudio audio)
    {
        foreach (var foot in _feet) foot.Bus = audio.LocalBus;
    }

    public override void _Ready()
    {
        foreach (var pair in new[] { Stone, Wood, Sand, Shallows })
            if (pair is not [not null, not null]) throw new InvalidOperationException("Each footstep surface needs left and right audio.");
        _feet = [GetNode<AudioStreamPlayer>("Left"), GetNode<AudioStreamPlayer>("Right")];
        _walker = Source;
        if (_walker != null) _walker.StrideTaken += Play;
    }

    private void Play(AudibleStride step)
    {
        int foot = step.Stride.Left ? 0 : 1;
        var clips = step.WaterDepth >= SplashDepth ? Shallows : step.Ground switch
        {
            SurfaceAcoustics.Wood => Wood,
            SurfaceAcoustics.Sand => Sand,
            SurfaceAcoustics.Stone => Stone,
            _ => throw new ArgumentOutOfRangeException(nameof(step))
        };
        var voice = _feet[foot];
        voice.Stream = clips[foot];
        voice.VolumeDb = BaseGainDb + (float)GD.RandRange(-GainVariationDb, GainVariationDb);
        voice.PitchScale = 1f + (float)GD.RandRange(-PitchVariation, PitchVariation);
        if (DisplayServer.GetName() != "headless") voice.Play();
    }

    public override void _ExitTree()
    {
        if (_walker != null) _walker.StrideTaken -= Play;
        _walker = null;
        RequestReady();
    }
}
