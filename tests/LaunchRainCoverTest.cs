using Godot;
using System;
using System.Threading.Tasks;

public partial class LaunchRainCoverTest : AsyncSceneTest
{
    private static readonly Vector3 ExistingCapture = new(1f / 64f, 144f, 1f / 143.9f);

    protected override async Task RunTest()
    {
        var rain = GD.Load<PackedScene>("res://world/weather/rain.tscn").Instantiate<LayeredRain>();
        Root.AddChild(rain);
        var near = rain.GetNode<GpuParticles3D>("NearDrops");
        var curtain = rain.GetNode<FogVolume>("DistantCurtain");
        var bands = (ShaderMaterial)curtain.Material;
        var midDrops = (ShaderMaterial)((PrimitiveMesh)rain.DrawPass1).Material;
        var nearDrops = (ShaderMaterial)((PrimitiveMesh)near.DrawPass1).Material;
        bands.SetShaderParameter("rain_capture", ExistingCapture);
        var pose = new Transform3D(Basis.FromEuler(new(0.14f, 0.9f, -0.21f)), new Vector3(-500f, 3.2f, 113f));
        rain.SetLaunchCover(pose);
        VerifyDropReceiver(midDrops, pose);
        VerifyDropReceiver(nearDrops, pose);
        VerifyGlazingAndPaths(midDrops, pose);
        VerifyMovingAndClearing(rain, midDrops, nearDrops, pose);
        Require(bands.GetShaderParameter("rain_capture").AsVector3() == ExistingCapture, "The distant curtain retains station cover.");
        rain.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print("LaunchRainCoverTest passed: both drop layers, weather cover preservation, moving pose, and finite roof and front pane.");
        Quit();
    }

    private static void VerifyDropReceiver(ShaderMaterial material, Transform3D pose)
    {
        material.SetShaderParameter("rain_capture", ExistingCapture);
        var fromWorld = material.GetShaderParameter("launch_cover_from_world").AsTransform3D();
        Require(material.GetShaderParameter("launch_cover_enabled").AsBool() &&
            (fromWorld * pose).IsEqualApprox(Transform3D.Identity), "Both drop layers follow the inverse launch pose.");
    }

    private static void VerifyMovingAndClearing(LayeredRain rain, ShaderMaterial mid, ShaderMaterial near, Transform3D pose)
    {
        var moved = pose.Translated(new(7f, -1f, 5f));
        rain.SetLaunchCover(moved);
        foreach (var material in new[] { mid, near })
        {
            var fromWorld = material.GetShaderParameter("launch_cover_from_world").AsTransform3D();
            Require((fromWorld * moved).IsEqualApprox(Transform3D.Identity), "Moving or rebasing updates the ray coordinate frame.");
            Require(material.GetShaderParameter("rain_capture").AsVector3() == ExistingCapture,
                "Moving launch cover preserves the station depth map's parameters.");
        }
        rain.ClearLaunchCover();
        rain.ClearLaunchCover();
        Require(!mid.GetShaderParameter("launch_cover_enabled").AsBool() && !near.GetShaderParameter("launch_cover_enabled").AsBool(),
            "Clearing launch cover leaves both drop layers unmasked by the boat.");
    }

    private static void VerifyGlazingAndPaths(ShaderMaterial material, Transform3D pose)
    {
        var boat = GD.Load<PackedScene>("res://game/voyage/boat/survey_boat.tscn").Instantiate<SurveyBoat>();
        var deck = boat.GetNode<Node3D>("Deck");
        var pane = boat.GetNode<BoatWindscreen>("Deck/Windshield");
        var glass = material.GetShaderParameter("launch_glass_from_hull").AsTransform3D();
        var halfSize = material.GetShaderParameter("launch_glass_half_size").AsVector2();
        var actualGlass = deck.Transform * pane.Transform;
        Require((glass * actualGlass).IsEqualApprox(Transform3D.Identity) && BoatWindscreen.PaneSize == halfSize * 2f,
            "The finite rain occluder matches the front pane.");
        boat.Free();

        var probe = new CoverProbe(material, pose);
        var glassRay = actualGlass.Basis * Vector3.Forward;
        Require(probe.FrontGlass(actualGlass * new Vector3(0f, 0f, 0.45f), glassRay), "Windward rain hits the front pane.");
        Require(!probe.FrontGlass(actualGlass * new Vector3(halfSize.X + 0.18f, 0f, 0.45f), glassRay),
            "The front-glass shadow ends at the pane edge.");
        Require(!probe.FrontGlass(actualGlass * new Vector3(0f, 0f, -0.25f), -glassRay),
            "Rain in front of the glass stays visible.");
        Require(probe.Roof(new(0.3f, 1.8f, 0.45f), Vector3.Up), "Vertical rain hits the hardtop above the cabin.");
        const float RaisedCabinProbeHeight = 3.12f;
        Require(probe.Roof(new(0f, RaisedCabinProbeHeight, 0.45f), Vector3.Up),
            "The upper cabin is sheltered below the raised hardtop.");
        Require(!probe.Roof(new(0.94f, 1.8f, -1.26f), Vector3.Up), "The tapered roof bow leaves rain outside its footprint.");
        Require(!probe.Roof(new(0f, 1.8f, 1.7f), Vector3.Up), "The open aft deck gets vertical rain.");
        Require(!probe.Roof(new(1.05f, 1.8f, 0.30f), new(1f, 0.55f, 0f)), "Oblique rain enters through the open side.");
    }

    private readonly struct CoverProbe(ShaderMaterial material, Transform3D hull)
    {
        private readonly Transform3D _hullFromWorld = material.GetShaderParameter("launch_cover_from_world").AsTransform3D();
        private readonly Transform3D _glassFromHull = material.GetShaderParameter("launch_glass_from_hull").AsTransform3D();
        private readonly Vector2 _glassRadius = material.GetShaderParameter("launch_glass_half_size").AsVector2();
        private readonly Vector4 _roof = material.GetShaderParameter("launch_roof").AsVector4();

        internal bool Roof(Vector3 point, Vector3 upstream)
        {
            var p = _hullFromWorld * (hull * point);
            var direction = _hullFromWorld.Basis * (hull.Basis * upstream);
            if (p.Y >= _roof.X || direction.Y <= 0f) return false;
            var hit = p + direction * ((_roof.X - p.Y) / direction.Y);
            if (hit.Z < _roof.Y || hit.Z > _roof.Z) return false;
            float width = hit.Z < -1.18f ? Mathf.Lerp(0.88f, 1.07f, (hit.Z - _roof.Y) / 0.10f) : _roof.W;
            return Mathf.Abs(hit.X) < width;
        }

        internal bool FrontGlass(Vector3 point, Vector3 upstream)
        {
            var paneFromWorld = _glassFromHull * _hullFromWorld;
            var p = paneFromWorld * (hull * point);
            var ray = paneFromWorld.Basis * (hull.Basis * upstream);
            if (p.Z < 0f || ray.Z >= 0f) return false;
            var hit = p - ray * (p.Z / ray.Z);
            return Mathf.Abs(hit.X) <= _glassRadius.X && Mathf.Abs(hit.Y) <= _glassRadius.Y;
        }
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
