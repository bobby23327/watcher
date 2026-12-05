using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed partial class VoyageBuoyVisuals
{
    private const float WeakCurrent = 0.045f;
    internal const float DetailFadeStart = 125f;
    internal const float DetailFadeEnd = 175f;
    private static readonly Color Steel = new(0.10f, 0.13f, 0.13f);
    private static readonly StringName PaintGroup = "voyage_buoy_paint";
    private static readonly StringName DrumPaintGroup = "voyage_buoy_drum_paint";
    private static readonly StringName ReflectorGroup = "voyage_buoy_reflector";
    private static readonly StringName TireGroup = "voyage_buoy_tire";
    private static readonly StringName TowerCornerGroup = "voyage_buoy_tower_corner";
    private readonly VoyageBuoyPlacement _placement;
    private readonly Node3D _flowVane;
    private readonly Node3D _clapper;
    private readonly VoyageBuoyChain _chain;
    private readonly VoyageBuoyLight _light;
    private readonly float _list;
    private readonly float _draft;
    private Vector3 _vaneAngle;
    private float? _clapperAngle;

    internal VoyageBuoyVisuals(AnimatableBody3D body, VoyageBuoyPlacement placement, VoyageBuoyAssets assets,
        VoyageBuoyLightSystem lights)
    {
        _placement = placement;
        var random = new Random(placement.VariantSeed);
        float flashOffset = random.NextSingle();
        _list = Mathf.DegToRad(Pick(random, -2.2f, 2.2f));
        _draft = Pick(random, -0.035f, 0.035f) * VoyageBuoyPlacement.ModelScale;
        if (placement.Kind == VoyageBuoyKind.BellLight) _clapper = body.GetNode<Node3D>("Clapper");
        else if (placement.Kind == VoyageBuoyKind.WhistleSpar)
        {
            _flowVane = body.GetNode<Node3D>("FlowVane");
            _vaneAngle = _flowVane.Rotation;
        }
        ApplyVariation(body, random, assets);
        _light = new VoyageBuoyLight(body, placement, flashOffset, lights);
        _chain = new VoyageBuoyChain(body);
    }

    internal VoyageBuoyLight Light => _light;

    internal static void FadeSmallDetail(GeometryInstance3D detail)
    {
        detail.VisibilityRangeEnd = (DetailFadeStart + DetailFadeEnd) * 0.5f;
        detail.VisibilityRangeEndMargin = (DetailFadeEnd - DetailFadeStart) * 0.5f;
        detail.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self;
    }

    internal Transform3D Trim(Transform3D pose) => new(pose.Basis * new Basis(Vector3.Back, _list),
        pose.Origin + Vector3.Up * _draft);

    internal void PresentWater(Vector2 current, float elapsed)
    {
        if (_flowVane == null) return;
        bool weak = current.LengthSquared() < WeakCurrent * WeakCurrent;
        float yaw = weak ? 0f : Mathf.Atan2(-current.X, -current.Y) - _placement.Heading;
        float blend = elapsed > 0f ? 1f - Mathf.Exp(-3.7f * elapsed) : 1f;
        var angle = _vaneAngle;
        var next = new Vector3(Mathf.Lerp(angle.X, weak ? 0.5f : 0f, blend),
            Mathf.LerpAngle(angle.Y, yaw, blend), angle.Z);
        if (next != angle) _flowVane.Rotation = _vaneAngle = next;
    }

    internal void PresentChain(Vector3 anchor, bool detailed, bool snap) => _chain.MoveToward(anchor, detailed, snap);

    internal void PresentClapper(float angle)
    {
        if (_clapper == null || _clapperAngle == angle) return;
        _clapper.Rotation = new(0f, 0f, angle);
        _clapperAngle = angle;
    }

    private void ApplyVariation(AnimatableBody3D body, Random random, VoyageBuoyAssets assets)
    {
        if (_placement.Kind == VoyageBuoyKind.WhistleSpar) VarySpar(body, random);
        if (_placement.Kind == VoyageBuoyKind.MooringDrum) VaryDrum(body, random);
        if (_placement.Kind == VoyageBuoyKind.BellLight) VaryTower(body, random);
        foreach (var mesh in ModelMeshes(body))
        {
            if (mesh.IsInGroup(PaintGroup)) WeatherPaint(mesh, _placement.SignalColor, random, assets);
            if (mesh.IsInGroup(DrumPaintGroup) || mesh.Name == "FloatAndPressureTube" ||
                mesh.Name == "ShaftAndWhistle") WeatherPaint(mesh, null, random, assets);
            if (mesh.IsInGroup(ReflectorGroup)) mesh.MaterialOverride = Reflector(mesh, assets.Reflector);
            if (mesh.IsInGroup(TireGroup)) WeatherRubber(mesh, random);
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
        var corners = tower.GetChildren().OfType<Node3D>()
            .Where(part => part.IsInGroup(TowerCornerGroup)).ToArray();
        if (corners.Length != 3) throw new InvalidOperationException("The base bell tower requires three corner modules.");
        if (random.Next(2) == 0) corners = SquareTower(tower, corners);
        foreach (var corner in corners)
            AddTowerLegContact(body, tower.Transform * corner.Transform);
    }

    private static Node3D[] SquareTower(Node3D tower, Node3D[] corners)
    {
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
        return fourCorners;
    }

    private static void AddTowerLegContact(AnimatableBody3D body, Transform3D corner)
    {
        var foot = corner * new Vector3(0.753f, 0.656f, 0f);
        var crown = corner * new Vector3(0.281f, 2.821f, 0f);
        var leg = crown - foot;
        body.AddChild(new CollisionShape3D
        {
            Shape = new CylinderShape3D { Radius = 0.065f, Height = leg.Length() },
            Transform = new Transform3D(new Basis(new Quaternion(Vector3.Up, leg.Normalized())), (foot + crown) * 0.5f)
        });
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
        const float mastHeel = 0.19f;
        float mastTip = mast.GetNode<Marker3D>("BeaconMount").Position.Y;
        body.AddChild(new CollisionShape3D
        {
            Name = "MastContact", Position = Vector3.Up * ((mastHeel + mastTip) * 0.5f * height),
            Shape = new CylinderShape3D { Radius = 0.10f, Height = (mastTip - mastHeel) * height }
        });
    }

    private static void VaryDrum(AnimatableBody3D body, Random random)
    {
        var scrap = body.GetNode<Node3D>("RopeScrap");
        scrap.Visible = random.Next(3) == 0;
        scrap.Rotation += new Vector3(0f, Pick(random, -0.3f, 0.3f), 0f);
    }

    private static void WeatherPaint(MeshInstance3D mesh, Color? routeColor, Random random, VoyageBuoyAssets assets)
    {
        float seed = Pick(random, 0f, 700f);
        float wear = Pick(random, 0.53f, 0.73f);
        for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
        {
            var original = BaseFinish(mesh, surface);
            var paint = new ShaderMaterial { Shader = assets.Paint };
            paint.SetShaderParameter("paint_color", routeColor ?? original.AlbedoColor);
            paint.SetShaderParameter("authored_metallic", original.Metallic);
            paint.SetShaderParameter("authored_roughness", original.Roughness);
            paint.SetShaderParameter("wear_seed", seed);
            paint.SetShaderParameter("wear", wear);
            paint.SetShaderParameter("salt_grain", assets.SaltGrain);
            if (original.AlbedoTexture != null)
            {
                paint.SetShaderParameter("surface_grain", original.AlbedoTexture);
                paint.SetShaderParameter("has_surface_grain", true);
            }
            mesh.SetSurfaceOverrideMaterial(surface, paint);
        }
    }

    private static ShaderMaterial Reflector(MeshInstance3D strips, Shader shader)
    {
        var material = new ShaderMaterial { Shader = shader };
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
        var font = InkUiTheme.IndustrialCondensedFont;
        for (int side = -1; side <= 1; side += 2)
        {
            var panel = new MeshInstance3D
            {
                Position = new(0, height, radius * side), Rotation = new(0, side < 0 ? Mathf.Pi : 0f, 0),
                Mesh = plate, MaterialOverride = enamel, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            FadeSmallDetail(panel);
            body.AddChild(panel);
            var label = new Label3D
            {
                Text = text, Position = new(0, 0, size.Z * 0.5f + 0.002f), Font = font, PixelSize = scale, FontSize = 38, OutlineSize = 0,
                Modulate = new Color(0.87f, 0.83f, 0.70f), Shaded = true
            };
            FadeSmallDetail(label);
            panel.AddChild(label);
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
            var detail = new MeshInstance3D
            {
                Mesh = frond ? leaf : shell, MaterialOverride = frond ? weed : shells, Scale = scale,
                Position = new(Mathf.Sin(yaw) * radius, Pick(random, -0.16f, 0.09f), Mathf.Cos(yaw) * radius),
                Rotation = new(frond ? 0f : Mathf.Pi / 2f, yaw, frond ? Pick(random, -0.65f, 0.65f) : 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            FadeSmallDetail(detail);
            body.AddChild(detail);
        }
    }

    private static float Pick(Random random, float minimum, float maximum) => Mathf.Lerp(minimum, maximum, random.NextSingle());
}
