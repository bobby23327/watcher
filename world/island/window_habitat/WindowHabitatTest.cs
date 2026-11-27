using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WindowHabitatTest : AsyncSceneTest
{
    private const string ScenePath = "res://world/island/window_habitat/window_habitat.tscn";
    private const string DefaultRockPath = "res://prototypes/twin_review/erosion/window.glb";
    private const uint BedrockLayer = 2048;
    private const float ProbeReach = 0.32f;

    protected override async Task RunTest()
    {
        var plants = GD.Load<PackedScene>(ScenePath).Instantiate<Node3D>();
        Root.AddChild(plants);
        var args = OS.GetCmdlineUserArgs();
        var stone = LoadBedrock(args.Length == 0 ? DefaultRockPath : args[0]);
        Root.AddChild(stone);
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        int count = CheckPlantRoots(plants);
        int seats = CheckPerches(plants);
        CheckFootprints(plants);
        CheckMovingAir(plants);
        CheckRain(plants);
        GD.Print($"WINDOW_HABITAT PASS rooted_plants={count} real_ledges={seats} wind=18m/s wet_ground=true footprints=true");
        Quit();
    }

    private static Node3D LoadBedrock(string path)
    {
        using var loader = new GltfDocument();
        using var state = new GltfState();
        var result = loader.AppendFromFile(ProjectSettings.GlobalizePath(path), state);
        if (result != Error.Ok) throw new InvalidOperationException($"Failed to load eroded rock {path}: {result}");
        var root = (Node3D)loader.GenerateScene(state);
        foreach (var rock in root.FindChildren("*","MeshInstance3D",true,false).Cast<MeshInstance3D>())
        {
            var body = new StaticBody3D { CollisionLayer = BedrockLayer, CollisionMask = 0 };
            rock.AddChild(body);
            body.AddChild(new CollisionShape3D { Shape = rock.Mesh.CreateTrimeshShape() });
        }
        return root;
    }

    private static void CheckRockUnder(Node3D node, Vector3 rootPosition, float tolerance)
    {
        using var ray = PhysicsRayQueryParameters3D.Create(rootPosition+Vector3.Up*ProbeReach,
            rootPosition-Vector3.Up*ProbeReach, BedrockLayer);
        using var hit = node.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        if (hit.Count == 0 || Math.Abs(hit["position"].AsVector3().Y-rootPosition.Y)>tolerance)
            throw new InvalidOperationException($"Floating {node.Name} at {rootPosition}");
    }

    private static int CheckPlantRoots(Node3D root)
    {
        int samples = 0;
        foreach (var patch in root.FindChildren("*","MultiMeshInstance3D",true,false).Cast<MultiMeshInstance3D>())
            for (int i = 0; i < patch.Multimesh.InstanceCount; ++i)
            {
                CheckRockUnder(patch,patch.ToGlobal(patch.Multimesh.GetInstanceTransform(i).Origin),0.08f);
                ++samples;
            }
        var trees = root.GetNode("PineSites").GetChildren().Cast<Node3D>().ToArray();
        foreach (var tree in trees) CheckRockUnder(tree,tree.GlobalPosition,0.13f);
        if (samples < 500 || trees.Length != 3) throw new InvalidOperationException("Incomplete coastal vegetation.");
        return samples+trees.Length;
    }

    private static int CheckPerches(Node3D root)
    {
        int count = 0;
        foreach (var ledge in root.FindChildren("*","",true,false).OfType<GullPerchSource>())
        {
            var surface = ledge.Surface ?? throw new InvalidOperationException("Unbound gull rock.");
            var faces = ((ConcavePolygonShape3D)surface.Shape).Data;
            if (faces.Length < 12) throw new InvalidOperationException("A gull colony needs multiple ledges.");
            for (int i=0; i<faces.Length; i+=3)
            {
                var foot = surface.ToGlobal((faces[i]+faces[i+1]+faces[i+2])/3);
                CheckRockUnder(surface,foot,0.045f);
                count++;
            }
        }
        if (count == 0) throw new InvalidOperationException("Missing rocky perches.");
        return count;
    }

    private static void CheckFootprints(Node3D root)
    {
        var peat = root.GetNode<TurfFootprints>("RootMats/Peat/Footprints");
        var faces = peat.SurfaceMesh.Mesh.GetFaces();
        var center = (faces[0]+faces[1]+faces[2])/3;
        if (!peat.TryProject(center,out var mark) || center.DistanceTo(mark)>0.03f)
            throw new InvalidOperationException("Turf footprint could not project onto its real rooting mat.");
    }

    private static void CheckMovingAir(Node3D root)
    {
        var gale = new HorizontalWind(270,HorizontalWind.GaleSpeed);
        foreach (var patch in root.FindChildren("*","",true,false).OfType<WindowGrowthPatch>())
        {
            patch.SetWind(gale);
            foreach (var plant in patch.GetChildren().OfType<GeometryInstance3D>())
                if (!Mathf.IsEqualApprox(plant.GetInstanceShaderParameter("wind_speed_mps").AsSingle(),gale.Speed))
                    throw new InvalidOperationException($"Plant missed local wind: {plant.GetPath()}");
        }
    }

    private static void CheckRain(Node3D root)
    {
        var profile = GD.Load<RainSurfaceProfile>("res://world/weather/rain_surfaces/island_rain_profile.tres");
        var receivers = new RainReceivers(profile);
        var surfaces = root.FindChildren("*","GeometryInstance3D",true,false).Cast<GeometryInstance3D>().ToArray();
        foreach (var surface in surfaces) receivers.Register(surface);
        var squall = new AirConditions(270,18,42);
        var water = new RainWater();
        water.Advance(squall,45);
        receivers.Advance(squall,45,new RainWater(),water,null);
        foreach (var surface in surfaces)
            if (surface.GetInstanceShaderParameter("rain_ground").AsVector2().X<=0.01f)
                throw new InvalidOperationException($"Plant missed surface wetting: {surface.GetPath()}");
        receivers.Clear();
    }
}
