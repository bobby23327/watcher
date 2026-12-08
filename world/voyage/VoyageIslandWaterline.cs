using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

internal sealed class VoyageIslandWaterline : IWaterlineSection
{
    private const int SoundingChannels = 4;
    private const int GroundChannel = 3;
    private const int ContactTileCells = 16;
    private const float DistanceLimitMeters = 8f;
    private const float MinimumDistanceSlope = 0.05f;
    private const int ChartProfileCapacity = 6;
    private static readonly WaterlineProfileCache<Profile> BakedProfiles = new(ChartProfileCapacity);
    private static readonly ConditionalWeakTable<Image, EmbeddedProfile> EmbeddedProfiles = new();

    private readonly byte[] _heights;
    private readonly Vector2I _size;
    private readonly float _cellMeters;
    private readonly int _texelBytes;
    private readonly int _groundOffset;
    private readonly Lazy<Tile[]> _contactTiles;
    private readonly VoyageWreckWaterline _wreck;

    private readonly record struct Tile(Vector2I First, Vector2I End, float Low, float High);
    private readonly record struct Ground(float Height, Vector2 Slope);
    private sealed record Profile(Vector2I Size, Image.Format Format, bool HasMipmaps, byte[] Heights, VoyageWreckWaterline Wreck)
    {
        internal static Profile Decode(Image image) => new(image.GetSize(), image.GetFormat(), image.HasMipmaps(),
            image.GetData(), VoyageWreckWaterline.Read(image));
    }

    private sealed class EmbeddedProfile
    {
        private Profile _profile;

        internal EmbeddedProfile(Image image) => image.Changed += Invalidate;

        internal Profile Read(Image image)
        {
            lock (this) return _profile ??= Profile.Decode(image);
        }

        private void Invalidate()
        {
            lock (this) _profile = null;
        }
    }

    public Rect2 Bounds { get; }

    internal static Rect2 Coverage(VoyageCoastDefinition coast) => GridFor(coast).Bounds;

    private static CoastSurveyGrid GridFor(VoyageCoastDefinition coast)
    {
        ArgumentNullException.ThrowIfNull(coast);
        bool dedicated = !string.IsNullOrWhiteSpace(coast.WaterlineHeightPath);
        if (dedicated != (coast.WaterlineGrid != null))
            throw new InvalidDataException($"'{coast.Id}' needs both a waterline height resource and its grid.");
        var grid = (dedicated ? coast.WaterlineGrid : coast.SoundingsGrid)
            ?? throw new InvalidDataException($"'{coast.Id}' needs a waterline survey or surveyed soundings.");
        grid.Validate();
        return grid;
    }

    internal VoyageIslandWaterline(VoyageCoastDefinition coast)
    {
        var grid = GridFor(coast);
        Bounds = grid.Bounds;
        _size = grid.Size;
        _cellMeters = grid.CellMeters;
        bool dedicated = coast.WaterlineGrid != null;
        _texelBytes = (dedicated ? 1 : SoundingChannels) * sizeof(ushort);
        _groundOffset = (dedicated ? 0 : GroundChannel) * sizeof(ushort);
        (_heights, _wreck) = ReadHeights(coast, dedicated);
        _contactTiles = new(BuildContactTiles);
    }

    private (byte[], VoyageWreckWaterline) ReadHeights(VoyageCoastDefinition coast, bool dedicated)
    {
        var format = dedicated ? Image.Format.Rh : Image.Format.Rgbah;
        Profile survey = dedicated ? BakedProfiles.Get(coast.WaterlineHeightPath, ReadBaked) : ReadEmbedded(coast);
        if (survey.Size != _size || survey.Format != format || survey.HasMipmaps || _size.X < 2 || _size.Y < 2)
            throw new InvalidDataException($"'{coast.Id}' needs a {format} waterline survey matching {_size}.");
        var heights = survey.Heights;
        if (heights.Length != checked(_size.X * _size.Y * _texelBytes))
            throw new InvalidDataException($"'{coast.Id}' has an invalid waterline survey byte count.");
        return (heights, survey.Wreck);
    }

    private static Profile ReadBaked(string path)
    {
        using var image = ResourceLoader.Load<Image>(path, cacheMode: ResourceLoader.CacheMode.Ignore)
            ?? throw new InvalidDataException($"Missing island waterline survey at {path}.");
        return Profile.Decode(image);
    }

    private static Profile ReadEmbedded(VoyageCoastDefinition coast)
    {
        var image = coast.Soundings ?? throw new InvalidDataException($"'{coast.Id}' has no surveyed soundings.");
        return EmbeddedProfiles.GetValue(image, static source => new(source)).Read(image);
    }

    public float SignedAt(Vector2 point, float elevation)
    {
        if (!point.IsFinite()) throw new ArgumentOutOfRangeException(nameof(point));
        if (!float.IsFinite(elevation)) throw new ArgumentOutOfRangeException(nameof(elevation));
        float ground = TerrainDistance(point, elevation);
        return _wreck == null ? ground : Mathf.Min(ground, _wreck.DistanceAt(point, elevation));
    }

    private float TerrainDistance(Vector2 point, float elevation)
    {
        if (!Bounds.HasPoint(point)) return DistanceLimitMeters;
        Ground ground = SampleGround(point);
        float distance = (elevation - ground.Height) / Mathf.Max(ground.Slope.Length(), MinimumDistanceSlope);
        return Mathf.Clamp(distance, -DistanceLimitMeters, DistanceLimitMeters);
    }

    private Ground SampleGround(Vector2 point)
    {
        var last = _size - Vector2I.One;
        var texel = ((point - Bounds.Position) / _cellMeters - Vector2.One * 0.5f).Clamp(Vector2.Zero, last);
        var first = (Vector2I)texel.Floor();
        var next = (first + Vector2I.One).Min(last);
        Vector2 weight = texel - (Vector2)first;
        float a = Height(first.X, first.Y), b = Height(next.X, first.Y);
        float c = Height(first.X, next.Y), d = Height(next.X, next.Y);
        float near = Mathf.Lerp(a, b, weight.X), far = Mathf.Lerp(c, d, weight.X);
        var slope = new Vector2(Mathf.Lerp(b - a, d - c, weight.Y), far - near) / _cellMeters;
        return new(Mathf.Lerp(near, far, weight.Y), slope);
    }

    public void CollectContacts(float elevation, List<WaterlineContact> contacts)
    {
        ArgumentNullException.ThrowIfNull(contacts);
        if (!float.IsFinite(elevation)) throw new ArgumentOutOfRangeException(nameof(elevation));
        contacts.Clear();
        foreach (Tile tile in _contactTiles.Value)
            if (tile.Low < elevation && tile.High >= elevation) CollectTile(tile, elevation, contacts);
        if (_wreck == null) return;
        contacts.RemoveAll(contact => _wreck.DistanceAt(contact.Position, elevation) < 0f);
        _wreck.AppendContacts(elevation, contacts, TerrainDistance);
    }

    private Tile[] BuildContactTiles()
    {
        var tiles = new List<Tile>();
        for (int z = 0; z < _size.Y; z += ContactTileCells)
        for (int x = 0; x < _size.X; x += ContactTileCells)
        {
            var first = new Vector2I(x, z);
            var end = (first + Vector2I.One * ContactTileCells).Min(_size);
            tiles.Add(SurveyTile(first, end));
        }
        return tiles.ToArray();
    }

    private Tile SurveyTile(Vector2I first, Vector2I end)
    {
        float low = float.PositiveInfinity, high = float.NegativeInfinity;
        for (int z = first.Y; z <= Math.Min(end.Y, _size.Y - 1); z++)
        for (int x = first.X; x <= Math.Min(end.X, _size.X - 1); x++)
        {
            float height = Height(x, z);
            low = Mathf.Min(low, height);
            high = Mathf.Max(high, height);
        }
        return new(first, end, low, high);
    }

    private void CollectTile(Tile tile, float elevation, List<WaterlineContact> contacts)
    {
        for (int z = tile.First.Y; z < tile.End.Y; z++)
        for (int x = tile.First.X; x < tile.End.X; x++)
        {
            float height = Height(x, z);
            var sample = new Vector2I(x, z);
            if (x + 1 < _size.X)
                AddCrossing(sample, Vector2I.Right, height, Height(x + 1, z), elevation, contacts);
            if (z + 1 < _size.Y)
                AddCrossing(sample, Vector2I.Down, height, Height(x, z + 1), elevation, contacts);
        }
    }

    private void AddCrossing(Vector2I sample, Vector2I axis, float start, float end, float elevation,
        List<WaterlineContact> contacts)
    {
        if (!WaterlineContact.TryCrossing(elevation - start, elevation - end, out float fraction)) return;
        Vector2 texel = (Vector2)sample + Vector2.One * 0.5f;
        Vector2 contact = Bounds.Position + (texel + (Vector2)axis * fraction) * _cellMeters;
        var normalAxis = new Vector2I(axis.Y, axis.X);
        float lateral = Mathf.Lerp(AcrossSlope(sample, normalAxis), AcrossSlope(sample + axis, normalAxis), fraction);
        Vector2 gradient = ((Vector2)axis * (end - start) + (Vector2)normalAxis * lateral) / _cellMeters;
        float steepness = gradient.Length();
        Vector2 solid = Bounds.Position + (texel + (start < elevation ? (Vector2)axis : Vector2.Zero)) * _cellMeters;
        contacts.Add(new(contact, -gradient / steepness, steepness) { SolidSample = solid });
    }

    private float AcrossSlope(Vector2I sample, Vector2I axis)
    {
        var before = (sample - axis).Max(Vector2I.Zero);
        var after = (sample + axis).Min(_size - Vector2I.One);
        int steps = after.X - before.X + after.Y - before.Y;
        return (Height(after.X, after.Y) - Height(before.X, before.Y)) / steps;
    }

    private float Height(int x, int z)
    {
        float height = (float)BitConverter.ToHalf(_heights, (z * _size.X + x) * _texelBytes + _groundOffset);
        if (!float.IsFinite(height)) throw new InvalidDataException($"Invalid surveyed ground elevation at ({x}, {z}).");
        return height;
    }
}
