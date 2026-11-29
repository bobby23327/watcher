using Godot;
using System;

internal sealed class VoyageBuoyLight
{
    private const double FlashSpacing = 0.68;
    private const double ShortFlash = 0.31;
    private const float LensHeight = 0.19f;
    private const float CapHeight = 0.055f;
    private const float BillboardCullMargin = 64f;
    private static readonly StringName FogDensity = "fog_density";
    private readonly record struct Flash(Color Color, int Count, double Period, double Duration);
    private readonly Flash _flash;
    private readonly double _phase;
    private readonly StandardMaterial3D _optic;
    private readonly OmniLight3D _spill;
    private float _fogDensity = -1f;

    private MeshInstance3D Glow { get; }

    internal VoyageBuoyLight(AnimatableBody3D body, VoyageBuoyPlacement placement, float phaseFraction)
    {
        _flash = placement.Kind switch
        {
            VoyageBuoyKind.BellLight => new(placement.SignalColor, placement.FlashCount, placement.FlashPeriod, ShortFlash),
            VoyageBuoyKind.WhistleSpar => new(new Color("#e3ac34"), 3, 4.5, ShortFlash),
            VoyageBuoyKind.MooringDrum => new(new Color("#fff1cb"), 1, 5, 0.60),
            _ => throw new ArgumentOutOfRangeException(nameof(placement))
        };
        _phase = phaseFraction * _flash.Period;
        var lens = placement.Kind == VoyageBuoyKind.BellLight ? body.GetNode<MeshInstance3D>("Lamp") :
            FitLantern(body, placement.Kind == VoyageBuoyKind.WhistleSpar);
        _optic = PrepareOptic(lens, _flash.Color);
        Glow = MakeGlow(lens.Position, _flash.Color);
        _spill = new OmniLight3D
        {
            Name = "NavigationSpill", Position = lens.Position, Visible = false, LightColor = _flash.Color,
            LightEnergy = 0.65f, OmniRange = 2.8f * VoyageBuoyPlacement.ModelScale, OmniAttenuation = 1.7f,
            DistanceFadeEnabled = true, DistanceFadeBegin = VoyageBuoyVisuals.DetailFadeStart,
            DistanceFadeLength = VoyageBuoyVisuals.DetailFadeEnd - VoyageBuoyVisuals.DetailFadeStart
        };
        var mount = lens.GetParent<Node3D>();
        mount.AddChild(Glow);
        mount.AddChild(_spill);
    }

    internal void Present(double time, float fogDensity)
    {
        double cycle = (time + _phase) % _flash.Period;
        int pulse = (int)(cycle / FlashSpacing);
        bool lit = pulse < _flash.Count && cycle - pulse * FlashSpacing < _flash.Duration;
        if (Glow.Visible != lit)
        {
            Glow.Visible = lit;
            _optic.EmissionEnabled = lit;
            _spill.Visible = lit;
        }
        if (lit && _fogDensity != fogDensity)
        {
            _fogDensity = fogDensity;
            Glow.SetInstanceShaderParameter(FogDensity, fogDensity);
        }
    }

    private static StandardMaterial3D PrepareOptic(MeshInstance3D lens, Color color)
    {
        var original = lens.GetActiveMaterial(0) as StandardMaterial3D ??
            throw new InvalidOperationException("A buoy lantern lens needs a standard material.");
        var optic = (StandardMaterial3D)original.Duplicate();
        optic.AlbedoColor = color.Darkened(0.35f);
        optic.Emission = color;
        optic.EmissionEnergyMultiplier = 5f;
        optic.EmissionEnabled = false;
        lens.MaterialOverride = optic;
        return optic;
    }

    private static MeshInstance3D MakeGlow(Vector3 position, Color color)
    {
        const string path = "res://game/voyage/buoys/buoy_signal.gdshader";
        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>(path) ?? throw new InvalidOperationException($"Missing buoy signal shader {path}."),
            // Draw after the transparent sea surface so its depth can mask the signal.
            RenderPriority = 2
        };
        material.SetShaderParameter("signal_color", color);
        return new MeshInstance3D
        {
            Name = "NavigationGlow", Mesh = new QuadMesh { Size = new(2f, 2f) },
            MaterialOverride = material, Position = position, Visible = false,
            ExtraCullMargin = BillboardCullMargin, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
    }

    private static MeshInstance3D FitLantern(AnimatableBody3D body, bool onSpar)
    {
        var mount = body.GetNode<Marker3D>(onSpar ? "SparUpper/BeaconMount" : "BeaconMount");
        float poleHeight = onSpar ? 0.085f : 0.53f;
        float radius = onSpar ? 0.092f : 0.12f;
        float poleRadius = radius * 0.55f;
        var iron = new StandardMaterial3D { AlbedoColor = new("#45382c"), Metallic = 0.54f, Roughness = 0.79f };
        var glass = new StandardMaterial3D { Roughness = 0.28f };
        AddCylinder(mount, "LampPost", poleHeight * 0.5f, poleRadius, poleHeight, iron);
        AddCylinder(mount, "LampFoot", CapHeight * 0.5f, radius, CapHeight, iron);
        var lens = AddCylinder(mount, "Lamp", poleHeight + LensHeight * 0.5f, radius, LensHeight, glass);
        AddCylinder(mount, "LampCap", poleHeight + LensHeight + CapHeight * 0.5f, radius * 1.14f, CapHeight, iron);
        var pose = onSpar ? mount.GetParent<Node3D>().Transform * mount.Transform : mount.Transform;
        AddLanternContact(body, "LampPostContact", pose, poleHeight * 0.5f, poleRadius, poleHeight);
        AddLanternContact(body, "LampHousingContact", pose, poleHeight + (LensHeight + CapHeight) * 0.5f,
            radius, LensHeight + CapHeight);
        return lens;
    }

    private static MeshInstance3D AddCylinder(Node3D mount, string name, float center, float radius,
        float height, Material material)
    {
        var mesh = new MeshInstance3D
        {
            Name = name, Position = Vector3.Up * center, MaterialOverride = material,
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = height, RadialSegments = 12 }
        };
        mount.AddChild(mesh);
        return mesh;
    }

    private static void AddLanternContact(AnimatableBody3D body, string name, Transform3D mount,
        float center, float radius, float height)
    {
        body.AddChild(new CollisionShape3D
        {
            Name = name,
            Transform = new Transform3D(mount.Basis.Orthonormalized(), mount * (Vector3.Up * center)),
            Shape = new CylinderShape3D { Radius = radius, Height = height * mount.Basis.Y.Length() }
        });
    }
}
