using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoalIslandsTest : AsyncSceneTest
{
    private static readonly string[] ShoalIds = ["spit_shoal", "wrack_cove", "shoal_atoll"];
    private static readonly string[] ExpectedCallsigns = ["SPIT", "WRACK", "SHOAL"];
    private static readonly int[] ExpectedPines = [0, 1, 2];
    private static readonly int[] MinVegMultiMeshes = [16, 24, 24];
    private static readonly string[] IrradianceShaders =
    [
        "res://world/voyage/shoal_kit/materials/shoal_sand.gdshader",
        "res://world/voyage/shoal_kit/materials/shoal_driftwood.gdshader",
        "res://world/voyage/shoal_kit/materials/shoal_buoy_wreck.gdshader",
        "res://world/voyage/shoal_kit/materials/shoal_debris.gdshader",
        "res://world/voyage/shoal_kit/materials/shoal_rope_timber.gdshader",
        "res://world/voyage/shoal_kit/materials/shoal_torn_net.gdshader",
        "res://world/voyage/legacy_watch/materials/sediment.gdshader",
    ];
    private static readonly StringName SkyDiffuseMeanUniform = "sky_diffuse_l0";
    private static readonly StringName SkyDiffuseStrengthUniform = "sky_diffuse_strength";
    private static readonly StringName SkylightAtlasUniform = "terrain_skylight_atlas";

    private VoyageChart _chart;
    private VoyageStreaming _streamer;
    private SeaCloudShadows _cloudShadows;
    private VoyageIslandContacts _waterlines;

    protected override async Task RunTest()
    {
        ValidateIrradianceShaders();
        _chart = VoyageChart.Load();
        ValidateChartDefinitions();

        _cloudShadows = new SeaCloudShadows { Name = "ShoalTestCloudShadows" };
        Root.AddChild(_cloudShadows);
        _streamer = new VoyageStreaming { Name = "ShoalTestStreaming" };
        Root.AddChild(_streamer);
        _streamer.Configure(_chart);
        _cloudShadows.BindVoyageCoasts(_streamer);
        _waterlines = new VoyageIslandContacts(_chart, _streamer);

        for (int i = 0; i < ShoalIds.Length; i++)
            await ValidateIslandStreaming(ShoalIds[i], ExpectedCallsigns[i], ExpectedPines[i], MinVegMultiMeshes[i]);

        _waterlines.Release();
        _cloudShadows.UnbindVoyageCoasts(_streamer);
        _streamer.QueueFree();
        _cloudShadows.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print("ShoalIslandsTest PASSED for all 3 crescent shoal islands.");
        Quit();
    }

    private static void ValidateIrradianceShaders()
    {
        foreach (string path in IrradianceShaders)
        {
            var shader = GD.Load<Shader>(path) ?? throw new InvalidOperationException($"Missing shader {path}.");
            Require(!shader.Code.Contains("ambient_light_disabled", StringComparison.Ordinal),
                $"{path} must not set ambient_light_disabled because Godot skips IRRADIANCE when ambient light is disabled.");
        }
    }

    private void ValidateChartDefinitions()
    {
        for (int i = 0; i < ShoalIds.Length; i++)
        {
            string id = ShoalIds[i];
            var coast = _chart.Coasts.SingleOrDefault(c => c.Id == id)
                ?? throw new InvalidOperationException($"Missing shoal island '{id}' in north_reach.tres.");
            Require(coast.BeaconCallsign == ExpectedCallsigns[i],
                $"Expected callsign {ExpectedCallsigns[i]} for {id}, got {coast.BeaconCallsign}.");
            Require(coast.Soundings != null && coast.SoundingsGrid != null,
                $"Crescent island {id} must use surveyed RGBAh soundings.");
            Require(coast.VisualLod != null && !string.IsNullOrEmpty(coast.Proxy),
                $"Crescent island {id} must declare Far/Mid HLOD.");

            float mooringDepth = _chart.DepthAt(new Vector2(coast.Mooring.X, coast.Mooring.Z));
            Require(mooringDepth >= 3.0f && mooringDepth <= 8.0f,
                $"{id} mooring depth must safely clear low tide: got {mooringDepth:F2} m.");
            Require(coast.Landing.Y >= 0.95f,
                $"{id} landing must sit above +0.9 m high tide: got {coast.Landing.Y:F2} m.");

            // Verify non-convex bathymetry has shallow shore near landing and deeper water near mooring.
            float landingDepth = _chart.DepthAt(new Vector2(coast.Landing.X, coast.Landing.Z));
            Require(landingDepth < 0f, $"{id} landing sounding should be above MSL, got depth {landingDepth:F2} m.");
            ValidateOffshorePerimeter(id, coast);
            GD.Print($"  [Chart OK] {id} ({coast.BeaconCallsign}) center={coast.Center} mooringDepth={mooringDepth:F2}m landingY={coast.Landing.Y:F2}m");
        }
    }

    private async Task ValidateIslandStreaming(string id, string callsign, int expectedPines, int minVegMultiMeshes)
    {
        var coast = _chart.Coasts.Single(c => c.Id == id);
        var origin = new Vector2(Mathf.Round(coast.Center.X / 1024f) * 1024f, Mathf.Round(coast.Center.Y / 1024f) * 1024f);
        _streamer.SetOrigin(origin);

        var focus = new Vector2(coast.Landing.X, coast.Landing.Z);
        _cloudShadows.ApplySkyDiffuse(new(0.18f, 0.24f, 0.30f), Vector3.Zero, Vector3.Zero, Vector3.Zero, 0.45f);
        ulong started = Time.GetTicksMsec();
        int ticks = 0;
        while (!_streamer.RequiredReady(focus))
        {
            _streamer.Tick(focus, focus, streamHorizon: true);
            await ToSignal(this, SignalName.ProcessFrame);
            await ToSignal(this, SignalName.PhysicsFrame);
            ticks++;
            if (Time.GetTicksMsec() - started > 20_000)
                throw new TimeoutException($"Timed out streaming shoal island {id}: {_streamer.BlockedReason(focus)}");
        }
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);

        var scene = _streamer.GetChildren().OfType<ShoalIslandCoast>()
            .SingleOrDefault(node => node.SceneFilePath == coast.CollisionAndTerrain)
            ?? throw new InvalidOperationException($"Streamed scene for {id} not found or not ShoalIslandCoast.");

        Require(scene.Visible, $"{id} near scene must be visible once ready.");
        await ValidateShorePublication(coast, focus);

        // Verify terrain skylight data is bound and stays synced with live SeaCloudShadows updates.
        var skylight = scene.GetNode<TerrainSkylight>("TerrainSkylight");
        Require(skylight.Data?.VisibilityAtlas != null, $"{id} TerrainSkylight must have baked atlas.");

        // Verify terrain sections, deep abyssal skirt, wreckage sections, micro debris, dune vegetation, sound markers, gull perches.
        var terrainMeshes = scene.GetNode("TerrainSections").FindChildren("*", "MeshInstance3D", true, false);
        var skirtMesh = scene.GetNodeOrNull<MeshInstance3D>("DeepShelfSkirt")
            ?? throw new InvalidOperationException($"{id} is missing its DeepShelfSkirt mesh.");
        ValidateDeepShelfSkirt(id, coast, skirtMesh);
        VerifyLiveSkyDiffuseSync(id, terrainMeshes, skylight.Data.VisibilityAtlas, skirtMesh);
        var wreckMeshes = scene.GetNode("WreckageSections").FindChildren("*", "MeshInstance3D", true, false);
        var microMeshes = scene.GetNode("StrandlineMicro").FindChildren("*", "MultiMeshInstance3D", true, false);
        var vegRoot = scene.GetNode("DuneVegetation");
        var vegMeshes = vegRoot.FindChildren("*", "MultiMeshInstance3D", true, false);
        var pinesNode = vegRoot.GetNodeOrNull("DunePines");
        int pineCount = pinesNode?.GetChildCount() ?? 0;
        var soundMarkers = scene.GetNode("SoundMarkers").GetChildren();
        var gullPerches = scene.GetNode("GullPerches").GetChildren();

        Require(terrainMeshes.Count == 16, $"{id} expected all 16 terrain sections without corner cutouts, got {terrainMeshes.Count}.");
        Require(wreckMeshes.Count >= 8 && wreckMeshes.Count <= 20, $"{id} wreckage draw calls out of budget: {wreckMeshes.Count}.");
        Require(microMeshes.Count >= 4, $"{id} expected chunked micro debris MultiMeshes.");
        Require(vegMeshes.Count >= minVegMultiMeshes, $"{id} expected >= {minVegMultiMeshes} dune vegetation MultiMeshes, got {vegMeshes.Count}.");
        Require(pineCount == expectedPines, $"{id} expected {expectedPines} stunted salt pine(s), got {pineCount}.");
        Require(soundMarkers.Count >= 4, $"{id} expected coastal sound markers.");
        Require(gullPerches.Count >= 8, $"{id} expected gull perches, got {gullPerches.Count}.");

        // Verify LODs exist on terrain & wreckage.
        int terrainLods = 0;
        foreach (MeshInstance3D m in terrainMeshes)
            if (m.Mesh is ArrayMesh am && RenderingServer.MeshGetSurface(am.GetRid(), 0).ContainsKey("lods"))
                terrainLods++;
        Require(terrainLods > 0, $"{id} terrain sections must carry generated LODs.");

        // Verify physics landing hit within 0.20 m.
        var localLanding = coast.Landing - new Vector3(origin.X, 0f, origin.Y);
        var ray = PhysicsRayQueryParameters3D.Create(localLanding + Vector3.Up * 6f, localLanding + Vector3.Down * 6f);
        var hit = Root.World3D.DirectSpaceState.IntersectRay(ray);
        Require(hit.Count > 0, $"{id} missing walkable terrain collision at landing {localLanding}.");
        float hitY = hit["position"].AsVector3().Y;
        Require(Mathf.Abs(hitY - coast.Landing.Y) <= 0.25f,
            $"{id} landing collision Y mismatch: ray={hitY:F2} vs charted={coast.Landing.Y:F2}.");

        // Verify live tide uniform preview + horn startle without exceptions.
        scene.ApplyTideForPreview(-0.9f);
        scene.ApplyTideForPreview(0.9f);
        var gulls = scene.GetNode<ShoalGulls>("GullColony");
        gulls.StartleNearHorn(scene.GlobalPosition);

        // Verify origin rebase keeps collision intact.
        var rebased = origin + new Vector2(1024f, 0f);
        _streamer.SetOrigin(rebased);
        await ToSignal(this, SignalName.PhysicsFrame);
        var rebasedLanding = coast.Landing - new Vector3(rebased.X, 0f, rebased.Y);
        var hit2 = Root.World3D.DirectSpaceState.IntersectRay(
            PhysicsRayQueryParameters3D.Create(rebasedLanding + Vector3.Up * 6f, rebasedLanding + Vector3.Down * 6f));
        Require(hit2.Count > 0, $"{id} lost terrain collision after origin rebase.");

        // Verify clean release when sailing far away (incremental retirement spreads branch disposal across frames).
        var farAway = coast.Center + new Vector2(1400f, 1400f);
        bool stillLoaded = true;
        for (int i = 0; i < 160 && stillLoaded; i++)
        {
            _streamer.Tick(farAway, farAway, streamHorizon: true);
            await ToSignal(this, SignalName.ProcessFrame);
            stillLoaded = _streamer.GetChildren().OfType<ShoalIslandCoast>()
                .Any(node => node.SceneFilePath == coast.CollisionAndTerrain);
        }
        Require(!stillLoaded, $"{id} failed to unload after sailing > 640 m away.");
        Require(_waterlines.ForObserver(farAway, 0.75f, 160f) == null, $"{id} retained a distant impact contour.");

        GD.Print($"  [Stream OK] {id} ({callsign}): sections={terrainMeshes.Count}, wreckDraws={wreckMeshes.Count}, micro={microMeshes.Count}, veg={vegMeshes.Count}, pines={pineCount}, perches={gullPerches.Count}, hitY={hitY:F2}m, ticks={ticks}");
    }

    private async Task ValidateShorePublication(VoyageCoastDefinition coast, Vector2 chartPoint)
    {
        ulong started = Time.GetTicksMsec();
        VoyageIslandContacts.Survey survey;
        while ((survey = _waterlines.ForObserver(chartPoint, 0.75f, 160f)) == null)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            if (Time.GetTicksMsec() - started > 5_000)
                throw new TimeoutException($"{coast.Id} never published its near-shore contacts.");
        }
        Require(survey.Waterline.Center == coast.Center && survey.Contacts.Length > 20,
            $"{coast.Id} published an empty or unrelated contact survey after rebase.");
    }

    private static void ValidateOffshorePerimeter(string id, VoyageCoastDefinition coast)
    {
        var img = coast.Soundings;
        int w = img.GetWidth(), h = img.GetHeight();
        for (int i = 0; i < w; i += 8)
        {
            Require(img.GetPixel(i, 0).R >= 0.995f && img.GetPixel(i, h - 1).R >= 0.995f,
                $"{id} soundings north/south perimeter must reach full offshore depth before the shelf edge.");
        }
        for (int j = 0; j < h; j += 8)
        {
            Require(img.GetPixel(0, j).R >= 0.995f && img.GetPixel(w - 1, j).R >= 0.995f,
                $"{id} soundings west/east perimeter must reach full offshore depth before the shelf edge.");
        }
    }

    private static void ValidateDeepShelfSkirt(string id, VoyageCoastDefinition coast, MeshInstance3D skirt)
    {
        Require(skirt.Mesh != null, $"{id} DeepShelfSkirt is missing mesh geometry.");
        Require(skirt.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off,
            $"{id} DeepShelfSkirt must disable shadow casting.");
        Require(skirt.GIMode == GeometryInstance3D.GIModeEnum.Disabled,
            $"{id} DeepShelfSkirt must disable GI.");
        var aabb = skirt.Mesh.GetAabb();
        float halfSpan = coast.CoastalBounds.Size.X * 0.5f;
        Require(aabb.Position.Y <= -150f,
            $"{id} DeepShelfSkirt must descend below -150 m into the abyss, got {aabb.Position.Y:F1} m.");
        Require(aabb.Size.X > halfSpan * 2f + 160f && aabb.Size.Z > halfSpan * 2f + 160f,
            $"{id} DeepShelfSkirt must extend well beyond CoastalBounds ({coast.CoastalBounds.Size.X:F0} m), got {aabb.Size.X:F0}x{aabb.Size.Z:F0} m.");
    }

    private void VerifyLiveSkyDiffuseSync(string id, Godot.Collections.Array<Node> terrainMeshes,
        Texture2D expectedAtlas, MeshInstance3D skirtMesh)
    {
        var updatedMean = new Vector3(0.72f, 0.84f, 0.96f);
        const float updatedStrength = 0.88f;
        _cloudShadows.ApplySkyDiffuse(updatedMean, Vector3.Zero, Vector3.Zero, Vector3.Zero, updatedStrength);
        foreach (MeshInstance3D mesh in terrainMeshes)
        {
            var mat = mesh.MaterialOverride as ShaderMaterial
                ?? throw new InvalidOperationException($"{id} terrain {mesh.Name} is missing its ShaderMaterial override.");
            using var atlas = mat.GetShaderParameter(SkylightAtlasUniform);
            Require(atlas.AsGodotObject() == expectedAtlas, $"{id} terrain {mesh.Name} lost its skylight atlas binding.");
            using var mean = mat.GetShaderParameter(SkyDiffuseMeanUniform);
            Require(mean.VariantType == Variant.Type.Vector3 && mean.AsVector3().IsEqualApprox(updatedMean),
                $"{id} terrain {mesh.Name} did not receive live sky_diffuse_l0 updates after TerrainSkylight binding.");
            using var strength = mat.GetShaderParameter(SkyDiffuseStrengthUniform);
            Require(strength.VariantType == Variant.Type.Float && Mathf.IsEqualApprox(strength.AsSingle(), updatedStrength),
                $"{id} terrain {mesh.Name} did not receive live sky_diffuse_strength updates after TerrainSkylight binding.");
        }
        var skirtMat = skirtMesh.MaterialOverride as ShaderMaterial
            ?? throw new InvalidOperationException($"{id} DeepShelfSkirt is missing its ShaderMaterial override.");
        using var skirtMean = skirtMat.GetShaderParameter(SkyDiffuseMeanUniform);
        Require(skirtMean.VariantType == Variant.Type.Vector3 && skirtMean.AsVector3().IsEqualApprox(updatedMean),
            $"{id} DeepShelfSkirt did not receive live sky_diffuse_l0 updates.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
