using Godot;
using System;

internal sealed class LanternWindowTransmission
{
    private const uint UprightLayer = 1u << 17;
    private static readonly StringName WindowProfile = "window_post";
    private static readonly Vector4 OpenPane = new(0, 0, 0, 1);
    private readonly MeshInstance3D _posts;
    private readonly SpotLight3D _source;
    private readonly ShaderMaterial _beam;
    private readonly float _orbit, _firstBearing, _bayAngle;
    private readonly float _footRadius, _headRadius, _apertureRadius, _divergence;
    private readonly Aabb _bounds;
    private Vector4 _appliedProfile;
    private Transform3D _previousPosts, _previousSource;
    private bool _occluding;
    internal float Transmission => _appliedProfile.W;
    internal float LanternRadius => (_orbit + Mathf.Max(_footRadius, _headRadius)) * _posts.GlobalBasis.X.Length();

    public LanternWindowTransmission(MeshInstance3D posts, SpotLight3D source, ShaderMaterial beam, CylinderMesh envelope)
    {
        _posts = posts;
        _source = source;
        _beam = beam;
        var metadata = posts.GetMeta("extras", new Godot.Collections.Dictionary());
        if (metadata.VariantType != Variant.Type.Dictionary)
            throw new InvalidOperationException("The window uprights require their authored optical dimensions.");
        var geometry = metadata.AsGodotDictionary();
        var count = ReadDimension(geometry, "bay_count");
        _orbit = ReadDimension(geometry, "orbit_radius");
        _firstBearing = ReadDimension(geometry, "first_bearing");
        _footRadius = ReadDimension(geometry, "foot_radius");
        _headRadius = ReadDimension(geometry, "head_radius");
        _bounds = posts.GetAabb();
        if (count < 3 || count != MathF.Truncate(count) || _bounds.Size.Y <= 0
            || _orbit <= 0 || _footRadius <= 0 || _headRadius <= 0)
            throw new InvalidOperationException("Invalid window post dimensions on the lighthouse frame.");
        _bayAngle = Mathf.Tau / count;
        _apertureRadius = envelope.TopRadius;
        _divergence = (envelope.BottomRadius - envelope.TopRadius) / envelope.Height;
        // Other lights still see the steel in their shadow maps. This projector uses its finite pupil for these uprights.
        posts.Layers = UprightLayer;
        source.ShadowCasterMask &= ~UprightLayer;
    }

    public bool Update()
    {
        bool occluding = _posts.IsVisibleInTree() && _posts.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off;
        var profile = OpenPane;
        if (occluding)
        {
            var posts = _posts.GlobalTransform;
            var source = _source.GlobalTransform;
            if (_occluding && posts == _previousPosts && source == _previousSource) return false;
            _previousPosts = posts;
            _previousSource = source;
            profile = NearestPost(posts, source);
        }
        _occluding = occluding;
        if (profile == _appliedProfile) return false;
        bool transmissionChanged = profile.W != _appliedProfile.W;
        _appliedProfile = profile;
        _beam.SetShaderParameter(WindowProfile, profile);
        return transmissionChanged;
    }

    private Vector4 NearestPost(Transform3D posts, Transform3D source)
    {
        var pose = posts.AffineInverse() * source;
        var axis = new Vector2(-pose.Basis.Z.X, -pose.Basis.Z.Z).Normalized();
        var right = new Vector2(-axis.Y, axis.X);
        var origin = new Vector2(pose.Origin.X, pose.Origin.Z);
        var lateral = origin.Dot(right);
        float chord = _orbit * _orbit - lateral * lateral;
        if (chord <= 0) return OpenPane;
        float distance = Mathf.Sqrt(chord) - origin.Dot(axis);
        if (distance <= 0) return OpenPane;
        var window = origin + distance * axis;
        float bearing = Mathf.Atan2(window.X, window.Y);
        float postAngle = _firstBearing + _bayAngle * Mathf.Round((bearing - _firstBearing) / _bayAngle);
        var offset = _orbit * new Vector2(Mathf.Sin(postAngle), Mathf.Cos(postAngle)) - origin;
        float run = offset.Dot(axis);
        float height = (pose.Origin.Y - _bounds.Position.Y) / _bounds.Size.Y;
        if (height < 0 || height > 1) return OpenPane;
        float radius = Mathf.Lerp(_footRadius, _headRadius, height);
        float center = offset.Dot(right);
        float footprint = _apertureRadius + _divergence * run;
        float blocked = DiskArea((center + radius) / footprint) - DiskArea((center - radius) / footprint);
        float scale = posts.Basis.X.Length();
        return new Vector4(center * scale, radius * scale, run * scale, 1.0f - blocked);
    }

    private static float DiskArea(float x)
    {
        // Integral of vertical chords of a unit disk. Subtract two values for the strip covered by the post.
        float u = Mathf.Clamp(x, -1, 1);
        return (Mathf.Asin(u) + u * Mathf.Sqrt(1.0f - u * u)) / Mathf.Pi;
    }

    private static float ReadDimension(Godot.Collections.Dictionary geometry, string key)
    {
        if (!geometry.TryGetValue(key, out var value) || value.VariantType is not (Variant.Type.Float or Variant.Type.Int)
            || !float.IsFinite(value.AsSingle()))
            throw new InvalidOperationException($"Missing or invalid lighthouse window dimension '{key}'.");
        return value.AsSingle();
    }
}
