using Godot;
using System;
using System.Threading.Tasks;

public partial class UnderwaterOpticsRender : AsyncSceneTest
{
    private const float EyeDepth = 1.8f;
    private Camera3D _eye;

    protected override async Task RunTest()
    {
        if (!UnderwaterOpticsEffect.Supported)
            throw new InvalidOperationException("Spectral water regression requires Forward+ graphics.");
        Root.UseHdr2D = true;
        Root.HdrOutputRequested = false;
        Root.Size = new Vector2I(640, 360);
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        using var air = new Godot.Environment();
        using var optics = new CoastalWaterOptics();
        using var water = optics.MakeCameraEnvironment(air, spectralFog: true);
        using var effect = new UnderwaterOpticsEffect();
        using var compositor = new Compositor { CompositorEffects = [effect] };
        var medium = optics.Apply(water, air, EyeDepth, Vector2.Zero);
        var toSun = new Vector3(0f, 0.8f, -0.6f);
        effect.Publish(new(water.GetRid(), medium, EyeDepth, toSun, 0f));
        _eye = new Camera3D { Current = true, Environment = water, Compositor = compositor, Far = medium.FarDistance };
        Root.AddChild(_eye);

        await CheckViewRebinding();
        await CheckScattering(effect, water, medium, toSun);
        await CheckVoyageRebase(effect, water, medium, toSun);
        await CheckContrast();
        await CheckDepthAndHorizon(effect, water, medium);

        _eye.Free();
        effect.ReleaseOnRenderThread();
        await NextDraw();
        Quit();
    }

    private async Task CheckViewRebinding()
    {
        const float ReadbackTolerance = 0.002f;
        var originalSize = Root.Size;
        var originalMsaa = Root.Msaa3D;
        var before = await Sample(Vector3.Forward);
        Root.Size = new Vector2I(704, 396);
        Root.Msaa3D = Viewport.Msaa.Disabled;
        var resized = await Sample(Vector3.Forward);
        Root.Size = originalSize;
        Root.Msaa3D = originalMsaa;
        var restored = await Sample(Vector3.Forward);
        GD.Print($"Water optics blue after attachment replacement: {before.B:F4} / {resized.B:F4} / {restored.B:F4}.");
        if (before.B < ReadbackTolerance || Mathf.Abs(resized.B - before.B) > ReadbackTolerance
            || Mathf.Abs(restored.B - before.B) > ReadbackTolerance)
            throw new InvalidOperationException("Water scattering must survive resize and MSAA attachment replacement.");
    }

    private async Task CheckScattering(UnderwaterOpticsEffect effect, Godot.Environment water,
        CoastalWaterOptics.Medium medium, Vector3 toSun)
    {
        var horizontal = await Sample(Vector3.Forward);
        _eye.LookAt(new Vector3(0f, -0.8f, -0.6f));
        var abyss = await Sample(new Vector3(0f, -0.8f, -0.6f));
        _eye.LookAt(toSun);
        var ambient = await Sample(toSun);
        effect.Publish(new(water.GetRid(), medium, EyeDepth, toSun, 1f));
        var sunward = await Sample(toSun);
        effect.Publish(new(water.GetRid(), medium, EyeDepth, toSun, 1f, 4.5f));
        var advanced = await Sample(toSun);
        GD.Print($"Water scatter blue radiance: horizontal {horizontal.B:F4}, down {abyss.B:F4}, " +
            $"toward sun {sunward.B:F4} ({ambient.B:F4} without sun), advanced wave phase {advanced.B:F4}.");
        if (horizontal.B < 0.004f || abyss.B > horizontal.B * 0.80f || sunward.B < ambient.B * 1.30f)
            throw new InvalidOperationException("Water scattering must darken downward and respond to the refracted sun.");
        if (Mathf.Abs(sunward.B - advanced.B) < ambient.B * 0.12f)
            throw new InvalidOperationException("The scattering pattern must move with the wave clock at a fixed camera pose.");
        effect.Publish(new(water.GetRid(), medium, EyeDepth, toSun, 0f));
    }

    private async Task CheckVoyageRebase(UnderwaterOpticsEffect effect, Godot.Environment water,
        CoastalWaterOptics.Medium medium, Vector3 toSun)
    {
        const float ReadbackTolerance = 0.001f;
        var origin = _eye.Position;
        var target = origin + toSun;
        var step = new Vector3(VoyageChart.SectorMeters, 0f, 0f);
        var frame = new UnderwaterOpticsEffect.WaterFrame(water.GetRid(), medium, EyeDepth, toSun, 1f);
        effect.Publish(frame);
        var before = await Sample(target);
        _eye.Position = origin - step;
        var engineOnly = await Sample(target - step);
        effect.Publish(frame with { VoyageOriginOffset = new(step.X, step.Z) });
        var rebased = await Sample(target - step);
        _eye.Position = origin;
        effect.Publish(frame with { SunEnergy = 0f });
        GD.Print($"Underwater blue before / engine-only shift / chart rebase: {before.B:F4} / {engineOnly.B:F4} / {rebased.B:F4}.");
        if (Mathf.Abs(before.B - engineOnly.B) <= ReadbackTolerance || Mathf.Abs(before.B - rebased.B) > ReadbackTolerance)
            throw new InvalidOperationException("The underwater light pattern did not stay fixed at the chart position.");
    }

    private async Task CheckContrast()
    {
        _eye.Rotation = Vector3.Zero;
        _eye.Projection = Camera3D.ProjectionType.Orthogonal;
        _eye.Size = 3.5f;
        var card = AddCard(new Vector3(0f, 0f, -0.6f));
        var near = await Sample(card.Position);
        card.Position = new Vector3(0f, 0f, -4f);
        var far = await Sample(card.Position);
        var shallow = AddCard(new Vector3(0.9f, 1.3f, -2.5f));
        var deep = AddCard(new Vector3(0.9f, -1.3f, -2.5f));
        var upper = await Sample(shallow.Position);
        var lower = await Sample(deep.Position);
        GD.Print($"Water transmission near {near}, far {far}, equal range shallow {upper}, deep {lower}.");
        if (far.R > near.R * 0.35f || far.G >= near.G || far.B < near.B * 0.55f)
            throw new InvalidOperationException("The red channel must attenuate faster than green and blue over the same path.");
        if (lower.R > upper.R * 0.70f || lower.B > upper.B * 0.94f)
            throw new InvalidOperationException("The deeper card must darken at the same distance and camera immersion.");
    }

    private MeshInstance3D AddCard(Vector3 point)
    {
        var material = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        var card = new MeshInstance3D { Position = point, MaterialOverride = material,
            Mesh = new QuadMesh { Size = new Vector2(0.4f, 0.4f) } };
        Root.AddChild(card);
        return card;
    }

    private async Task CheckDepthAndHorizon(UnderwaterOpticsEffect effect, Godot.Environment water, CoastalWaterOptics.Medium medium)
    {
        var point = new Vector3(-0.9f, 0f, -0.6f);
        var card = AddCard(point);
        var shallow = await Sample(point);
        effect.Publish(new(water.GetRid(), medium, 12f, Vector3.Up, 0f));
        var deep = await Sample(point);
        if (deep.B > shallow.B * 0.25f)
            throw new InvalidOperationException("Nearby scenery must lose downwelling light as the camera dives.");

        // Keep the test card in the camera frustum past the water horizon to validate the shader's contrast limit.
        _eye.Far = medium.FarDistance * 2f;
        var far = new Vector3(point.X, point.Y, -1.1f * medium.FarDistance);
        card.Hide();
        var empty = await Sample(far);
        card.Position = far;
        var material = (StandardMaterial3D)card.MaterialOverride;
        material.EmissionEnabled = true;
        material.Emission = Colors.White;
        material.EmissionEnergyMultiplier = 80f;
        card.Show();
        var horizon = await Sample(far);
        GD.Print($"Nearby blue at 1.8 m / 12 m: {shallow.B:F4} / {deep.B:F4}, bright card beyond the horizon: {horizon.B:F4} (background {empty.B:F4}).");
        if (Mathf.Abs(horizon.B - empty.B) > 0.001f || Mathf.Abs(horizon.R - empty.R) > 0.001f)
            throw new InvalidOperationException("Distant geometry must disappear into the water even when it is brightly lit.");
    }

    private async Task NextDraw()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private async Task<Color> Sample(Vector3 world)
    {
        await NextDraw();
        using var image = Root.GetTexture().GetImage();
        var uv = _eye.UnprojectPosition(world) / Root.GetVisibleRect().Size;
        return image.GetPixelv((Vector2I)(uv * (Vector2)image.GetSize()));
    }
}
