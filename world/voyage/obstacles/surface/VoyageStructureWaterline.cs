using Godot;
using System;
using System.Collections.Generic;
using System.IO;

internal sealed class VoyageStructureWaterline : IWaterlineSection
{
    internal const float CellMeters = 0.5f;
    internal const float MinimumElevation = -6f;
    internal const float ElevationStep = 1f;
    internal const int LayerCount = 13;
    internal const float DistanceRange = 8f;
    internal const float ZeroByte = byte.MaxValue / 2f;
    internal const string ProfileDirectory = "res://world/voyage/obstacles/surface/profiles";
    internal const string CornerMetadata = "local_xz_corner";
    private const int MinimumSliceSide = 3;

    private readonly byte[] _pixels;
    private VoyageStructureWaterlineContacts _contacts;
    private Texture2D _texture;

    public Rect2 Bounds { get; }
    internal Vector2I Resolution { get; }
    internal Texture2D Texture => _texture ??= Upload();

    internal VoyageStructureWaterline(Image atlas)
    {
        ArgumentNullException.ThrowIfNull(atlas);
        var size = atlas.GetSize();
        if (size.X < MinimumSliceSide || size.Y / LayerCount < MinimumSliceSide ||
            size.Y % LayerCount != 0 || atlas.HasMipmaps() ||
            atlas.GetFormat() != Image.Format.R8 || !atlas.HasMeta(CornerMetadata))
            throw new InvalidDataException("Invalid megastructure waterline atlas layout.");
        var corner = atlas.GetMeta(CornerMetadata);
        if (corner.VariantType != Variant.Type.Vector2 || !corner.AsVector2().IsFinite())
            throw new InvalidDataException("Invalid megastructure waterline atlas origin.");
        Resolution = new Vector2I(size.X, size.Y / LayerCount);
        Bounds = new Rect2(corner.AsVector2(), (Vector2)Resolution * CellMeters);
        _pixels = atlas.GetData();
        if (_pixels.Length != checked(size.X * size.Y))
            throw new InvalidDataException("Invalid megastructure waterline atlas data length.");
    }

    internal static VoyageStructureWaterline Load(VoyageObstacle obstacle)
    {
        string path = ProfilePath(obstacle);
        using var atlas = ResourceLoader.Load<Image>(path, cacheMode: ResourceLoader.CacheMode.Ignore)
            ?? throw new FileNotFoundException($"Missing megastructure waterline atlas at {path}.", path);
        return new VoyageStructureWaterline(atlas);
    }

    internal static string ProfilePath(VoyageObstacle obstacle)
    {
        string model = Path.GetFileNameWithoutExtension(VoyageStructureKit.VisualScenePath(obstacle, proxy: false));
        const string nearSuffix = "_near";
        if (!model.EndsWith(nearSuffix, StringComparison.Ordinal))
            throw new InvalidDataException($"Unexpected near megastructure model name {model}.");
        return $"{ProfileDirectory}/{model[..^nearSuffix.Length]}.res";
    }

    internal float DistanceAt(Vector2 local, float elevation)
    {
        if (!local.IsFinite()) throw new ArgumentOutOfRangeException(nameof(local), local, "Expected finite local XZ.");
        float layer = LayerAt(elevation);
        if (!Bounds.HasPoint(local)) return DistanceRange;
        Vector2 texel = ((local - Bounds.Position) / CellMeters - Vector2.One * 0.5f)
            .Clamp(Vector2.Zero, Resolution - Vector2I.One);
        var cell = (Vector2I)texel.Floor();
        Vector2 weight = texel - (Vector2)cell;
        int lower = Mathf.FloorToInt(layer);
        float value = Sample(lower, cell, weight);
        if (layer > lower) value = Mathf.Lerp(value, Sample(lower + 1, cell, weight), layer - lower);
        return (value / ZeroByte - 1f) * DistanceRange;
    }

    float IWaterlineSection.SignedAt(Vector2 point, float elevation) => DistanceAt(point, elevation);

    public void CollectContacts(float elevation, List<WaterlineContact> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        float layer = LayerAt(elevation);
        _contacts ??= new VoyageStructureWaterlineContacts(_pixels, Resolution, Bounds.Position);
        _contacts.Collect(layer, points);
    }

    internal static byte Encode(float distance) => (byte)Mathf.RoundToInt(
        ZeroByte * (1f + Mathf.Clamp(distance / DistanceRange, -1f, 1f)));

    private static float LayerAt(float elevation)
    {
        if (!float.IsFinite(elevation))
            throw new ArgumentOutOfRangeException(nameof(elevation), elevation, "Expected a finite water elevation.");
        return Mathf.Clamp((elevation - MinimumElevation) / ElevationStep, 0f, LayerCount - 1);
    }

    private float Sample(int layer, Vector2I cell, Vector2 weight)
    {
        int stride = Resolution.X;
        int y = layer * Resolution.Y + cell.Y;
        int upper = y * stride;
        int lower = (cell.Y + 1 < Resolution.Y ? y + 1 : y) * stride;
        int right = Math.Min(cell.X + 1, stride - 1);
        float a = Mathf.Lerp(_pixels[upper + cell.X], _pixels[upper + right], weight.X);
        float b = Mathf.Lerp(_pixels[lower + cell.X], _pixels[lower + right], weight.X);
        return Mathf.Lerp(a, b, weight.Y);
    }

    private Texture2D Upload()
    {
        using var atlas = Image.CreateFromData(Resolution.X, Resolution.Y * LayerCount, false, Image.Format.R8, _pixels);
        return ImageTexture.CreateFromImage(atlas)
            ?? throw new InvalidOperationException("Cannot upload the megastructure waterline atlas.");
    }
}
