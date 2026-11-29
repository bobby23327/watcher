using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed partial class VoyageBuoyVisuals
{
    private const float WeakCurrent = 0.045f;
    private const double FlashSeconds = 0.31;
    private const double SecondFlashSeconds = 0.68;
    private static readonly Color Steel = new(0.10f, 0.13f, 0.13f);
    private static readonly Color Brass = new(0.45f, 0.33f, 0.18f);
    private static readonly Color Oxide = new(0.37f, 0.16f, 0.075f);
    private readonly VoyageBuoyPlacement _placement;
    private readonly MeshInstance3D[] _details;
    private readonly Node3D _proxy;
    private readonly Node3D _flowVane;
    private readonly Node3D _lockerLid;
    private readonly Node3D _clapper;
    private readonly VoyageBuoyChain _chain;
    private readonly StandardMaterial3D _lamp;
    private readonly MeshInstance3D _halo;
    private readonly float _phase;
    private readonly float _list;
    private readonly float _draft;
    private bool? _wasDetailed;
    private bool _lampLit;

    internal VoyageBuoyVisuals(AnimatableBody3D body, VoyageBuoyPlacement placement)
    {
        _placement = placement;
        var random = new Random(placement.VariantSeed);
        _phase = Pick(random, 0f, placement.FlashPeriod);
        _list = Mathf.DegToRad(Pick(random, -2.2f, 2.2f));
        _draft = Pick(random, -0.035f, 0.035f);
        if (placement.Kind == VoyageBuoyKind.BellLight)
        {
            _clapper = body.GetNode<Node3D>("Clapper");
            (_lamp, _halo) = PrepareLens(body, placement.SignalColor);
        }
        else if (placement.Kind == VoyageBuoyKind.WhistleSpar) _flowVane = body.GetNode<Node3D>("FlowVane");
        else _lockerLid = body.GetNode<Node3D>("LockerLid");
        ApplyVariation(body, random);
        _chain = new VoyageBuoyChain(body);
        _details = ModelMeshes(body)
            .Where(mesh => mesh != _halo && mesh.Name != "Lamp").ToArray();
        _proxy = CreateProxy(placement);
        body.AddChild(_proxy);
        Present(0, detailed: false);
    }

    internal void Present(double time, bool detailed)
    {
        if (_wasDetailed != detailed)
        {
            foreach (var detail in _details) detail.Visible = detailed;
            _proxy.Visible = !detailed;
            _wasDetailed = detailed;
        }
        if (_lamp == null) return;
        double phase = (time + _phase) % _placement.FlashPeriod;
        bool lit = phase < FlashSeconds || (_placement.FlashCount > 1 &&
            phase >= SecondFlashSeconds && phase < SecondFlashSeconds + FlashSeconds);
        if (_lampLit == lit) return;
        _lampLit = lit;
        _lamp.EmissionEnabled = lit;
        _halo.Visible = lit;
    }

    internal Transform3D Trim(Transform3D pose) => new(pose.Basis * new Basis(Vector3.Back, _list),
        pose.Origin + Vector3.Up * _draft);

    internal void PresentWater(Vector2 current, float elapsed)
    {
        if (_flowVane == null) return;
        bool weak = current.LengthSquared() < WeakCurrent * WeakCurrent;
        float yaw = weak ? 0f : Mathf.Atan2(-current.X, -current.Y) - _placement.Heading;
        float blend = elapsed > 0f ? 1f - Mathf.Exp(-3.7f * elapsed) : 1f;
        var angle = _flowVane.Rotation;
        _flowVane.Rotation = new(Mathf.Lerp(angle.X, weak ? 0.5f : 0f, blend),
            Mathf.LerpAngle(angle.Y, yaw, blend), angle.Z);
    }

    internal void PresentChain(Vector3 anchor, bool detailed) => _chain.MoveToward(anchor, detailed);

    internal void PresentClapper(float angle)
    {
        if (_clapper != null) _clapper.Rotation = new(0f, 0f, angle);
    }

    internal void OpenLocker()
    {
        if (_lockerLid == null) throw new InvalidOperationException("A mooring buoy must have a hinged locker.");
        _lockerLid.Rotation = new Vector3(1.22f, 0, 0);
    }

    internal Vector3 LockerPosition => _lockerLid.GlobalPosition;

    private void ApplyVariation(AnimatableBody3D body, Random random)
    {
        if (_placement.Kind == VoyageBuoyKind.WhistleSpar) VarySpar(body, random);
        if (_placement.Kind == VoyageBuoyKind.MooringDrum) VaryDrum(body, random);
        if (_placement.Kind == VoyageBuoyKind.BellLight) VaryTower(body, random);
        foreach (var mesh in ModelMeshes(body))
        {
            if (mesh.IsInGroup("voyage_buoy_paint")) WeatherPaint(mesh, _placement.SignalColor, random);
            if (mesh.IsInGroup("voyage_buoy_drum_paint") || mesh.Name == "FloatAndPressureTube" ||
                mesh.Name == "ShaftAndWhistle") WeatherPaint(mesh, null, random);
            if (mesh.IsInGroup("voyage_buoy_reflector")) mesh.MaterialOverride = Reflector(mesh);
            if (mesh.IsInGroup("voyage_buoy_tire")) WeatherRubber(mesh, random);
        }
        AddNumber(body, _placement);
        AddFouling(body, _placement.Kind, random);
    }

    private static IEnumerable<MeshInstance3D> ModelMeshes(Node root)
    {
        for (int index = 0; index < root.GetChildCount(); index++)
        {
            var child = root.GetChild(index);
            if (child is MeshInstance3D mesh) yield return mesh;
            foreach (var descendant in ModelMeshes(child)) yield return descendant;
        }
    }

    private static void VaryTower(AnimatableBody3D body, Random random)
    {
        Node3D tower = body.GetNode<Node3D>("Tower");
        var corners = Enumerable.Range(0, tower.GetChildCount()).Select(index => tower.GetChild(index)).OfType<Node3D>()
            .Where(part => part.IsInGroup("voyage_buoy_tower_corner")).ToArray();
        if (corners.Length != 3) throw new InvalidOperationException("The base bell tower requires three corner modules.");
        if (random.Next(2) != 0) return;
        tower.GetNode<MeshInstance3D>("Braces").Free();
        var fourth = (Node3D)corners[0].Duplicate();
        tower.AddChild(fourth);
        Node3D[] fourCorners = [.. corners, fourth];
        for (int corner = 0; corner < fourCorners.Length; corner++)
        {
            float yaw = corner * Mathf.Pi / 2f;
            fourCorners[corner].Rotation = new(0, yaw, 0);
            AddTowerBrace(tower, yaw);
        }
    }

    private static void AddTowerBrace(Node3D tower, float yaw)
    {
        var turn = new Basis(Vector3.Up, yaw);
        var start = turn * new Vector3(0.65f, 0.69f, 0);
        var end = turn * new Vector3(0, 1.84f, -0.48f);
        var direction = end - start;
        tower.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.047f, 0.042f, direction.Length()) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Steel, Roughness = 0.84f, Metallic = 0.31f },
            Transform = new Transform3D(Basis.LookingAt(direction.Normalized(), Vector3.Up), (start + end) / 2f)
        });
    }

    private static void VarySpar(AnimatableBody3D body, Random random)
    {
        var mast = body.GetNode<Node3D>("SparUpper");
        float height = Pick(random, 0.92f, 1.08f);
        mast.Scale = new(1f, height, 1f);
        var flag = body.GetNode<Node3D>("Flag");
        flag.Position *= new Vector3(1f, height, 1f);
        flag.Scale = new(Pick(random, 0.64f, 1f), Pick(random, 0.72f, 1f), 1f);
        flag.Rotation = new(0f, Pick(random, -0.26f, 0.26f), Pick(random, -0.12f, 0.12f));
    }

    private static void VaryDrum(AnimatableBody3D body, Random random)
    {
        var scrap = body.GetNode<Node3D>("RopeScrap");
        scrap.Visible = random.Next(3) == 0;
        scrap.Rotation += new Vector3(0f, Pick(random, -0.3f, 0.3f), 0f);
    }

    private static void WeatherPaint(MeshInstance3D mesh, Color? routeColor, Random random)
    {
        var shader = GD.Load<Shader>("res://game/voyage/buoys/weathered_buoy.gdshader");
        var salt = GD.Load<Texture2D>("res://world/harbour/materials/salt.png");
        float seed = Pick(random, 0f, 700f);
        float wear = Pick(random, 0.53f, 0.73f);
        for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
        {
            var original = BaseFinish(mesh, surface);
            var paint = new ShaderMaterial { Shader = shader };
            paint.SetShaderParameter("paint_color", routeColor ?? original.AlbedoColor);
            paint.SetShaderParameter("authored_metallic", original.Metallic);
            paint.SetShaderParameter("authored_roughness", original.Roughness);
            paint.SetShaderParameter("wear_seed", seed);
            paint.SetShaderParameter("wear", wear);
            paint.SetShaderParameter("salt_grain", salt);
            if (original.AlbedoTexture != null)
            {
                paint.SetShaderParameter("surface_grain", original.AlbedoTexture);
                paint.SetShaderParameter("has_surface_grain", true);
            }
            mesh.SetSurfaceOverrideMaterial(surface, paint);
        }
    }

    private static ShaderMaterial Reflector(MeshInstance3D strips)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://game/voyage/buoys/buoy_reflector.gdshader") };
        material.SetShaderParameter("weathered_reflector", BaseFinish(strips, 0).AlbedoTexture);
        return material;
    }

    private static void WeatherRubber(MeshInstance3D mesh, Random random)
    {
        for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
        {
            var rubber = (StandardMaterial3D)BaseFinish(mesh, surface).Duplicate();
            rubber.AlbedoColor = rubber.AlbedoColor.Lightened(Pick(random, 0.015f, 0.085f));
            rubber.Roughness = Mathf.Clamp(rubber.Roughness + Pick(random, -0.12f, 0.095f), 0f, 1f);
            mesh.SetSurfaceOverrideMaterial(surface, rubber);
        }
    }

    private static StandardMaterial3D BaseFinish(MeshInstance3D mesh, int surface) =>
        mesh.GetActiveMaterial(surface) as StandardMaterial3D ??
        throw new InvalidOperationException($"Buoy surface {mesh.Name}/{surface} requires a standard finish.");

    private static (StandardMaterial3D Lamp, MeshInstance3D Halo) PrepareLens(AnimatableBody3D body, Color color)
    {
        var lens = body.GetNode<MeshInstance3D>("Lamp");
        var original = lens.GetActiveMaterial(0) as StandardMaterial3D ??
            throw new InvalidOperationException("The route light lens needs a standard material.");
        var lamp = (StandardMaterial3D)original.Duplicate();
        lamp.AlbedoColor = color.Darkened(0.35f);
        lamp.Emission = color;
        lamp.EmissionEnergyMultiplier = 5f;
        lamp.EmissionEnabled = false;
        lens.MaterialOverride = lamp;
        var glow = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/harbour/halo.gdshader") };
        glow.SetShaderParameter("halo_color", new Color(color.R, color.G, color.B, 0.64f));
        var halo = new MeshInstance3D
        {
            Name = "RouteMistHalo", Mesh = new QuadMesh { Size = new(3.8f, 3.8f) },
            MaterialOverride = glow, Position = lens.Position, Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        body.AddChild(halo);
        return (lamp, halo);
    }

    private static void AddNumber(AnimatableBody3D body, VoyageBuoyPlacement placement)
    {
        (float height, float radius, float scale, Vector3 size) = placement.Kind switch
        {
            VoyageBuoyKind.BellLight => (0.34f, 1.10f, 0.0039f, new Vector3(0.83f, 0.16f, 0.048f)),
            VoyageBuoyKind.WhistleSpar => (1.45f, 0.081f, 0.0012f, new Vector3(0.19f, 0.115f, 0.030f)),
            _ => (0.40f, 1.34f, 0.0043f, new Vector3(0.86f, 0.17f, 0.048f))
        };
        var plate = new BoxMesh { Size = size };
        var enamel = new StandardMaterial3D { AlbedoColor = Steel.Darkened(0.30f), Roughness = 0.84f, Metallic = 0.25f };
        string text = placement.Kind == VoyageBuoyKind.WhistleSpar ? placement.Label.Replace(' ', '\n') : placement.Label;
        for (int side = -1; side <= 1; side += 2)
        {
            var panel = new MeshInstance3D
            {
                Position = new(0, height, radius * side), Rotation = new(0, side < 0 ? Mathf.Pi : 0f, 0),
                Mesh = plate, MaterialOverride = enamel, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            body.AddChild(panel);
            panel.AddChild(new Label3D
            {
                Text = text, Position = new(0, 0, size.Z * 0.5f + 0.002f), PixelSize = scale, FontSize = 38, OutlineSize = 0,
                Modulate = new Color(0.87f, 0.83f, 0.70f), Shaded = true, VisibilityRangeEnd = 125f
            });
        }
    }

    private static void AddFouling(AnimatableBody3D body, VoyageBuoyKind kind, Random random)
    {
        float radius = kind switch { VoyageBuoyKind.WhistleSpar => 0.215f, VoyageBuoyKind.MooringDrum => 1.29f, _ => 1.0f };
        int count = random.Next(6, 13);
        var shells = new StandardMaterial3D { AlbedoColor = new Color(0.43f, 0.40f, 0.31f), Roughness = 0.9f };
        var weed = new StandardMaterial3D { AlbedoColor = new Color(0.20f, 0.25f, 0.11f), Roughness = 0.6f };
        // The harbour's barnacle collars taper toward a small opening above their foot.
        var shell = new CylinderMesh { TopRadius = 0.63f, BottomRadius = 1f, Height = 2f, RadialSegments = 7, Rings = 0 };
        var leaf = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 6, Rings = 3 };
        for (int index = 0; index < count; index++)
        {
            float yaw = Pick(random, 0f, Mathf.Tau);
            bool frond = index % 3 == 0;
            var scale = frond ? new Vector3(0.03f, Pick(random, 0.10f, 0.21f), 0.017f) : new Vector3(0.041f, 0.018f, 0.033f);
            body.AddChild(new MeshInstance3D
            {
                Mesh = frond ? leaf : shell, MaterialOverride = frond ? weed : shells, Scale = scale,
                Position = new(Mathf.Sin(yaw) * radius, Pick(random, -0.16f, 0.09f), Mathf.Cos(yaw) * radius),
                Rotation = new(frond ? 0f : Mathf.Pi / 2f, yaw, frond ? Pick(random, -0.65f, 0.65f) : 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }
    }

    private static Node3D CreateProxy(VoyageBuoyPlacement placement)
    {
        var root = new Node3D { Name = "DistantSilhouette" };
        switch (placement.Kind)
        {
            case VoyageBuoyKind.BellLight:
                AddCylinder(root, new(0, 0.08f, 0), 0.52f, 1.13f, 0.95f, placement.SignalColor.Darkened(0.21f));
                AddCylinder(root, new(0, 1.47f, 0), 2.25f, 0.16f, 0.48f, Steel);
                AddCylinder(root, new(0, 1.83f, 0), 0.54f, 0.31f, 0.46f, Brass);
                break;
            case VoyageBuoyKind.WhistleSpar:
                AddCylinder(root, new(0, 1.46f, 0), 3.08f, 0.17f, 0.29f, Steel);
                AddCylinder(root, new(0, 1.77f, 0), 0.47f, 0.20f, 0.23f, new Color(0.72f, 0.55f, 0.16f));
                break;
            case VoyageBuoyKind.MooringDrum:
                AddCylinder(root, new(0, 0.19f, 0), 0.62f, 1.55f, 1.6f, Steel);
                AddCylinder(root, new(0, 0.55f, 0), 0.17f, 1.24f, 1.30f, Oxide);
                AddCylinder(root, new(0, 0.84f, 0), 0.28f, 0.17f, 0.18f, new Color(0.53f, 0.12f, 0.09f));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(placement));
        }
        return root;
    }

    private static void AddCylinder(Node3D root, Vector3 position, float height, float top, float bottom, Color color)
    {
        root.AddChild(new MeshInstance3D
        {
            Position = position,
            Mesh = new CylinderMesh { Height = height, TopRadius = top, BottomRadius = bottom, RadialSegments = 8, Rings = 1 },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.85f },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
    }

    private static float Pick(Random random, float minimum, float maximum) => Mathf.Lerp(minimum, maximum, random.NextSingle());
}
