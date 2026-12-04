#if TOOLS
using Godot;
using System;
using System.IO;
using System.Linq;

public partial class BakeIslandHlod : SceneTree
{
    private const string AssetRoot = "res://world/voyage/island_hlod/";
    private const string ScratchRoot = "res://.godot/island_hlod_bake/";
    private const string LegacyWatch = "legacy_watch";
    private const string ShoalTornNetShader = "res://world/voyage/shoal_kit/materials/shoal_torn_net.gdshader";
    private static readonly string[] Islands = ["watch_station", LegacyWatch, "kittiwake", "spit_shoal", "wrack_cove", "shoal_atoll"];
    private enum BakeMode { Bake, Check, Inspect }

    public override void _Initialize() => Callable.From(Run).CallDeferred();

    private void Run()
    {
        try
        {
            Execute();
            Quit();
        }
        catch (Exception failure)
        {
            GD.PushError(failure.ToString());
            Quit(1);
        }
    }

    private void Execute()
    {
        var args = OS.GetCmdlineUserArgs();
        var options = args.Where(arg => arg.StartsWith("--", StringComparison.Ordinal)).ToArray();
        var mode = options switch
        {
            [] => BakeMode.Bake,
            ["--check"] => BakeMode.Check,
            ["--inspect"] => BakeMode.Inspect,
            _ => throw new ArgumentException("Pass at most one of --check or --inspect."),
        };
        var islands = args.Except(options).ToArray();
        if (islands.Any(island => !Islands.Contains(island)))
            throw new ArgumentException($"Pass one or more of {string.Join(", ", Islands)}.");
        foreach (var island in islands.Length > 0 ? islands : Islands)
            ProcessIsland(island, mode);
    }

    private void ProcessIsland(string island, BakeMode mode)
    {
        if (mode == BakeMode.Inspect)
        {
            Inspect(island, IslandHlodTier.Far);
            Inspect(island, IslandHlodTier.Mid);
            return;
        }

        string farPath = StagePath(island, IslandHlodTier.Far);
        string midPath = StagePath(island, IslandHlodTier.Mid);
        var bounds = mode == BakeMode.Bake ? BakePair(island, farPath, midPath) :
            IslandHlodScene.Check(farPath, IslandHlodTier.Far).Merge(IslandHlodScene.Check(midPath, IslandHlodTier.Mid));
        GD.Print(FormattableString.Invariant($"{island} shared AABB {bounds:F5}"));
    }

    private Aabb BakePair(string island, string farPath, string midPath)
    {
        using var far = BuildStage(island, IslandHlodTier.Far);
        using var mid = BuildStage(island, IslandHlodTier.Mid);
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(ScratchRoot));
        string farTemp = ScratchRoot + Path.GetFileName(farPath);
        string midTemp = ScratchRoot + Path.GetFileName(midPath);
        try
        {
            far.Save(farTemp);
            mid.Save(midTemp);
            var farBounds = IslandHlodScene.Check(farTemp, IslandHlodTier.Far);
            var midBounds = IslandHlodScene.Check(midTemp, IslandHlodTier.Mid);
            Publish(farTemp, farPath);
            Publish(midTemp, midPath);
            far.Report(farPath);
            mid.Report(midPath);
            return farBounds.Merge(midBounds);
        }
        finally
        {
            File.Delete(ProjectSettings.GlobalizePath(farTemp));
            File.Delete(ProjectSettings.GlobalizePath(midTemp));
        }
    }

    private IslandHlodScene.Stage BuildStage(string island, IslandHlodTier tier)
    {
        using var source = new IslandHlodSources(Root);
        using var pigments = new IslandHlodPigments();
        float farCell = island == "shoal_atoll" ? 256f : 128f;
        float midCell = island == "shoal_atoll" ? 128f : 64f;
        var batches = new IslandHlodBatches(tier, farCell, midCell);
        StandardMaterial3D marker = null;
        foreach (var section in source.For(island, tier))
        {
            if (island == LegacyWatch && IslandHlodLegacyRelief.TryAddCliff(section, tier, batches, pigments)) continue;
            marker = AddSection(island, tier, section, pigments, batches) ?? marker;
        }
        return IslandHlodScene.Prepare(StagePath(island, tier), tier, batches, marker);
    }

    private static StandardMaterial3D AddSection(string island, IslandHlodTier tier, IslandHlodSelection input,
        IslandHlodPigments pigments, IslandHlodBatches batches)
    {
        StandardMaterial3D marker = null;
        foreach (var surface in IslandHlodMeshSource.Read(input))
        {
            if (island == "kittiwake" && tier == IslandHlodTier.Far && IsLandingFender(surface))
            {
                batches.RecordOmittedFender(surface);
                continue;
            }
            if (IsOmittedAlphaNet(surface))
            {
                continue;
            }
            if (surface.Part == IslandHlodPart.Marker)
                marker = (StandardMaterial3D)surface.Material.Duplicate();
            batches.Add(surface.Part, IslandHlodGeometry.Capture(surface, tier, pigments));
        }
        return marker;
    }

    private void Inspect(string island, IslandHlodTier tier)
    {
        using var source = new IslandHlodSources(Root);
        foreach (var section in source.For(island, tier))
        foreach (var surface in IslandHlodMeshSource.Read(section))
        {
            using var arrays = surface.Arrays;
            string material = surface.Material is ShaderMaterial shader ? shader.Shader.ResourcePath : surface.Material?.ResourceName;
            GD.Print($"{island}/{tier}/{section.Part}/{section.Path}/{surface.Name} ({surface.Material?.GetClass()} {material})");
        }
    }

    private static bool IsLandingFender(IslandHlodSurface surface) =>
        surface.Part == IslandHlodPart.Harbour && surface.Material?.ResourceName == "tire";

    private static bool IsOmittedAlphaNet(IslandHlodSurface surface) =>
        surface.Material is ShaderMaterial { Shader: { } shader } && shader.ResourcePath == ShoalTornNetShader;

    private static string StagePath(string island, IslandHlodTier tier) => $"{AssetRoot}{island}_{tier.ToString().ToLowerInvariant()}.scn";

    private static void Publish(string source, string destination) =>
        File.Move(ProjectSettings.GlobalizePath(source), ProjectSettings.GlobalizePath(destination), overwrite: true);
}
#endif
