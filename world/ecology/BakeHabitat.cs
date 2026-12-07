using Godot;
using System;
using System.IO;

public partial class BakeHabitat : SceneTree
{
    private enum Products { All, SurfaceMaterials }

    public override void _Initialize() => Callable.From(RunBake).CallDeferred();

    private void RunBake()
    {
        try
        {
            Bake();
            Quit();
        }
        catch (Exception failure)
        {
            GD.PushError(failure.ToString());
            Quit(1);
        }
    }

    private void Bake()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Use Forward+ to persist MultiMesh transforms and custom data.");
        var args = OS.GetCmdlineUserArgs();
        var products = args.Length switch { 1 => Products.All, 2 when args[1] == "--surfaces" => Products.SurfaceMaterials,
            _ => throw new ArgumentException("Pass a HabitatBakePlan path and optionally --surfaces.") };
        var plan = GD.Load<HabitatBakePlan>(args[0]) ?? throw new ArgumentException($"Invalid habitat plan {args[0]}.");
        plan.Validate();
        var root = GD.Load<PackedScene>(plan.SourceScene).Instantiate<Node3D>();
        try { Generate(plan, ReadGeometry(plan, root, Root), products); }
        finally { root.Free(); }
    }

    internal static HabitatGeometry ReadGeometry(HabitatBakePlan plan, Node3D root, Node authoringHost)
    {
        if (root is WatchStation station)
        {
            if (station.Coast.Island is WindowStationIsland island) PrepareWindowIsland(island, authoringHost);
            var horizon = root.GetNode<Horizon>("Weather/Horizon");
            horizon.GetNode<MeshInstance3D>("AbandonedBreakwaters").Mesh = horizon.BuildPillars();
        }
        return new HabitatGeometry(plan, root);
    }

    private static void PrepareWindowIsland(WindowStationIsland island, Node authoringHost)
    {
        if (!authoringHost.IsInsideTree()) throw new InvalidOperationException("The habitat baker requires an active authoring host.");
        var parent = island.GetParent();
        var owner = island.Owner;
        int index = island.GetIndex();
        var skylight = island.GetNode<TerrainSkylight>("TerrainSkylight");
        skylight.Baking = true;
        // Generate the survey meshes through tree entry without starting the station's weather and gameplay.
        island.Owner = null;
        parent.RemoveChild(island);
        authoringHost.AddChild(island);
        authoringHost.RemoveChild(island);
        parent.AddChild(island);
        parent.MoveChild(island, index);
        island.Owner = owner;
        skylight.Baking = false;
    }

    private static void Generate(HabitatBakePlan plan, HabitatGeometry geometry, Products products)
    {
        var grid = new HabitatGrid(geometry, plan.Survey, plan.MeanTideMeters);
        var climate = new HabitatClimate(plan, geometry, grid);
        SaveSurfaces(plan, climate, grid);
        if (products == Products.SurfaceMaterials) return;
        var dressing = new HabitatScatter(plan, grid, climate).Build(geometry);
        try { SaveDressing(plan, dressing); }
        finally { dressing.Free(); }
    }

    private static void SaveSurfaces(HabitatBakePlan plan, HabitatClimate climate, HabitatGrid grid)
    {
        var dir = plan.OutputDirectory;
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(dir));
        SaveDatum(dir, plan, climate.GroundGrid.Bounds);
        SaveReefMaterial(dir, plan, climate.GroundGrid.Bounds);
        Require(climate.Climate.SavePng($"{dir}/climate.png"));
        Require(climate.Ground.SavePng($"{dir}/ground.png"));
        using var seepage = SeepageBake.Measure(grid, climate, plan);
        Require(seepage.SavePng($"{dir}/moss.png"));
        GD.Print($"Baked coastal surface fields to {dir}.");
    }

    private static void SaveDressing(HabitatBakePlan plan, HabitatMotion dressing)
    {
        var dir = plan.OutputDirectory;
        dressing.LivingMaterial.SetShaderParameter("prevailing_wind", plan.PrevailingWind);
        using var packed = new PackedScene();
        Require(packed.Pack(dressing));
        Require(ResourceSaver.Save(packed, $"{dir}/dressing.scn", ResourceSaver.SaverFlags.Compress));
        GD.Print($"Baked {dressing.GetChildCount()} coastal habitat batches to {dir}.");
    }

    private static void SaveDatum(string directory, HabitatBakePlan plan, Rect2 bounds)
    {
        var swell = FftSeaSpectrum.OffshoreSwellHeading(plan.PrevailingWind, 0);
        string[] lines = ["#define HABITAT_DATUM",
            $"const vec2 swell_heading = vec2({Number(swell.X)}, {Number(swell.Y)});",
            $"const float reference_offshore_rise_m = {Number(plan.OffshoreRiseMeters)};",
            $"const float mean_tide_m = {Number(plan.MeanTideMeters)};",
            $"const float tidal_amplitude_m = {Number(plan.TideAmplitudeMeters)};",
            $"const vec4 habitat_ground_bounds = vec4({Number(bounds.Position.X)}, {Number(bounds.Position.Y)}, {Number(bounds.Size.X)}, {Number(bounds.Size.Y)});"];
        File.WriteAllLines(ProjectSettings.GlobalizePath($"{directory}/datum.gdshaderinc"), lines);
    }

    private static string Number(float value) => value.ToString("0.0######", System.Globalization.CultureInfo.InvariantCulture);

    private static void SaveReefMaterial(string dir, HabitatBakePlan plan, Rect2 bounds)
    {
        var swell = FftSeaSpectrum.OffshoreSwellHeading(plan.PrevailingWind, 0);
        // A freshly baked island may not have imported textures until the next editor scan.
        string[] content = ["[gd_resource type=\"ShaderMaterial\" format=3]", "",
            "[ext_resource type=\"Shader\" path=\"res://world/ecology/reef.gdshader\" id=\"shader\"]",
            $"[ext_resource type=\"Texture2D\" path=\"{dir}/climate.png\" id=\"climate\"]",
            $"[ext_resource type=\"Texture2D\" path=\"{dir}/ground.png\" id=\"ground\"]",
            $"[ext_resource type=\"Texture2D\" path=\"{dir}/moss.png\" id=\"moss\"]", "", "[resource]",
            "shader = ExtResource(\"shader\")", "shader_parameter/habitat_climate = ExtResource(\"climate\")",
            "shader_parameter/habitat_ground = ExtResource(\"ground\")", "shader_parameter/habitat_moss = ExtResource(\"moss\")",
            $"shader_parameter/swell_heading = Vector2({Number(swell.X)}, {Number(swell.Y)})",
            $"shader_parameter/mean_tide_m = {Number(plan.MeanTideMeters)}",
            $"shader_parameter/reference_offshore_rise_m = {Number(plan.OffshoreRiseMeters)}",
            $"shader_parameter/tidal_amplitude_m = {Number(plan.TideAmplitudeMeters)}",
            $"shader_parameter/habitat_ground_bounds = Vector4({Number(bounds.Position.X)}, {Number(bounds.Position.Y)}, {Number(bounds.Size.X)}, {Number(bounds.Size.Y)})"];
        File.WriteAllLines(ProjectSettings.GlobalizePath($"{dir}/reef.tres"), content);
    }

    private static void Require(Error result)
    {
        if (result != Error.Ok) throw new IOException($"Failed to save coastal habitat ({result}).");
    }
}
