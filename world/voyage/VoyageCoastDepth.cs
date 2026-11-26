using Godot;
using System;
using System.IO;

internal sealed class VoyageCoastDepth
{
    private const int TextureSide = 96;
    private const int SoundingTexelBytes = 4 * sizeof(ushort);
    private readonly Vector2[] _outline;
    private readonly Vector2[] _profile;
    private readonly Vector2 _center;
    private readonly float _segmentScale;
    private readonly float[] _surveyDepth;
    private readonly Vector2I _surveySize;
    private readonly float _surveySpacing;
    public Rect2 Bounds { get; }

    public VoyageCoastDepth(VoyageCoastDefinition coast)
    {
        _outline = coast.Shoreline;
        _profile = coast.DepthProfile;
        _center = coast.Center;
        if (coast.Soundings != null || coast.SoundingsGrid != null)
        {
            if (_profile.Length != 0)
                throw new InvalidDataException($"'{coast.Id}' has both surveyed and radial soundings.");
            var grid = coast.SoundingsGrid ?? throw new InvalidDataException($"'{coast.Id}' needs a soundings grid.");
            grid.Validate();
            _surveyDepth = ReadSurvey(coast, grid);
            _surveySize = grid.Size;
            _surveySpacing = grid.CellMeters;
            Bounds = new(grid.Bounds.Position + _center, grid.Bounds.Size);
            return;
        }
        _segmentScale = _outline.Length / Mathf.Tau;
        ValidateRadialProfile(coast.Id);
        var extent = new Vector2(Extent(0), Extent(1));
        Bounds = new(_center - extent, extent * 2);
    }

    private void ValidateRadialProfile(string coastId)
    {
        if (_outline.Length < 3 || _profile.Length < 2)
            throw new InvalidDataException($"'{coastId}' needs a radial coast and depth profile.");
        float lastScale = 0;
        foreach (var sample in _profile)
        {
            if (!sample.IsFinite() || sample.X <= lastScale)
                throw new InvalidDataException($"'{coastId}' depth scales must be finite and increasing.");
            lastScale = sample.X;
        }
    }

    private static float[] ReadSurvey(VoyageCoastDefinition coast, CoastSurveyGrid grid)
    {
        var image = coast.Soundings;
        if (image == null || image.GetSize() != grid.Size || image.GetFormat() != Image.Format.Rgbah || image.HasMipmaps())
            throw new InvalidDataException($"'{coast.Id}' needs RGBAh soundings matching its grid.");
        var bytes = image.GetData();
        var depths = new float[checked(grid.Size.X * grid.Size.Y)];
        for (int i = 0; i < depths.Length; i++)
        {
            // Coast surveys store wave and vessel depth in red, with ground elevation in alpha.
            float fraction = (float)BitConverter.ToHalf(bytes, i * SoundingTexelBytes);
            if (!float.IsFinite(fraction) || fraction < 0f || fraction > 1f)
                throw new InvalidDataException($"'{coast.Id}' has invalid depth data at texel {i}.");
            depths[i] = Mathf.Lerp(CoastalBathymetry.MinDepthM, CoastalBathymetry.OffshoreDepthM, fraction);
        }
        return depths;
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
        return _surveyDepth != null ? SampleSurvey(globalXz) : SampleRadial(globalXz);
    }

    private float SampleSurvey(Vector2 globalXz)
    {
        var last = _surveySize - Vector2I.One;
        var texel = ((globalXz - Bounds.Position) / _surveySpacing - Vector2.One * 0.5f).Clamp(Vector2.Zero, last);
        var first = (Vector2I)texel.Floor();
        var second = (first + Vector2I.One).Min(last);
        Vector2 weight = texel - (Vector2)first;
        float near = Mathf.Lerp(SurveyDepth(first.X, first.Y), SurveyDepth(second.X, first.Y), weight.X);
        float far = Mathf.Lerp(SurveyDepth(first.X, second.Y), SurveyDepth(second.X, second.Y), weight.X);
        return Mathf.Lerp(near, far, weight.Y);
    }

    private float SurveyDepth(int column, int row) => _surveyDepth[row * _surveySize.X + column];

    private float SampleRadial(Vector2 globalXz)
    {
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
        if (_surveyDepth != null) return CreateDepthTexture(_surveySize, _surveyDepth);
        var values = new float[TextureSide * TextureSide];
        var stride = Bounds.Size / TextureSide;
        var firstCenter = Bounds.Position + stride * 0.5f;
        for (int z = 0; z < TextureSide; z++)
        for (int x = 0; x < TextureSide; x++)
        {
            float depth = Sample(firstCenter + new Vector2(x, z) * stride);
            values[z * TextureSide + x] = float.IsPositiveInfinity(depth) ? CoastalBathymetry.OffshoreDepthM : depth;
        }
        return CreateDepthTexture(new(TextureSide, TextureSide), values);
    }

    private static Texture2D CreateDepthTexture(Vector2I size, float[] values)
    {
        var bytes = new byte[values.Length * sizeof(float)];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        using var image = Image.CreateFromData(size.X, size.Y, false, Image.Format.Rf, bytes);
        return ImageTexture.CreateFromImage(image);
    }
}
