using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageContentTest : AsyncSceneTest
{
    private const ulong MaximumLoadMilliseconds = 15_000;
    private const float GroundTolerance = 0.10f;
    private const int LegacyMainCliffOccluderTriangles = 30_282;
    private const int LegacySatelliteCliffOccluderTriangles = 7_587;
    private int HomeInstalledCount => 1 + _chart.Coasts.Count;
    private int RemoteInstalledCount => 2 + _chart.Coasts.Count;
    private readonly VoyageChart _chart = VoyageChart.Load();
    private VoyageStreaming _streamer;
    private Node3D _homeIsland;

    protected override async Task RunTest()
    {
        ValidateChart();
        await CheckFailedRead();
        await CheckAbandonedRead();
        _streamer = AttachStreamer(_chart);
        AttachHomeIsland();
        await SettleAt(_chart.HomeBerth, HomeInstalledCount);
        CheckProxies();
        await CheckInstalledReentry();
        CheckMainLanding();
        await CheckDestination();
        await CheckWarmReturn();
        await CheckInterruptedLegacyInstall();
        await CheckLegacyLanding();
        CheckCacheOrder();
        await CheckSparseSelection();
        GD.Print("Voyage chart passed: read ownership, collision reentry, bounded residency, and walkable landings.");
        Quit();
    }

    private void CheckProxies()
    {
        foreach (var coast in _chart.Coasts.Where(coast => !string.IsNullOrEmpty(coast.Proxy)))
        {
            var proxy = _streamer.GetChildren().OfType<Node3D>().Single(node => node.SceneFilePath == coast.Proxy);
            var geometry = proxy.FindChildren("*", "GeometryInstance3D", true, false).OfType<GeometryInstance3D>().ToArray();
            Require(geometry.Length > 0 && geometry.All(mesh => mesh.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off),
                $"{coast.Id} must draw its proxy without realtime shadows, including imported mesh children.");
            GD.Print($"{coast.Id} proxy: {geometry.Length} geometry instances, 0 shadow casters.");
        }
        var metrics = _streamer.Metrics;
        GD.Print($"Home streaming peaks: stage {metrics.PeakStageMillis:F2} ms, install {metrics.PeakInstallMillis:F2} ms.");
    }

    private VoyageStreaming AttachStreamer(VoyageChart chart)
    {
        var streamer = new VoyageStreaming();
        streamer.Configure(chart);
        Root.AddChild(streamer);
        return streamer;
    }

    private async Task CheckFailedRead()
    {
        string path = $"user://missing-voyage-{Guid.NewGuid():N}.tscn";
        var slot = new VoyageSceneSlot(path, Vector2.Zero, VoyageSceneSlot.Layer.Near);
        slot.Request();
        Require(slot.State == VoyageSceneSlot.Phase.Reading, "The failing threaded read must acquire a claim.");
        var status = await AwaitTerminalLoad(path);
        Require(status == ResourceLoader.ThreadLoadStatus.Failed, $"The missing scene read ended with {status}.");
        slot.Poll();
        Require(slot.State == VoyageSceneSlot.Phase.Failed && slot.Failure.Contains("load: Failed", StringComparison.Ordinal),
            "The scene slot must expose the terminal load failure.");
        Require(ResourceLoader.LoadThreadedGetStatus(path) == ResourceLoader.ThreadLoadStatus.InvalidResource,
            "The failed scene read still holds a threaded load claim.");
    }

    private async Task CheckAbandonedRead()
    {
        var streamer = AttachStreamer(_chart);
        var focus = Xz(_chart.HomeBerth.Land);
        var path = _chart.Coasts.Single(coast => coast.Id == _chart.HomeBerth.Id).CollisionAndTerrain;
        ulong started = Time.GetTicksMsec();
        do
        {
            streamer.Tick(focus, focus, streamHorizon: false);
            if (ResourceLoader.LoadThreadedGetStatus(path) != ResourceLoader.ThreadLoadStatus.InvalidResource) break;
            await ToSignal(this, SignalName.ProcessFrame);
        }
        while (Time.GetTicksMsec() - started < MaximumLoadMilliseconds);
        Require(ResourceLoader.LoadThreadedGetStatus(path) != ResourceLoader.ThreadLoadStatus.InvalidResource,
            "The streamer's threaded load did not start.");
        Require(ResourceLoader.LoadThreadedRequest(path, "PackedScene") == Error.Ok,
            "A second consumer must be able to request the same scene.");
        Root.RemoveChild(streamer);
        streamer.Free();

        var status = await AwaitTerminalLoad(path);
        Require(status == ResourceLoader.ThreadLoadStatus.Loaded && ResourceLoader.LoadThreadedGet(path) is PackedScene,
            "Leaving the tree must preserve a second consumer's claim to the same scene.");
        await ToSignal(this, SignalName.ProcessFrame);
        Require(ResourceLoader.LoadThreadedGetStatus(path) == ResourceLoader.ThreadLoadStatus.InvalidResource,
            "Leaving the tree must collect the streamer's own threaded load.");
    }

    private async Task<ResourceLoader.ThreadLoadStatus> AwaitTerminalLoad(string path)
    {
        ulong started = Time.GetTicksMsec();
        var status = ResourceLoader.LoadThreadedGetStatus(path);
        while (status == ResourceLoader.ThreadLoadStatus.InProgress &&
            Time.GetTicksMsec() - started < MaximumLoadMilliseconds)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            status = ResourceLoader.LoadThreadedGetStatus(path);
        }
        return status;
    }

    private async Task CheckInstalledReentry()
    {
        var focus = Xz(_chart.HomeBerth.Land);
        Root.RemoveChild(_streamer);
        Require(!_streamer.RequiredReady(focus), "A detached streamer must not report collision ready.");
        Root.AddChild(_streamer);
        Require(!_streamer.RequiredReady(focus), "Reattached collision needs one physics step.");
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        Require(_streamer.RequiredReady(focus), "Installed collision must become ready again on reentry.");
    }

    private async Task CheckWarmReturn()
    {
        var destination = _chart.Berths[1];
        int misses = _streamer.Metrics.CacheMisses;
        SetChartOrigin(Vector2.Zero);
        await SettleAt(_chart.HomeBerth, HomeInstalledCount);
        Require(_streamer.GetNodeOrNull<Node3D>("KittiwakeCoast") == null, "Releasing the destination kept its collision.");
        Require(_streamer.GetNode<Node3D>("KittiwakeFar").Visible, "Returning home should restore the distant silhouette.");
        Require(_streamer.Metrics.Cached == 2 && _streamer.Metrics.CacheHits == 1, "Home did not reuse its warm scene.");
        Require(!_streamer.CanEnter(Xz(destination.Land)), "The inactive cache must not make a coastline navigable.");
        const float ReturnOrigin = 2048f;
        SetChartOrigin(new(0, ReturnOrigin));
        await SettleAt(destination, RemoteInstalledCount);
        Require(_streamer.Metrics.CacheHits == 3 && _streamer.Metrics.CacheMisses == misses,
            "Revisiting the destination should reuse its terrain and facilities without another threaded read.");
        CheckHeight(destination.Land - new Vector3(0, 0, ReturnOrigin), GroundTolerance, "warm translated jetty");
    }

    private static void CheckCacheOrder()
    {
        const string Path = "res://world/voyage/island/station_landing.tscn";
        const int Capacity = 2;
        var resource = GD.Load<PackedScene>(Path) ?? throw new InvalidOperationException($"Could not load {Path}.");
        var oldest = new VoyageSceneSlot(Path, new(0, 0), VoyageSceneSlot.Layer.Near);
        var next = new VoyageSceneSlot(Path, new(0, 512), VoyageSceneSlot.Layer.Near);
        var newest = new VoyageSceneSlot(Path, new(0, 1024), VoyageSceneSlot.Layer.Near);
        var cache = new VoyageSceneCache(Capacity);
        cache.Keep(oldest, resource);
        cache.Keep(next, resource);
        Require(cache.TryTake(oldest, out var reused) && reused == resource, "The oldest scene should be reusable before eviction.");
        cache.Keep(oldest, reused);
        cache.Keep(newest, resource);
        Require(cache.Count == Capacity && cache.Evictions == 1, "The inactive cache exceeded its capacity.");
        Require(!cache.TryTake(next, out _) && cache.TryTake(oldest, out _), "The cache must evict the least recently used scene.");
    }

    private async Task CheckSparseSelection()
    {
        _streamer.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        var chart = CreateDenseChart();
        _streamer = AttachStreamer(chart);
        await SettleAt(chart.HomeBerth, 1 + VoyageStreaming.ProxyCapacity);
        var metrics = _streamer.Metrics;
        Require(metrics.TrackedSlots == 1 + VoyageStreaming.ProxyCapacity && metrics.SelectedProxies == VoyageStreaming.ProxyCapacity,
            "The streamer tracked distant near-scenes or exceeded the proxy budget.");
        var distant = Xz(chart.Berths[1].Land);
        Require(!_streamer.CanEnter(distant), "An indexed but unloaded remote shore must stay guarded.");
        var home = Xz(chart.HomeBerth.Land);
        _streamer.Tick(home, home);
        metrics = _streamer.Metrics;
        _streamer.Tick(distant, distant);
        Require(_streamer.Metrics == metrics, "Physics catch-up must spend at most one streaming slice per rendered frame.");
    }

    private VoyageChart CreateDenseChart()
    {
        const int DistanceBetweenIslands = 2600;
        const int GridRadius = 2;
        var home = _chart.Coasts[0];
        var coasts = new List<VoyageCoastDefinition> { home };
        for (int x = -GridRadius; x <= GridRadius; x++)
        for (int z = -GridRadius; z <= GridRadius; z++)
        {
            if (x == 0 && z == 0) continue;
            var center = new Vector2(x, z) * DistanceBetweenIslands;
            coasts.Add(CopyDestination($"island_{x}_{z}", center));
        }
        return new VoyageChart(new VoyageChartDefinition
        {
            Bounds = _chart.Bounds, Coasts = coasts.ToArray(), HomeId = home.Id, DestinationId = coasts[1].Id,
        });
    }

    private VoyageCoastDefinition CopyDestination(string id, Vector2 center)
    {
        var original = _chart.Coasts[1];
        var offset = center - original.Center;
        var shift = new Vector3(offset.X, 0, offset.Y);
        return new VoyageCoastDefinition
        {
            Id = id, Center = center, Shoreline = original.Shoreline, DepthProfile = original.DepthProfile,
            CoastalBounds = new(original.CoastalBounds.Position + offset, original.CoastalBounds.Size),
            CollisionAndTerrain = original.CollisionAndTerrain, Facilities = original.Facilities, Proxy = original.Proxy,
            Landing = original.Landing + shift, Mooring = original.Mooring + shift,
        };
    }

    private void ValidateChart()
    {
        Require(_chart.Bounds.Size == new Vector2(16000, 16000), "Incorrect chart extent.");
        Require(_chart.Shorelines.Length == 8 && _chart.Berths.Count == 6, "Expected WATCH, Kittiwake, LEGACY, and the three crescent shoal islands.");
        Require(VoyageChartIndex.Cell(new(-0.1f, 0)).X == -1, "Negative sectors must floor.");
        Require(float.IsPositiveInfinity(_chart.DestinationDepth(Xz(_chart.HomeBerth.Boat))), "Home must use its own soundings.");
        float approach = _chart.DestinationDepth(Xz(_chart.Berths[1].Boat));
        Require(approach >= 1.5f, $"Destination berth has inadequate charted depth: {approach} m.");
        using var depth = _chart.CreateDestinationDepthTexture();
        Require(depth.GetWidth() == depth.GetHeight(), "Destination soundings should produce a square texture.");
    }

    private async Task CheckLegacyLanding()
    {
        var coast = _chart.Coasts[2];
        var berth = _chart.Berths[2];
        var origin = new Vector2(-1024, 1024);
        Require(coast.Id == "legacy_watch" && coast.Center == new Vector2(-1120, 860),
            "The old twin islands lost their chart location.");
        Require(berth.Land == new Vector3(-1126.2f, 1.45f, 897f) && berth.Boat == new Vector3(-1123.10f, 0, 899.25f),
            "The legacy mooring must clear the widened launch alongside the translated jetty.");
        SetChartOrigin(origin);
        await SettleAt(berth, RemoteInstalledCount);
        var terrain = _streamer.GetNode<Node3D>("LegacyWatchCoast");
        var proxy = _streamer.GetChildren().OfType<Node3D>().Single(child => child.SceneFilePath == coast.Proxy);
        Require(terrain.Visible && !proxy.Visible, "The historic near model must replace its offshore silhouette.");
        var bridge = terrain.GetNode<CoastalRopeBridge>("BasaltIsland/RopeBridge");
        Require(bridge.SampleDeckPosition(0f).IsFinite(), "The legacy bridge must be ready with its coastline.");
        CheckLegacyRendering(terrain);
        CheckHeight(berth.Land - new Vector3(origin.X, 0, origin.Y), GroundTolerance, "translated legacy jetty");
        VerifyLegacySoundings(coast, berth);
        var rebased = origin + Vector2.Right * 1024;
        SetChartOrigin(rebased);
        await ToSignal(this, SignalName.PhysicsFrame);
        CheckLegacyRendering(terrain);
        CheckHeight(berth.Land - new Vector3(rebased.X, 0, rebased.Y), GroundTolerance, "rebased legacy jetty");
        var metrics = _streamer.Metrics;
        GD.Print($"Legacy streaming peaks: stage {metrics.PeakStageMillis:F2} ms, install {metrics.PeakInstallMillis:F2} ms.");
    }

    private void CheckLegacyRendering(Node3D terrain)
    {
        CheckLegacyMaterials(terrain);
        CheckOccluder(terrain, "BasaltIsland/ColumnarBasalt/CliffOccluder", LegacyMainCliffOccluderTriangles);
        CheckOccluder(terrain, "BasaltIsland/Satellite/ShatteredBasalt/CliffOccluder", LegacySatelliteCliffOccluderTriangles);
        var facilities = _streamer.GetNode<Node3D>("LegacyWatchFacilities");
        CheckOccluder(facilities, "LighthouseSite/Lighthouse/Shaft/ShaftOccluder", 568);
        foreach (string path in new[] { "BasaltIsland/CliffShadows", "BasaltIsland/Satellite/CliffShadows" })
            Require(terrain.GetNode<MeshInstance3D>(path).Layers == LegacyWatchCoast.CliffShadowLayer,
                "Each legacy cliff caster needs the same explicit shadow layer.");
        var bounce = facilities.GetNode<OmniLight3D>("LighthouseSite/Quarters/WatchRoom/WatchRoomBounce");
        Require((bounce.ShadowCasterMask & LegacyWatchCoast.CliffShadowLayer) == 0,
            "The enclosed watch-room light must sample its local casters.");
    }

    private static void CheckOccluder(Node3D root, string path, int triangleCount)
    {
        var occluder = root.GetNode<OccluderInstance3D>(path);
        var shape = (ArrayOccluder3D)occluder.Occluder;
        var indices = shape.Indices;
        int vertices = shape.Vertices.Length;
        Require(indices.Length == 3 * triangleCount && indices.All(index => index >= 0 && index < vertices),
            $"{path} must contain {triangleCount} opaque triangles with valid indices, found {indices.Length / 3}.");
        Require(occluder.IsVisibleInTree() && occluder.GlobalTransform.IsEqualApprox(occluder.GetParent<Node3D>().GlobalTransform),
            $"{path} must follow the visible geometry across origin shifts.");
    }

    private static void CheckLegacyMaterials(Node3D terrain)
    {
        var frame = terrain.GlobalTransform.AffineInverse();
        var shelf = terrain.GetNode<MeshInstance3D>("BasaltIsland/Littoral/ContinentalShelf");
        var sediment = (ShaderMaterial)shelf.MaterialOverride;
        var sections = shelf.GetNode("Sections").GetChildren().OfType<MeshInstance3D>().ToArray();
        Require(sections.Length > 1 && sections.All(section => section.MaterialOverride == sediment),
            "The legacy shelf sections must share their coastline material.");
        Require(sediment.GetShaderParameter("coast_from_world").AsTransform3D() == frame,
            "The assembled shelf must use the rebased coastline frame.");
        foreach (var path in new[] { "BasaltIsland/ColumnarBasalt", "BasaltIsland/Satellite/ShatteredBasalt" })
        {
            var basalt = terrain.GetNode<Node3D>(path);
            var rock = basalt.GetChildren().OfType<MeshInstance3D>().ToArray();
            Require(basalt.IsInGroup("sea_reflection_occluder") && rock.Length > 1,
                "Legacy cliff sections must contribute to sea reflection occlusion.");
            foreach (var section in rock)
            {
                var stone = (ShaderMaterial)section.MaterialOverride;
                Require(stone.GetShaderParameter("stone_coast_from_world").AsTransform3D() == frame &&
                    stone.GetShaderParameter("wet_coast_from_world").AsTransform3D() == frame,
                    "Each legacy cliff section must sample the same wet coastline frame.");
            }
        }
    }

    private async Task CheckInterruptedLegacyInstall()
    {
        const string TerrainPath = "LegacyWatchCoast";
        var focus = Xz(_chart.Berths[2].Land);
        ulong started = Time.GetTicksMsec();
        Node3D shell;
        do
        {
            _streamer.Tick(focus, focus);
            shell = _streamer.GetNodeOrNull<Node3D>(TerrainPath);
            if (shell?.HasNode("BasaltIsland/CliffCollision") == true) break;
            await ToSignal(this, SignalName.ProcessFrame);
        }
        while (Time.GetTicksMsec() - started < MaximumLoadMilliseconds);
        Require(shell?.HasNode("BasaltIsland/CliffCollision") == true && !shell.Visible &&
            !_streamer.CanEnter(focus) && !_streamer.RequiredReady(focus),
            "The partially installed old coast escaped its collision and visibility gates.");
        var occluder = shell.GetNode<OccluderInstance3D>("BasaltIsland/ColumnarBasalt/CliffOccluder");
        Require(!occluder.IsVisibleInTree(), "A partly mounted legacy cliff cannot occlude the visible proxy.");
        await CheckLegacySectorBudget(shell, focus);

        await SettleAt(_chart.HomeBerth, HomeInstalledCount);
        Require(!GodotObject.IsInstanceValid(shell) && !GodotObject.IsInstanceValid(occluder),
            "Releasing an incomplete coastline retained its scene shell or occluder.");
    }

    private async Task CheckLegacySectorBudget(Node3D shell, Vector2 focus)
    {
        var cliff = shell.GetNode<VoyageBakedSections>("BasaltIsland/ColumnarBasalt");
        Require(!cliff.GetChildren().OfType<MeshInstance3D>().Any(),
            "The detached coast staging must leave baked mesh sections uninstantiated.");
        ulong started = Time.GetTicksMsec();
        while (Time.GetTicksMsec() - started < MaximumLoadMilliseconds)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            _streamer.Tick(focus, focus);
            int count = cliff.GetChildren().OfType<MeshInstance3D>().Count();
            Require(count <= 1 && !shell.Visible, "A coast slice must install at most one hidden baked mesh section.");
            if (count == 1) return;
        }
        throw new TimeoutException("The old coast never installed its first baked cliff section.");
    }

    private void VerifyLegacySoundings(VoyageCoastDefinition coast, VoyageBerth berth)
    {
        var grid = coast.SoundingsGrid;
        var texel = new Vector2I(111, 194);
        var point = coast.Center + grid.Bounds.Position + ((Vector2)texel + Vector2.One * 0.5f) * grid.CellMeters;
        float expected = Mathf.Lerp(CoastalBathymetry.MinDepthM, CoastalBathymetry.OffshoreDepthM,
            coast.Soundings.GetPixelv(texel).R);
        Require(Mathf.IsEqualApprox(_chart.DepthAt(point), expected), "Legacy soundings did not use the original translated survey.");
        float depth = _chart.DepthAt(Xz(berth.Boat));
        Require(depth > 1.5f, $"The translated legacy berth has inadequate surveyed depth: {depth:F2} m.");
        GD.Print($"Legacy berth charted depth: {depth:F2} m.");
    }

    private void AttachHomeIsland()
    {
        const string island = "res://world/island/window_station/window_island.tscn";
        var scene = GD.Load<PackedScene>(island) ?? throw new InvalidOperationException($"Could not load {island}.");
        _homeIsland = scene.Instantiate<Node3D>();
        Root.AddChild(_homeIsland);
    }

    private void SetChartOrigin(Vector2 origin)
    {
        _streamer.SetOrigin(origin);
        _homeIsland.Position = new(-origin.X, 0f, -origin.Y);
    }

    private async Task SettleAt(VoyageBerth berth, int expectedInstalled)
    {
        var global = Xz(berth.Land);
        ulong started = Time.GetTicksMsec();
        bool settled = false;
        while (Time.GetTicksMsec() - started < MaximumLoadMilliseconds)
        {
            _streamer.Tick(global, global);
            await ToSignal(this, SignalName.ProcessFrame);
            await ToSignal(this, SignalName.PhysicsFrame);
            var metrics = _streamer.Metrics;
            Require(metrics.Reading <= 2, "The streaming read budget was exceeded.");
            Require(metrics.Cached <= VoyageStreaming.NearCacheCapacity, "The inactive cache exceeded the scene budget.");
            bool ready = _streamer.RequiredReady(global) && metrics.Installed >= expectedInstalled && metrics.Reading == 0 && metrics.Prepared == 0;
            if (ready && settled) return;
            settled = ready;
        }
        throw new InvalidOperationException($"Timed out preparing {berth.Id}. {_streamer.BlockedReason(global)}");
    }

    private void CheckMainLanding()
    {
        CheckHeight(_chart.HomeBerth.Land, GroundTolerance, "main jetty");
        var pier = Root.GetNode<Node3D>("BasaltIsland/StationStructures/PortLanding");
        Require(pier.GlobalPosition.DistanceTo(_chart.HomeBerth.Land) < 0.5f,
            "WATCH's charted landing does not meet the permanent timber pier.");
        var inland = new Vector3(-42, 2.3f, 45);
        float deck = GroundHeight(_chart.HomeBerth.Land + Vector3.Up * 2f);
        for (int i = 1; i <= 16; i++)
        {
            var tread = _chart.HomeBerth.Land.Lerp(inland, i / 16f);
            float next = GroundHeight(tread + Vector3.Up * 2f);
            Require(Mathf.Abs(next - deck) < GroundTolerance, $"Timber quay breaks at {tread}.");
            deck = next;
        }
        CheckClearWater(_chart.HomeBerth.Boat);
    }

    private void CheckClearWater(Vector3 berth)
    {
        const float requiredDraft = 1.2f;
        using var query = PhysicsRayQueryParameters3D.Create(berth + Vector3.Up * 2, berth - Vector3.Up * requiredDraft);
        using var hit = Root.World3D.DirectSpaceState.IntersectRay(query);
        Require(hit.Count == 0, "WATCH's launch intersects shallow rock or quay furniture.");
    }

    private async Task CheckDestination()
    {
        var destination = _chart.Berths[1];
        Require(!_streamer.CanEnter(Xz(destination.Land)), "An unloaded coastline was considered navigable.");
        Require(_streamer.CanEnter(new(0, 800)), "Open ocean started a blocking load.");
        await SettleAt(destination, RemoteInstalledCount);
        Require(_streamer.CanEnter(Xz(destination.Land)), "The installed coastline remained blocked.");
        Require(!_streamer.GetNode<Node3D>("KittiwakeFar").Visible, "Near and far destination models must not overlap.");
        CheckHeight(destination.Land, GroundTolerance, "destination jetty");
        CheckWalkingGrade();
        SetChartOrigin(new(0, 1536));
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        CheckHeight(destination.Land - new Vector3(0, 0, 1536), GroundTolerance, "translated destination jetty");
    }

    private void CheckWalkingGrade()
    {
        const int ShoreZ = 1528, LookoutZ = 1622, SamplesPerMeter = 2;
        float last = GroundHeight(new(0, 40, ShoreZ));
        for (int sample = 1; sample <= (LookoutZ - ShoreZ) * SamplesPerMeter; sample++)
        {
            float z = ShoreZ + (float)sample / SamplesPerMeter;
            float ground = GroundHeight(new(0, 40, z));
            Require(Mathf.Abs(ground - last) <= 0.39f, $"Walk to lookout hits a steep grade at {z}: {last} to {ground}.");
            last = ground;
        }
        Require(last >= 20, "The walk should reach the signal house overlook.");
    }

    private void CheckHeight(Vector3 nominal, float tolerance, string label)
    {
        float actual = GroundHeight(nominal + Vector3.Up * 2);
        Require(Mathf.Abs(actual - nominal.Y) < tolerance, $"Unexpected {label} height: {actual} instead of {nominal.Y}.");
    }

    private float GroundHeight(Vector3 above)
    {
        using var query = PhysicsRayQueryParameters3D.Create(above, above - Vector3.Up * 65);
        using var hit = Root.World3D.DirectSpaceState.IntersectRay(query);
        if (hit.Count == 0) throw new InvalidOperationException($"No ground was found beneath {above}.");
        return hit["position"].AsVector3().Y;
    }

    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
