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
    private const int ShippedProfileCapacity = 10;
    private static readonly WaterlineProfileCache<Profile> Profiles = new(ShippedProfileCapacity);
    private sealed record Profile(Vector2I Resolution, Rect2 Bounds, byte[] Pixels);

    private readonly byte[] _pixels;
    private VoyageStructureWaterlineContacts _contacts;
    private Texture2D _texture;

    public Rect2 Bounds { get; }
    internal Vector2I Resolution { get; }
    internal Texture2D Texture => _texture ??= Upload();

    internal VoyageStructureWaterline(Image atlas) : this(Decode(atlas)) { }

    private VoyageStructureWaterline(Profile profile) =>
        (Resolution, Bounds, _pixels) = (profile.Resolution, profile.Bounds, profile.Pixels);

    private static Profile Decode(Image atlas)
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
        var resolution = new Vector2I(size.X, size.Y / LayerCount);
        var bounds = new Rect2(corner.AsVector2(), (Vector2)resolution * CellMeters);
        byte[] pixels = atlas.GetData();
        if (pixels.Length != checked(size.X * size.Y))
            throw new InvalidDataException("Invalid megastructure waterline atlas data length.");
        return new(resolution, bounds, pixels);
    }

    internal static VoyageStructureWaterline Load(VoyageObstacle obstacle) =>
        new(Profiles.Get(ProfilePath(obstacle), ReadProfile));

    private static Profile ReadProfile(string path)
    {
        using var atlas = ResourceLoader.Load<Image>(path, cacheMode: ResourceLoader.CacheMode.Ignore)
            ?? throw new FileNotFoundException($"Missing megastructure waterline atlas at {path}.", path);
        return Decode(atlas);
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

internal sealed class WaterlineProfileCache<T>(int capacity)
{
    private readonly record struct Entry(string Path, Lazy<T> Profile);
    private readonly Entry[] _entries = new Entry[capacity];
    private int _next;

    internal T Get(string path, Func<string, T> load)
    {
        var profile = FindOrReserve(path, load);
        bool loaded = false;
        try
        {
            T value = profile.Value;
            loaded = true;
            return value;
        }
        finally
        {
            if (!loaded) Remove(profile);
        }
    }

    private Lazy<T> FindOrReserve(string path, Func<string, T> load)
    {
        lock (_entries)
        {
            foreach (var entry in _entries)
                if (entry.Path == path) return entry.Profile;
            var profile = new Lazy<T>(() => load(path));
            _entries[_next] = new(path, profile);
            _next = (_next + 1) % _entries.Length;
            return profile;
        }
    }

    private void Remove(Lazy<T> profile)
    {
        lock (_entries)
            for (int i = 0; i < _entries.Length; i++)
                if (ReferenceEquals(_entries[i].Profile, profile)) _entries[i] = default;
    }
}
