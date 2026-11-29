using Godot;
using System;

internal sealed class AcousticCoastContact(Marker3D marker, CoastalImpactKind material)
{
    internal static readonly StringName MaterialKey = "coastal_sound_material";
    private const float AudibleRange = 100;
    private float _previous;
    private bool _observed, _rising;

    internal static AcousticCoastContact Read(Marker3D marker)
    {
        using var metadata = marker.GetMeta(MaterialKey);
        var material = (CoastalImpactKind)metadata.AsInt32();
        if (metadata.VariantType != Variant.Type.Int || !Enum.IsDefined(material))
            throw new InvalidOperationException($"Invalid coastal sound material at {marker.GetPath()}.");
        return new(marker, material);
    }

    internal void Sample(Ocean sea, ShoreAcoustics audio, Vector3 eye, float elapsed)
    {
        var point = marker.GlobalPosition;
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
            audio.Record(new Vector3(point.X, height, point.Z), Mathf.Lerp(4.4f, 9f, Mathf.SmoothStep(.13f, 1.25f, speed)), material);
        _rising = rising;
    }
}
