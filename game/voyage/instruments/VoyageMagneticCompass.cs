using Godot;
using System;

internal partial class VoyageMagneticCompass : Node3D
{
    private const float MaxDeflectionRadians = 0.98f;
    private const float DriftResponseSeconds = 0.32f;
    private readonly Node3D _card = new() { Name = "HeadingCard", Position = Vector3.Up * 0.049f };
    private float _drift;

    internal static VoyageMagneticCompass Create()
    {
        var compass = new VoyageMagneticCompass { Name = "MagneticCompass" };
        var brass = new StandardMaterial3D { AlbedoColor = new("8d693c"), Metallic = 0.72f, Roughness = 0.38f };
        var enamel = new StandardMaterial3D { AlbedoColor = new("253a38"), Metallic = 0.28f, Roughness = 0.56f };
        var rubber = new StandardMaterial3D { AlbedoColor = new("241f1a"), Roughness = 0.88f };
        AddCylinder(compass, "MountingPlate", new(0, 0.004f, 0), 0.088f, 0.092f, 0.008f, brass);
        AddCylinder(compass, "Saddle", new(0, 0.029f, 0), 0.066f, 0.079f, 0.044f, enamel);

        var face = new Node3D { Name = "Binnacle", Position = Vector3.Up * 0.078f, Rotation = Vector3.Right * 0.65f };
        compass.AddChild(face);
        AddCylinder(face, "Shell", new(0, -0.007f, 0), 0.115f, 0.100f, 0.054f, enamel);
        AddCylinder(face, "BrassCollar", new(0, 0.027f, 0), 0.118f, 0.115f, 0.016f, brass);
        AddCylinder(face, "Gasket", new(0, 0.039f, 0), 0.109f, 0.112f, 0.009f, rubber);
        BuildCard(compass._card, rubber, brass);
        face.AddChild(compass._card);
        BuildBezel(face, brass, rubber);
        return compass;
    }

    internal void Present(float trueHeadingRadians, float interference, float seconds, float delta)
    {
        if (!float.IsFinite(trueHeadingRadians)) throw new ArgumentOutOfRangeException(nameof(trueHeadingRadians));
        if (!float.IsFinite(interference) || interference is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(interference));
        if (!float.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!float.IsFinite(delta) || delta < 0f) throw new ArgumentOutOfRangeException(nameof(delta));

        float sway = (float)(0.67 + 0.23 * Math.Sin(seconds * 1.5) + 0.10 * Math.Sin(seconds * 4.7));
        float target = MaxDeflectionRadians * interference * sway;
        _drift = Mathf.Lerp(target, _drift, Mathf.Exp(-delta / DriftResponseSeconds));
        _card.Rotation = Vector3.Up * Mathf.PosMod(trueHeadingRadians + _drift, Mathf.Tau);
    }

    private static void BuildCard(Node3D card, Material dial, Material brass)
    {
        AddCylinder(card, "Dial", Vector3.Zero, 0.104f, 0.104f, 0.006f, dial);
        AddCylinder(card, "Pivot", Vector3.Up * 0.006f, 0.007f, 0.010f, 0.006f, brass);
        AddGraduations(card);
        var numerals = new SystemFont { FontNames = ["Bahnschrift", "DejaVu Sans", "sans-serif"], FontWeight = 700 };
        for (int degrees = 0; degrees < 360; degrees += 30)
        {
            float angle = Mathf.DegToRad(degrees);
            string text = degrees switch { 0 => "N", 90 => "E", 180 => "S", 270 => "W", _ => $"{degrees:000}" };
            bool cardinal = degrees % 90 == 0;
            card.AddChild(new Label3D
            {
                Name = $"Mark{degrees:000}", Text = text, Font = numerals, FontSize = 48,
                PixelSize = cardinal ? 0.00059f : 0.00033f, OutlineSize = 0, DoubleSided = false,
                Modulate = degrees == 0 ? new Color("ff8c56") : new Color("edd4a3"),
                Position = Radial(angle, 0.062f) + Vector3.Up * 0.005f,
                Rotation = new(-Mathf.Pi / 2, -angle, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
    }

    private static void BuildBezel(Node3D face, Material brass, Material rubber)
    {
        face.AddChild(new MeshInstance3D
        {
            Name = "Bezel", Position = Vector3.Up * 0.049f, MaterialOverride = brass,
            Mesh = new TorusMesh { InnerRadius = 0.105f, OuterRadius = 0.118f, Rings = 64, RingSegments = 10 },
        });
        var enamelIndex = new StandardMaterial3D { AlbedoColor = new("ffdf92"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        AddBox(face, "LubberLine", new(0, 0.057f, -0.102f), new(0.0038f, 0.003f, 0.028f), enamelIndex);
        for (int degrees = 45; degrees < 360; degrees += 90)
        {
            float angle = Mathf.DegToRad(degrees);
            Vector3 position = Radial(angle, 0.112f);
            AddCylinder(face, $"BezelScrew{degrees}", position + Vector3.Up * 0.055f, 0.0042f, 0.0045f, 0.0035f, brass);
            AddBox(face, $"ScrewSlot{degrees}", position + Vector3.Up * 0.057f, new(0.0062f, 0.001f, 0.0009f), rubber);
        }
    }

    private static void AddGraduations(Node3D card)
    {
        var ticks = new SurfaceTool();
        ticks.Begin(Mesh.PrimitiveType.Triangles);
        for (int degrees = 0; degrees < 360; degrees += 5)
        {
            float angle = Mathf.DegToRad(degrees);
            bool major = degrees % 30 == 0;
            float innerRadius = major ? 0.078f : 0.090f;
            Vector3 edge = Radial(angle, 0.098f) + Vector3.Up * 0.004f;
            Vector3 inside = Radial(angle, innerRadius) + Vector3.Up * 0.004f;
            Vector3 width = Radial(angle + Mathf.Pi / 2, major ? 0.0014f : 0.00065f);
            AddTick(ticks, edge, inside, width);
        }
        var paint = new StandardMaterial3D
        {
            AlbedoColor = new("d8be91"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        card.AddChild(new MeshInstance3D
        {
            Name = "Graduations", Mesh = ticks.Commit(), MaterialOverride = paint,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    private static void AddTick(SurfaceTool ticks, Vector3 edge, Vector3 inside, Vector3 width)
    {
        ticks.AddVertex(edge - width);
        ticks.AddVertex(edge + width);
        ticks.AddVertex(inside + width);
        ticks.AddVertex(inside + width);
        ticks.AddVertex(inside - width);
        ticks.AddVertex(edge - width);
    }

    private static Vector3 Radial(float angle, float radius) => new(Mathf.Sin(angle) * radius, 0, -Mathf.Cos(angle) * radius);

    private static void AddCylinder(Node3D parent, string name, Vector3 position, float top, float bottom, float height, Material material)
    {
        parent.AddChild(new MeshInstance3D
        {
            Name = name, Position = position, MaterialOverride = material,
            Mesh = new CylinderMesh { TopRadius = top, BottomRadius = bottom, Height = height, RadialSegments = 48, Rings = 1 },
        });
    }

    private static void AddBox(Node3D parent, string name, Vector3 position, Vector3 size, Material material)
    {
        parent.AddChild(new MeshInstance3D
        {
            Name = name, Position = position, MaterialOverride = material, Mesh = new BoxMesh { Size = size },
        });
    }
}
