using Godot;
using System;
using System.IO;

internal sealed class VoyageCoastDepth
{
    private const int TextureSide = 96;
    private const float OpenSeaDepth = 48;
    private readonly Vector2[] _outline;
    private readonly Vector2[] _profile;
    private readonly Vector2 _center;
    private readonly float _segmentScale;
    private Texture2D _texture;
    public Rect2 Bounds { get; }
    internal Texture2D RenderTexture => _texture ??= CreateTexture();

    public VoyageCoastDepth(VoyageCoastDefinition coast)
    {
        _outline = coast.Shoreline;
        _profile = coast.DepthProfile;
        _center = coast.Center;
        _segmentScale = _outline.Length / Mathf.Tau;
        if (_outline.Length < 3 || _profile.Length < 2)
            throw new InvalidDataException($"'{coast.Id}' needs a radial coast and depth profile.");
        float lastScale = 0;
        foreach (var sample in _profile)
        {
            if (!sample.IsFinite() || sample.X <= lastScale)
                throw new InvalidDataException($"'{coast.Id}' depth scales must be finite and increasing.");
            lastScale = sample.X;
        }
        var extent = new Vector2(Extent(0), Extent(1));
        Bounds = new(_center - extent, extent * 2);
    }

    private float Extent(int axis)
    {
        float radius = 0;
        foreach (var vertex in _outline)
            radius = Mathf.Max(radius, Mathf.Abs(vertex[axis]));
        return radius * _profile[^1].X;
    }

    public float Sample(Vector2 globalXz)
    {
        if (!globalXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(globalXz));
        if (!Bounds.HasPoint(globalXz)) return float.PositiveInfinity;
        float radius = ShoreRatio(globalXz - _center);
        if (radius > _profile[^1].X) return float.PositiveInfinity;
        for (int i = 1; i < _profile.Length; i++)
        {
            var low = _profile[i - 1];
            var high = _profile[i];
            if (radius > high.X) continue;
            return Mathf.Lerp(low.Y, high.Y, Mathf.Clamp((radius - low.X) / (high.X - low.X), 0, 1));
        }
        return _profile[^1].Y;
    }

    private float ShoreRatio(Vector2 local)
    {
        float angle = Mathf.PosMod(Mathf.Atan2(local.X, -local.Y), Mathf.Tau);
        int edgeIndex = Mathf.FloorToInt(angle * _segmentScale) % _outline.Length;
        Vector2 start = _outline[edgeIndex], end = _outline[(edgeIndex + 1) % _outline.Length];
        return local.Cross(end - start) / start.Cross(end);
    }

    public Texture2D CreateTexture()
    {
        var values = new float[TextureSide * TextureSide];
        var stride = Bounds.Size / TextureSide;
        var firstCenter = Bounds.Position + stride * 0.5f;
        for (int z = 0; z < TextureSide; z++)
        for (int x = 0; x < TextureSide; x++)
        {
            float depth = Sample(firstCenter + new Vector2(x, z) * stride);
            values[z * TextureSide + x] = float.IsPositiveInfinity(depth) ? OpenSeaDepth : depth;
        }
        var bytes = new byte[values.Length * sizeof(float)];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        using var image = Image.CreateFromData(TextureSide, TextureSide, false, Image.Format.Rf, bytes);
        return ImageTexture.CreateFromImage(image);
    }
}
