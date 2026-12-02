using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class RainLandingsTest : AsyncSceneTest
{
    private enum Site { Steps, Timber, Pool }
    private WatchStation _station;
    private Camera3D _eye;
    private RainSplashes _spray;
    private PorchPuddle _pool;
    private Vector3[] _route;
    private const string Folder = "res://.godot/rain-landings";

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new InvalidOperationException("Impact readback requires Forward+.");
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(640, 360);
        _eye = new Camera3D { Fov = 58 };
        Root.AddChild(_eye);
        _station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(_station);
        _spray = _station.GetNode<RainSplashes>("SurfaceRain/Splashes");
        _route = _station.GetNode<WindowStationIsland>("BasaltIsland").Layout["route"].AsVector3Array();
        _pool = _station.GetNode<PorchPuddle>("Instruments/OuterLandingPuddle");
        _station.Clock.SetHour(15.1);
        _station.Ocean.TransitionSeconds = 0.1f;
        _station.SetWeather(WatchStation.SeaState.Squall);
        await Frames(12);
        Rain(75);
        _station.GetNode<SurfaceRain>("SurfaceRain").Advance(_station.Ocean.Conditions, 60);
        foreach (Site site in Enum.GetValues<Site>()) await VerifySite(site);
        Rain(0);
        await Frames(70);
        Require(_pool.ActiveRings == 0 && _spray.Multimesh.VisibleInstanceCount == 0, "Impacts persisted after rainfall.");
        _station.QueueFree();
        await Frames(15);
        GD.Print("Visible stone and timber contact, rain density, water rings and drainage passed.");
        Quit();
    }

    private void Rain(float rate) => _station.Ocean.SetConditions(new AirConditions(270, 5, rate));

    private async Task VerifySite(Site site)
    {
        switch (site)
        {
            case Site.Steps:
                InspectSpan(_route[1], _route[2]);
                break;
            case Site.Timber:
                InspectSpan(_route[0], _route[1]);
                break;
            case Site.Pool:
                _eye.LookAtFromPosition(_pool.ToGlobal(new Vector3(0.12f, 1.1f, 1.14f)), _pool.GlobalPosition);
                break;
        }
        float light = await MeanActive(site, 5);
        float heavy = await MeanActive(site, 75);
        Require(heavy > 3f * light + 1, $"{site} rainfall density failed: {light} → {heavy}.");
        GD.Print($"{site}: {light:F1} → {heavy:F1} simultaneous impacts at 5 → 75 mm/h.");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0) await Capture(site);
        await VerifyPixels(site);
    }

    private void InspectSpan(Vector3 start, Vector3 end)
    {
        var along = (end - start).Normalized();
        var center = _station.Coast.Island.ToGlobal(start.Lerp(end, 0.5f));
        var forward = _station.Coast.Island.GlobalBasis * along;
        _eye.LookAtFromPosition(center - forward * 1.6f + Vector3.Up * 1.45f, center + forward * 0.7f);
    }

    private async Task<float> MeanActive(Site site, float rate)
    {
        Rain(rate);
        await Frames(50);
        int sum = 0;
        for (int tick = 0; tick < 20; tick++)
        {
            await Frames(2);
            if (site == Site.Pool) { sum += _pool.ActiveRings; continue; }
            for (int i = 0; i < _spray.Multimesh.VisibleInstanceCount; i++)
                if ((_spray.Multimesh.GetInstanceCustomData(i).G > 0.5f) == (site == Site.Timber)
                    && _eye.IsPositionInFrustum(_spray.ToGlobal(_spray.Multimesh.GetInstanceTransform(i).Origin))) sum++;
        }
        return sum / 20f;
    }

    private async Task VerifyPixels(Site site)
    {
        _station.Clock.SetRateMultiplier(0);
        await Frames(4);
        if (site != Site.Pool) VerifySurfacePositions(site);
        using var on = SdrReferenceCapture.Read(Root);
        var material = (ShaderMaterial)_pool.MaterialOverride;
        if (site == Site.Pool) material.SetShaderParameter("strike_count", 0);
        else _spray.Hide();
        await Frames(4);
        using var off = SdrReferenceCapture.Read(Root);
        int pixels = 0;
        for (int y = 0; y < on.GetHeight(); y++)
        for (int x = 0; x < on.GetWidth(); x++)
            if (Mathf.Abs(on.GetPixel(x, y).G - off.GetPixel(x, y).G) > 0.025f) pixels++;
        GD.Print($"{site}: {pixels} impact pixels.");
        Require(pixels > 12, $"{site} impacts were invisible in the patrol view.");
        if (site == Site.Pool) await VerifyExpandingRing(material, off);
        material.SetShaderParameter("strike_count", _pool.ActiveRings);
        _spray.Show();
        _station.Clock.SetRateMultiplier(1);
    }

    private async Task VerifyExpandingRing(ShaderMaterial surface, Image blank)
    {
        const float inner = 0.06f, outer = 0.15f;
        var strikes = new Vector4[64];
        surface.SetShaderParameter("strike_count", 1);
        foreach (float radius in new[] { inner, outer })
        {
            strikes[0] = new Vector4(0, 0, radius / 0.34f, 1);
            surface.SetShaderParameter("strikes", strikes);
            await Frames(4);
            using var frame = SdrReferenceCapture.Read(Root);
            float crest = RingContrast(frame, blank, radius);
            float elsewhere = RingContrast(frame, blank, radius == inner ? outer : inner);
            GD.Print($"Ring at {radius:F2} m: contrast {crest:F3}, other radius {elsewhere:F3}.");
            Require(crest > elsewhere + 0.003f, "The reflected crest did not travel away from its strike.");
        }
    }

    private float RingContrast(Image image, Image blank, float radius)
    {
        float contrast = 0;
        const int samples = 48;
        for (int i = 0; i < samples; i++)
        {
            float a = Mathf.Tau * i / samples;
            var local = radius * new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            var pixel = (Vector2I)_eye.UnprojectPosition(_pool.ToGlobal(local));
            contrast += Mathf.Abs(image.GetPixelv(pixel).G - blank.GetPixelv(pixel).G);
        }
        return contrast / samples;
    }

    private void VerifySurfacePositions(Site site)
    {
        var meshes = new List<(MeshInstance3D Owner, TriangleMesh Faces)>();
        StringName[] groups = site == Site.Timber ? [RainSplashes.DeckGroup] : _spray.StoneImpactGroups;
        foreach (var group in groups)
        foreach (MeshInstance3D mesh in GetNodesInGroup(group)) meshes.Add((mesh, mesh.Mesh.GenerateTriangleMesh()));
        int sampled = 0;
        for (int i = 0; i < _spray.Multimesh.VisibleInstanceCount && sampled < 24; i++)
        {
            if ((_spray.Multimesh.GetInstanceCustomData(i).G > 0.5f) != (site == Site.Timber)) continue;
            var point = _spray.ToGlobal(_spray.Multimesh.GetInstanceTransform(i).Origin);
            Require(meshes.Exists(mesh => OnFace(point, mesh)), $"Airborne or misplaced {site} origin at {point}.");
            sampled++;
        }
        Require(sampled > 0, $"No contacts to verify on {site}.");
    }

    private static bool OnFace(Vector3 point, (MeshInstance3D Owner, TriangleMesh Faces) mesh)
    {
        var local = mesh.Owner.ToLocal(point);
        if (!mesh.Owner.Mesh.GetAabb().Grow(0.01f).HasPoint(local)) return false;
        var hit = mesh.Faces.IntersectSegment(local + Vector3.Up * 0.005f, local - Vector3.Up * 0.005f);
        return hit.Count > 0 && local.DistanceTo((Vector3)hit["position"]) < 0.003f;
    }

    private async Task Capture(Site site)
    {
        Require(DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Folder)) == Error.Ok, "Cannot create capture folder.");
        for (int i = 0; i < 22; i++)
        {
            await Frames(3);
            using var frame = SdrReferenceCapture.Read(Root);
            Require(frame.SaveWebp($"{Folder}/{site}-{i:D2}.webp", true, 0.94f) == Error.Ok, "Cannot save impact frame.");
        }
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
