using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using static VoyageStructureWaterline;

public partial class BakeVoyageStructureWaterlines : ResourceBake
{
    private const string SourceHashMetadata = "near_model_sha256";
    private const int VariantsPerFamily = 2;

    protected override void Bake()
    {
        string[] arguments = OS.GetCmdlineUserArgs();
        if (arguments.Length > 1 || (arguments.Length == 1 && arguments[0] != "--check"))
            throw new ArgumentException("Pass --check to verify the shipped megastructure sections.");
        bool check = arguments.Length == 1;
        if (!check) Directory.CreateDirectory(ProjectSettings.GlobalizePath(ProfileDirectory));
        foreach (VoyageObstacleKind kind in Enum.GetValues<VoyageObstacleKind>())
        {
            var obstacle = new VoyageObstacle("waterline-bake", kind, 0, Vector2.Zero, 0f, 0);
            if (!obstacle.IsMegastructure) continue;
            for (int variant = 0; variant < VariantsPerFamily; variant++)
                Process(obstacle with { Variant = variant }, check);
        }
        Quit();
    }

    private static void Process(VoyageObstacle obstacle, bool check)
    {
        var cuts = BakeVoyageStructureWaterlinesMesh.Cut(obstacle);
        Rect2 bounds = FindBounds(cuts);
        var size = (Vector2I)(bounds.Size / CellMeters);
        var raster = new BakeVoyageStructureWaterlinesRaster(bounds.Position, size);
        var distance = new BakeVoyageStructureWaterlinesDistance(size);
        int plane = checked(size.X * size.Y);
        var pixels = new byte[checked(plane * LayerCount)];
        for (int layer = 0; layer < LayerCount; layer++)
            distance.Encode(raster.Fill(cuts[layer]), pixels.AsSpan(layer * plane, plane));
        using var atlas = Image.CreateFromData(size.X, size.Y * LayerCount, false, Image.Format.R8, pixels);
        string path = ProfilePath(obstacle);
        string source = VoyageStructureKit.VisualScenePath(obstacle, proxy: false);
        string digest = Godot.FileAccess.GetSha256(source);
        if (digest.Length == 0) throw new FileNotFoundException($"Cannot hash {source}.", source);
        atlas.SetMeta(CornerMetadata, bounds.Position);
        atlas.SetMeta(SourceHashMetadata, digest);
        int contacts = BakeVoyageStructureWaterlinesChecks.Verify(obstacle, new VoyageStructureWaterline(atlas));
        if (check) CheckShipped(path, atlas, digest, pixels);
        else Save(path, atlas);
        GD.Print($"{path}: {size.X}x{size.Y}x{LayerCount}, {pixels.Length:N0} bytes decoded, {contacts} contacts at reference sea level.");
    }

    private static Rect2 FindBounds(List<VoyageStructureWaterlineSectionEdge>[] cuts)
    {
        Vector2 min = Vector2.Inf, max = -Vector2.Inf;
        foreach (var cut in cuts)
        foreach (var edge in cut)
        {
            min = min.Min(edge.A).Min(edge.B);
            max = max.Max(edge.A).Max(edge.B);
        }
        if (!min.IsFinite() || !max.IsFinite() || min.X >= max.X || min.Y >= max.Y)
            throw new InvalidDataException("The near megastructure lacks a usable section through the water elevation range.");
        Vector2 guard = Vector2.One * (DistanceRange + CellMeters);
        Vector2 corner = ((min - guard) / CellMeters).Floor() * CellMeters;
        Vector2 end = ((max + guard) / CellMeters).Ceil() * CellMeters;
        return new Rect2(corner, end - corner);
    }

    private static void CheckShipped(string path, Image atlas, string digest, byte[] pixels)
    {
        using var shipped = ResourceLoader.Load<Image>(path, cacheMode: ResourceLoader.CacheMode.Ignore)
            ?? throw new FileNotFoundException($"Missing megastructure waterline atlas at {path}.", path);
        if (!shipped.HasMeta(SourceHashMetadata) || shipped.GetMeta(SourceHashMetadata).AsString() != digest ||
            !shipped.HasMeta(CornerMetadata) || shipped.GetMeta(CornerMetadata).AsVector2() != atlas.GetMeta(CornerMetadata).AsVector2() ||
            shipped.GetSize() != atlas.GetSize() || shipped.GetFormat() != Image.Format.R8 || shipped.HasMipmaps() ||
            !shipped.GetData().AsSpan().SequenceEqual(pixels))
            throw new InvalidDataException($"Stale megastructure waterline atlas at {path}. Re-run the bake.");
    }

    private static void Save(string path, Image atlas)
    {
        Error error = ResourceSaver.Save(atlas, path, ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok) throw new IOException($"Cannot save megastructure waterline atlas {path}: {error}.");
    }
}
