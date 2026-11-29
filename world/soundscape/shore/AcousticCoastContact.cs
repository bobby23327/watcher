using Godot;
using System;

[GlobalClass]
public partial class AcousticCoastContact : Marker3D
{
    private const float AudibleRange = 100;
    [Export] public CoastalImpactKind Material { get; set; }
    private float _previous;
    private bool _observed, _rising;

    public override void _Ready()
    {
        if (!Enum.IsDefined(Material)) throw new InvalidOperationException($"Invalid coastal material at {GetPath()}.");
    }

    internal void Sample(Ocean sea, ShoreAcoustics audio, Vector3 eye, float elapsed)
    {
        var point = GlobalPosition;
        if (point.DistanceSquaredTo(eye) > AudibleRange * AudibleRange)
        {
            _observed = _rising = false;
            return;
        }
        float height = sea.SampleVoyageHeight(new Vector2(point.X, point.Z));
        float speed = _observed ? (height - _previous) / elapsed : 0;
        _previous = height;
        _observed = true;
        bool rising = speed >= 0.13f;
        if (rising && !_rising)
            audio.Record(new Vector3(point.X, height, point.Z), Mathf.Lerp(4.4f, 9f, Mathf.SmoothStep(.13f, 1.25f, speed)), Material);
        _rising = rising;
    }
}
