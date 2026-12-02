using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WetLensRender : AsyncSceneTest
{
    private WetLens _lens;
    private CoastalSubmersion _water;
    private StationCameraFixture _visit;
    private Camera3D _eye;
    private int _crossings;

    protected override async Task RunTest()
    {
        SetUpCoast();
        try
        {
            await CheckWetLens();
        }
        finally
        {
            await ReleaseCoast();
        }
        GD.Print("Wet lens waterline, plunge, drainage, re-entry and camera-cut regression passed.");
        Quit();
    }

    private async Task CheckWetLens()
    {
        await CheckEntryBackground();
        await CheckExitSky();
        await CheckSplitViews();
        await CheckCaptureReclamation();
        if (OS.GetCmdlineUserArgs().Contains("--capture"))
        {
            await CaptureSeaCrossing();
            await CaptureOpenWater();
        }
        await CheckMeniscusGradient();
        await FreezeCoast();
        using var dry = await Frame();
        await CheckSweepDefocus(dry, entering: true);
        await CheckSweepDefocus(dry, entering: false);
        await CheckPlunge(dry);
        CheckCrossings();
        await CheckDrying(dry);
        CheckCameraCut();
        await CheckWindAndClock(dry);
        await CheckExitDefocus(dry);
        await CheckSheetDirection();
    }

    private async Task CheckWindAndClock(Image dry)
    {
        var source = _water.Surface;
        foreach (float wind in new[] { 4f, 18f })
        {
            _lens.ClearFilm();
            source.SetConditions(new AirConditions(0, wind, 0));
            if (!Mathf.IsEqualApprox(source.SampleAt(_eye.GlobalPosition).WindSpeed, wind))
                throw new InvalidOperationException("The lens must receive the fixture wind.");
            source.Clock.SetRateMultiplier(1);
            _lens.ObserveCamera(_eye, source, Vector4.One, 0);
            _lens.ObserveCamera(_eye, source, -Vector4.One, 1f / 60);
            await DrainFor(0.3f);
            using var moving = await Frame();
            source.Clock.SetRateMultiplier(0);
            _lens.ObserveCamera(_eye, source, -Vector4.One, 2f);
            using var paused = await Frame();
            if (Difference(moving, paused) > 0.00001f || Difference(moving, dry) < 0.0001f)
                throw new InvalidOperationException("Pausing must hold a visibly wet lens.");
            source.Clock.SetRateMultiplier(20);
            _lens.ObserveCamera(_eye, source, -Vector4.One, 0);
            float secondsToDry = await TimeToDry();
            float limit = wind == 4 ? 1.95f : 0.90f;
            GD.Print($"Wet lens at {wind} m/s, 20x after 0.3 s at 1x: dry in {secondsToDry:F3} real seconds.");
            if (Mathf.Abs(secondsToDry - limit) > 0.04f)
                throw new InvalidOperationException("Wind and capped playback must set the drainage time.");
        }
        source.Clock.SetRateMultiplier(1);
    }

    private async Task CheckExitDefocus(Image dry)
    {
        var source = _water.Surface;
        source.SetConditions(new AirConditions(0, 4, 0));
        _lens.ClearFilm();
        _lens.ObserveCamera(_eye, source, Vector4.One, 0);
        _lens.ObserveCamera(_eye, source, -Vector4.One, 1f / 60);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await DrainFor(0.75f);
        using var draining = await Frame();
        await DrainFor(0.85f);
        using var recovered = await Frame();
        var area = new Rect2(0.17f, 0.50f, 0.66f, 0.30f);
        float baseline = DetailContrast(dry, area);
        float wetDetail = DetailContrast(draining, area) / baseline;
        float recoveredDetail = DetailContrast(recovered, area) / baseline;
        GD.Print($"Exit detail at 0.75 s: {wetDetail:P1}, at 1.60 s: {recoveredDetail:P1}.");
        if (!(wetDetail < 0.91f && recoveredDetail > wetDetail + 0.08f))
            throw new InvalidOperationException("The surfacing sheet must soften detail past the initial crossing and then clear.");
    }

    private async Task CheckSheetDirection()
    {
        var original = _eye.GlobalTransform;
        var source = _water.Surface;
        source.SetConditions(new AirConditions(0, 4, 0));
        foreach (float roll in new[] { 0f, Mathf.Pi / 2 })
        {
            _eye.GlobalBasis = new Basis(Vector3.Back, roll);
            _eye.ResetPhysicsInterpolation();
            _lens.ClearFilm();
            _lens.ObserveCamera(_eye, source, Vector4.One, 0);
            _lens.ObserveCamera(_eye, source, -Vector4.One, 1f / 60);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            await DrainFor(0.2f);
            var glass = (ShaderMaterial)_lens.GetNode<ColorRect>("Film").Material;
            using var map = glass.GetShaderParameter("wet_map").As<Texture2D>().GetImage();
            var gravity = new Vector2(-_eye.GlobalBasis.X.Y, _eye.GlobalBasis.Y.Y);
            var offset = gravity * 0.44f;
            var up = (Vector2I)((new Vector2(0.5f, 0.5f) - offset) * map.GetSize());
            var down = (Vector2I)((new Vector2(0.5f, 0.5f) + offset) * map.GetSize());
            GD.Print($"Sheet roll {roll:F2}, upstream {map.GetPixelv(up).R:F3}, downstream {map.GetPixelv(down).R:F3}.");
            if (map.GetPixelv(up).R > 0.04f || map.GetPixelv(down).R < 0.25f)
                throw new InvalidOperationException($"The sheet must clear upstream first at roll {roll}.");
        }
        _eye.GlobalTransform = original;
    }

    private async Task<float> TimeToDry()
    {
        const float step = 1f / 60;
        int frames = 0;
        while (_lens.Visible && frames < 300)
        {
            _lens.AdvanceHeld(step);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            frames++;
        }
        return frames * step;
    }

    private async Task ReleaseCoast()
    {
        _water.SurfaceCrossed -= CountCrossing;
        _visit.QueueFree();
        await ToSignal(_visit, Node.SignalName.TreeExited);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        // Expose render-device references left on the finalizer queue while the renderer is still alive.
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private void CountCrossing(bool submerged, float strength) => _crossings++;

    private void SetUpCoast()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Wet lens regression requires Forward+ graphics.");
        if (OS.GetCmdlineUserArgs().Contains("--capture")) Root.HdrOutputRequested = false;
        Root.Size = new Vector2I(800, 450);
        _visit = StationCameraFixture.Create();
        Root.AddChild(_visit);
        _visit.ProcessMode = Node.ProcessModeEnum.Disabled;
        _eye = _visit.Camera;
        _eye.Fov = 72.0f;
        _eye.LookAtFromPosition(new Vector3(-15, 2.0f, 48), new Vector3(0, 16, 0));
        _water = _visit.Station.GetNode<CoastalSubmersion>("Submersion");
        _lens = _water.GetNode<WetLens>("WetLens");
        _water.SurfaceCrossed += CountCrossing;
        PlaceAtDepth(-1.2f);
        _water._Process(0.016);
    }

    private void PlaceAtDepth(float depth)
    {
        Vector3 eye = _eye.GlobalPosition;
        float height = _water.Surface.SampleHeight(new Vector2(eye.X, eye.Z));
        _eye.GlobalPosition = new Vector3(eye.X, height - depth, eye.Z);
    }

    private void RestoreCamera(Transform3D transform)
    {
        _water.CameraRelocated(_eye);
        _eye.GlobalTransform = transform;
        _water._Process(0);
    }

    private static Vector4 HorizontalWaterline(float y) => 0.1f * new Vector4(-y, -y, 1f - y, 1f - y);

    private async Task CheckMeniscusGradient()
    {
        var grey = new ColorRect { Color = new Color(0.7f, 0.7f, 0.7f) };
        _visit.GetNode<CanvasLayer>("PaintFinish").AddChild(grey);
        grey.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        foreach (bool rolled in new[] { false, true })
        {
            _lens.ClearFilm();
            _lens.SetWaterline(rolled ? new Vector4(-0.05f, 0.05f, -0.05f, 0.05f) : HorizontalWaterline(0.5f));
            using var film = await Frame();
            CheckMeniscusProfile(film, rolled);
        }
        _lens.ClearFilm();
        grey.Free();
    }

    private static void CheckMeniscusProfile(Image film, bool rolled)
    {
        var centre = film.GetSize() / 2;
        var normal = rolled ? Vector2I.Right : Vector2I.Down;
        int radius = Mathf.CeilToInt(0.04f * film.GetHeight());
        Color Sample(int distance) => film.GetPixelv(centre + normal * distance);
        var clear = Sample(-radius);
        var profile = Enumerable.Range(-radius, 2 * radius + 1)
            .Select(d => (clear.Luminance - Sample(d).Luminance) / clear.Luminance).ToArray();
        float peak = profile.Max();
        int offset = Array.IndexOf(profile, peak) - radius;
        int width = profile.Count(loss => loss > peak * 0.5f);
        var darkest = Sample(offset);
        GD.Print($"Meniscus rolled={rolled}: peak loss {peak:P1}, offset {offset} px, half-peak width {width} px at {film.GetHeight()} px.");
        if (peak < 0.06f || peak > 0.35f || offset < 0 || offset > 0.012f * film.GetHeight()
            || width < 0.005f * film.GetHeight() || width > 0.016f * film.GetHeight()
            || darkest.R >= darkest.B || Mathf.Abs(profile[^1]) > 0.005f)
            throw new InvalidOperationException("The meniscus must absorb light in a narrow gradient on the wet side.");
    }

    private async Task CheckSweepDefocus(Image dry, bool entering)
    {
        _lens.ClearFilm();
        float edge = entering ? 0.4f : 0.65f;
        _lens.SetWaterline(HorizontalWaterline(entering ? 0.8f : 0.2f), 0);
        _lens.SetWaterline(HorizontalWaterline(edge), 1f / 60);
        using var passing = await Frame();
        _lens.AdvanceHeld(0.11);
        using var recovering = await Frame();
        _lens.AdvanceHeld(0.13);
        using var steady = await Frame();
        _lens.ClearFilm();
        _lens.SetWaterline(HorizontalWaterline(edge), 0);
        using var fresh = await Frame();
        var swept = new Rect2(0.10f, 0.47f, 0.80f, 0.10f);
        var untouched = new Rect2(0.10f, 0.035f, 0.80f, 0.075f);
        float initial = Difference(passing, fresh, swept), fading = Difference(recovering, fresh, swept);
        float contrast = DetailContrast(passing, swept) / DetailContrast(fresh, swept);
        float outside = Difference(passing, dry, untouched), residual = Difference(steady, fresh, swept);
        GD.Print($"Sweep entering={entering}: initial {initial:F6}, fading {fading:F6}, detail {contrast:F3}, outside {outside:F6}, residual {residual:F6}.");
        if (!(initial > 0.00001f && fading > 0.00001f && contrast < 0.92f &&
            outside < 0.00001f && (entering ? initial > fading && residual < 0.00001f : residual > 0.00001f) && Difference(fresh, dry, new Rect2(0.1f, edge - 0.01f, 0.8f, 0.02f)) > 0.0001f))
            throw new InvalidOperationException("The waterline must briefly soften detail only where it passed.");
        _lens.ClearFilm();
    }

    private static float DetailContrast(Image image, Rect2 region)
    {
        var size = (Vector2)image.GetSize();
        var first = (Vector2I)(region.Position * size);
        var end = (Vector2I)(region.End * size);
        float contrast = 0;
        for (int y = first.Y; y < end.Y; y += 2)
        for (int x = first.X; x < end.X; x += 2)
            contrast += Mathf.Abs(image.GetPixel(x + 1, y).Luminance - 2f * image.GetPixel(x, y).Luminance
                + image.GetPixel(x - 1, y).Luminance);
        return contrast;
    }

    private async Task CheckEntryBackground()
    {
        var original = _eye.GlobalTransform;
        var coast = new Vector3(-24, 1, 45);
        _eye.LookAtFromPosition(coast, coast + new Vector3(-0.1f, 0.3f, 1));
        PlaceAtDepth(-0.8f);
        _water.CameraRelocated(_eye);
        _water._Process(0);
        using var approach = await Frame();
        CentreWaterline();
        await CheckFirstWetFrame("first split view");
        PlaceAtDepth(_water.WaterlineHysteresis + 0.005f);
        _water._Process(1.0 / 60);
        await CheckFirstWetFrame("eye crossing into water");
        PlaceAtDepth(-0.8f);
        _water._Process(1.0 / 60);
        using var surfaced = await Frame();
        PlaceAtDepth(0.9f);
        _water._Process(1.0 / 60);
        await CheckFirstWetFrame("direct plunge");
        RestoreCamera(original);
    }

    private async Task CheckFirstWetFrame(string stage)
    {
        var split = _water.GetNode<WaterlineView>("WaterlineView");
        var material = (ShaderMaterial)split.GetNode<ColorRect>("Split").Material;
        var capture = split.GetNode<SubViewport>("Capture");
        if (capture.GetCamera3D() != capture.GetNode<Camera3D>("Camera") || Root.GetCamera3D() != _eye)
            throw new InvalidOperationException($"The live observer and the underwater camera must retain their viewports at {stage}.");
        var depths = split.Visible ? (Vector4)material.GetShaderParameter("corner_depth_m") : Vector4.One;
        if (!split.Visible && !_water.IsSubmerged) throw new InvalidOperationException($"Expected water at {stage}.");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var first = Root.GetTexture().GetImage();
        using var settled = await Frame();
        // Freeze the pose and the lens for both exposures. Count newly white pixels on the wet side only.
        int samples = 0, flashes = 0;
        for (int y = 2; y < first.GetHeight(); y += 4)
        for (int x = 2; x < first.GetWidth(); x += 4)
        {
            float u = (x + 0.5f) / first.GetWidth(), v = (y + 0.5f) / first.GetHeight();
            if (Mathf.Lerp(Mathf.Lerp(depths.X, depths.Y, u), Mathf.Lerp(depths.Z, depths.W, u), v) <= 0.003f) continue;
            samples++;
            var pixel = first.GetPixel(x, y);
            if (Mathf.Min(pixel.R, Mathf.Min(pixel.G, pixel.B)) > 0.65f &&
                pixel.Luminance - settled.GetPixel(x, y).Luminance > 0.25f) flashes++;
        }
        GD.Print($"{stage}: {flashes} newly white pixels in {samples} wet samples.");
        if (samples == 0 || flashes > samples * 0.001f)
            throw new InvalidOperationException($"Underwater background flashed on the first draw of {stage}.");
    }

    private async Task CheckExitSky()
    {
        var original = _eye.GlobalTransform;
        var coast = new Vector3(-24, 1, 45);
        _eye.LookAtFromPosition(coast, coast + new Vector3(0.4f, 0.55f, -1));
        PlaceAtDepth(1.2f);
        _water.CameraRelocated(_eye);
        _water._Process(0);
        await CheckNativeDive();
        using var dive = await Frame();
        await CheckCappedAscent();
        CentreWaterline();
        await CheckFirstSkyFrame("first sky at the waterline");
        PlaceAtDepth(-_water.WaterlineHysteresis - 0.005f);
        _water._Process(1.0 / 60);
        await CheckFirstSkyFrame("surfacing", savePreview: OS.GetCmdlineUserArgs().Contains("--capture"));
        PlaceAtDepth(1.2f);
        _water._Process(1.0 / 60);
        await CheckNativeDive();
        using var redive = await Frame();
        _eye.RotateY(Mathf.DegToRad(35f));
        _water._Process(1.0 / 60);
        using var turned = await Frame();
        PlaceAtDepth(-0.8f);
        _water._Process(1.0 / 60);
        await CheckFirstSkyFrame("rapid resurfacing after an underwater turn");
        RestoreCamera(original);
    }

    private async Task CheckCappedAscent()
    {
        PlaceAtDepth(0.45f);
        var split = _water.GetNode<WaterlineView>("WaterlineView");
        _water._Process(1.0 / 60);
        if (split.RendersFullResolution || !split.Visible)
            throw new InvalidOperationException("The covered ascent must restore the capped underwater view.");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private async Task CheckNativeDive()
    {
        var split = _water.GetNode<WaterlineView>("WaterlineView");
        var capture = split.GetNode<SubViewport>("Capture");
        var full = split.GetNode<SubViewport>("FullCapture");
        var size = capture.Size;
        for (int frame = 0; frame < 8; frame++)
        {
            _water._Process(1.0 / 60);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        var expected = (Vector2I)(Root.GetTexture().GetSize() * Root.Scaling3DScale).Floor();
        if (!split.RendersFullResolution || !split.Visible || Root.GetCamera3D() != _eye || full.Size != expected
            || full.RenderTargetUpdateMode != SubViewport.UpdateMode.Always
            || capture.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled || capture.Size != size)
            throw new InvalidOperationException("A stable dive must render at the configured 3D resolution with the capped target parked.");
    }

    private async Task CheckCaptureReclamation()
    {
        const float DryHeight = 3f;
        const float DiveDepth = 1.3f;
        const double Step = 1d / 60d;
        const double IdleSeconds = 2d;
        var original = _eye.GlobalTransform;
        var split = _water.GetNode<WaterlineView>("WaterlineView");
        var capped = split.GetNode<SubViewport>("Capture");
        var native = split.GetNode<SubViewport>("FullCapture");
        PlaceAtDepth(DiveDepth);
        _water._Process(Step);
        await CheckNativeDive();
        PlaceAtDepth(-DryHeight);
        _water._Process(IdleSeconds);
        RequireReleased(capped);
        RequireReleased(native);
        _water._Process(Step);
        RequireReleased(capped);
        PlaceAtDepth(DiveDepth);
        _water._Process(Step);
        await CheckFirstWetFrame("plunge after capture reclamation");
        await CheckNativeDive();
        RestoreCamera(original);
    }

    private static void RequireReleased(SubViewport capture)
    {
        var minimumViewportSize = new Vector2I(2, 2);
        if (capture.Size != minimumViewportSize || capture.PositionalShadowAtlasSize != 0 ||
            capture.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled)
            throw new InvalidOperationException($"Idle water viewport {capture.Name} retained {capture.Size}, " +
                $"shadow atlas {capture.PositionalShadowAtlasSize}, mode {capture.RenderTargetUpdateMode}.");
    }

    private async Task CheckFirstSkyFrame(string stage, bool savePreview = false)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var first = Root.GetTexture().GetImage();
        if (savePreview) SaveSkyPreview("first");
        using var settled = await Frame();
        if (savePreview) SaveSkyPreview("settled");
        // The upper strip is entirely above the wave for both the half-wet and fully surfaced poses.
        var sky = new Rect2(0.05f, 0.02f, 0.90f, 0.18f);
        float difference = Difference(first, settled, sky);
        GD.Print($"{stage}: first / settled sky RGB difference {difference:F6}.");
        if (difference > 0.008f)
            throw new InvalidOperationException($"The sky changed brightness while the camera was stationary at {stage}.");
    }

    private void SaveSkyPreview(string exposure)
    {
        using var image = SdrReferenceCapture.Read(Root);
        if (image.SavePng($"res://.godot/wet-lens-exit-{exposure}.png") != Error.Ok)
            throw new InvalidOperationException($"Cannot save the {exposure} sky on surfacing.");
    }

    private async Task CheckPlunge(Image dry)
    {
        var original = _eye.GlobalTransform;
        float skim = await MeasurePlunge(dry, 8f);
        RestoreCamera(original);
        float plunge = await MeasurePlunge(dry, 0.016f);
        GD.Print($"Mean plunge RGB difference: grazing={skim:F6}, fast={plunge:F6}.");
        if (!(skim > 0 && plunge > 1.6f * skim))
            throw new InvalidOperationException("Fast entries must entrain more air than a slow crossing.");
        RestoreCamera(original);
    }

    private async Task<float> MeasurePlunge(Image dry, float seconds)
    {
        PlaceAtDepth(-0.25f);
        _water.CameraRelocated(_eye);
        _water._Process(0.016);
        PlaceAtDepth(1.2f);
        _water._Process(seconds);
        _lens.AdvanceHeld(0.09);
        using var first = await Frame();
        _lens.AdvanceHeld(0.14);
        using var rising = await Frame();
        float motion = Difference(first, rising);
        if (!_water.IsSubmerged || motion < 0.00001f)
            throw new InvalidOperationException($"Entrained air must move after entry: motion={motion}, submerged={_water.IsSubmerged}, depth={_water.DepthBelowSurface}, visible={_lens.Visible}.");
        return Difference(first, dry);
    }

    private void CentreWaterline()
    {
        var centre = _eye.ProjectPosition(_eye.GetViewport().GetVisibleRect().Size / 2f, _eye.Near);
        float height = _water.Surface.GetNode<Ocean>("Sea").SampleRenderedHeight(new Vector2(centre.X, centre.Z));
        _eye.GlobalPosition += Vector3.Up * (height - centre.Y);
        _water._Process(0.016);
    }

    private async Task CheckSplitViews()
    {
        var original = _eye.GlobalTransform;
        var split = _water.GetNode<WaterlineView>("WaterlineView");
        var capture = split.GetNode<SubViewport>("Capture");
        var warmedSize = capture.Size;
        _eye.GlobalRotation = Vector3.Zero;
        PlaceAtDepth(-1.2f);
        _water.CameraRelocated(_eye);
        _water._Process(0);
        float hysteresis = _water.WaterlineHysteresis;
        // Approach the same wave from both sides, including a rolled camera below the surface.
        _water.WaterlineHysteresis = 0.3f;
        CentreWaterline();
        if (_water.IsSubmerged) throw new InvalidOperationException("Expected to approach the wave from the air.");
        await CheckSplitFrame(split, new Rect2(0.43f, 0.03f, 0.14f, 0.12f), new Rect2(0.43f, 0.85f, 0.14f, 0.12f));
        PlaceAtDepth(1.2f);
        _water.CameraRelocated(_eye);
        _water._Process(0);
        _eye.RotateObjectLocal(Vector3.Back, Mathf.Pi / 2);
        CentreWaterline();
        if (!_water.IsSubmerged) throw new InvalidOperationException("Expected to approach the wave from below.");
        await CheckSplitFrame(split, new Rect2(0.85f, 0.43f, 0.12f, 0.14f), new Rect2(0.03f, 0.43f, 0.12f, 0.14f));
        _water.WaterlineHysteresis = hysteresis;
        RestoreCamera(original);
        if (Root.Disable3D || split.Visible || capture.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled
            || capture.Size != warmedSize || warmedSize.X < 3)
            throw new InvalidOperationException("A camera cut to dry land must park the warmed target without resizing it.");
    }

    private async Task CheckSplitFrame(WaterlineView split, Rect2 air, Rect2 water)
    {
        var mat = (ShaderMaterial)split.GetNode<ColorRect>("Split").Material;
        var depths = mat.GetShaderParameter("corner_depth_m");
        if (!split.Visible) throw new InvalidOperationException($"Expected both media, depths {depths}, eye {_eye.GlobalPosition}, submerged {_water.IsSubmerged}.");
        using var both = await Frame();
        split.Hide();
        using var mainOnly = await Frame();
        split.Show();
        float primary = Difference(both, mainOnly, air);
        float secondary = Difference(both, mainOnly, water);
        GD.Print($"Half-wet RGB difference, primary={primary:F6}, secondary={secondary:F6}, submerged={_water.IsSubmerged}, depths={depths}.");
        if (!(secondary > 0.003f && primary < 0.15f * secondary))
            throw new InvalidOperationException("Only the portion across the waterline may receive the other camera's environment.");
    }

    private async Task CaptureSeaCrossing()
    {
        var original = _eye.GlobalTransform;
        _eye.LookAtFromPosition(new Vector3(-24, 1, 45), new Vector3(-12, 2.5f, 22));
        PlaceAtDepth(-0.65f);
        _water.CameraRelocated(_eye);
        _water._Process(0);
        foreach (var (name, depth, elapsed) in new[] { ("contact", 0f, 0.016), ("plunge", 0.32f, 0.10),
            ("submerged", 1.8f, 1.5), ("emerge", -0.22f, 0.18), ("runoff", -0.62f, 0.85) })
        {
            if (name == "contact") CentreWaterline();
            else PlaceAtDepth(depth);
            _water._Process(elapsed);
            using var settled = await Frame();
            using var image = SdrReferenceCapture.Read(Root);
            if (image.SavePng($"res://.godot/wet-lens-{name}.png") != Error.Ok)
                throw new InvalidOperationException($"Cannot save the {name} view.");
            if (name == "contact") await CaptureRecoveredContact();
        }
        RestoreCamera(original);
    }

    private async Task CaptureOpenWater()
    {
        var original = _eye.GlobalTransform;
        var coast = new Vector3(-24f, 1f, 45f);
        _eye.LookAtFromPosition(coast, coast + new Vector3(-0.12f, 0.28f, 1f));
        PlaceAtDepth(3.2f);
        _water.CameraRelocated(_eye);
        _water._Process(0.12);
        using var ready = await Frame();
        using var image = SdrReferenceCapture.Read(Root);
        if (image.SavePng("res://.godot/wet-lens-open-water.png") != Error.Ok)
            throw new InvalidOperationException("Cannot save the open-water lighting view.");
        RestoreCamera(original);
    }

    private async Task CaptureRecoveredContact()
    {
        _lens.AdvanceHeld(0.24);
        using var settled = await Frame();
        using var image = SdrReferenceCapture.Read(Root);
        if (image.SavePng("res://.godot/wet-lens-refocused.png") != Error.Ok)
            throw new InvalidOperationException("Cannot save the refocused waterline.");
    }

    private async Task FreezeCoast()
    {
        // Freeze the scenery below the lens so moving waves cannot count as refraction.
        using var image = await Frame();
        var plate = new TextureRect { Texture = ImageTexture.CreateFromImage(image), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
        _visit.GetNode<CanvasLayer>("PaintFinish").AddChild(plate);
        plate.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }

    private void CheckCrossings()
    {
        PlaceAtDepth(-0.8f);
        _water._Process(0.016);
        int before = _crossings;
        PlaceAtDepth(1.6f);
        _water._Process(0.016);
        if (!_water.IsSubmerged || !_lens.Visible)
            throw new InvalidOperationException("Physical entry must start a plunge film.");
        _lens.AdvanceHeld(1.0);
        _water._Process(1.5);
        PlaceAtDepth(-0.8f);
        _water._Process(0.016);
        if (_water.IsSubmerged || !_lens.Visible || _crossings != before + 2)
            throw new InvalidOperationException("Physical surfacing must leave a fresh wet lens.");
    }

    private async Task CheckDrying(Image dry)
    {
        if (OS.GetCmdlineUserArgs().Contains("--sequence"))
            await CaptureFlow();
        await DrainFor(0.70f);
        using var flowing = await Frame();
        await DrainFor(0.60f);
        using var wet = await Frame();
        VerifyFlow(dry, flowing, wet);
        await CheckDispersion(dry, wet);
        await DrainFor(1.95f);
        using var fading = await Frame();
        await DrainFor(1.3f);
        using var clear = await Frame();
        float held = Difference(wet, dry), late = Difference(fading, dry), clearError = Difference(clear, dry);
        GD.Print($"Lens mean RGB difference: held={held:F6}, fading={late:F6}, dry={clearError:F6}");
        if (!(held > 0.0002f && late > 0 && late < held && clearError < 0.00001f && !_lens.Visible))
            throw new InvalidOperationException("Retained drops must refract the scene, fade and fully clear.");
        if (OS.GetCmdlineUserArgs().Contains("--capture"))
            wet.SavePng("res://.godot/wet-lens-held.png");
    }

    private async Task CheckDispersion(Image dry, Image wet)
    {
        var material = (ShaderMaterial)_lens.GetNode<ColorRect>("Film").Material;
        float pixels = (float)material.GetShaderParameter("dispersion_pixels");
        material.SetShaderParameter("dispersion_pixels", 0.0f);
        using var achromatic = await Frame();
        material.SetShaderParameter("dispersion_pixels", pixels);
        float separation = Difference(achromatic, wet);
        GD.Print($"Wet edge dispersion {separation:F8}, wet scene difference {Difference(wet, dry):F6}.");
        if (!(separation > 0 && separation < 0.25f * Difference(wet, dry)))
            throw new InvalidOperationException("Water dispersion must be visible but weaker than refraction.");
    }

    private async Task DrainFor(float seconds)
    {
        int steps = Mathf.CeilToInt(seconds * 60);
        for (int i = 0; i < steps; i++)
        {
            _lens.AdvanceHeld(seconds / steps);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
    }

    private static void VerifyFlow(Image dry, Image earlier, Image later)
    {
        float motion = Difference(earlier, later);
        if (motion <= 0.0001f || Difference(later, dry) <= 0.0001f)
            throw new InvalidOperationException("Retained tracks must move and continue refracting after sheet drainage.");
    }

    private async Task CaptureFlow()
    {
        const string folder = "res://.godot/wet-lens-frames";
        if (DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(folder)) != Error.Ok)
            throw new InvalidOperationException("Cannot create lens preview directory.");
        const int framesPerSecond = 15;
        for (int frame = 0; frame <= framesPerSecond * 6; frame++)
        {
            using var image = await Frame();
            if (image.SavePng($"{folder}/{frame:D3}.png") != Error.Ok)
                throw new InvalidOperationException("Cannot save lens preview frame.");
            if (_lens.Visible)
                _lens.AdvanceHeld(1.0 / framesPerSecond);
        }
        // Restore a freshly surfaced lens for the timed assertions.
        CheckCrossings();
    }

    private void CheckCameraCut()
    {
        int before = _crossings;
        CheckCrossings();
        PlaceAtDepth(1.6f);
        _water._Process(0.016);
        _lens.AdvanceHeld(1.0);
        if (!_water.IsSubmerged || _lens.Visible)
            throw new InvalidOperationException("Re-immersion must wash away the previous retained drops.");
        _visit.Frame(_visit.Viewpoints.GetNode<ObservationPoint>("LanternApproach"));
        _water._Process(0.016);
        if (_water.IsSubmerged || _lens.Visible || _crossings != before + 3)
            throw new InvalidOperationException("A cut from the reef to land must restore dry optics silently.");
    }

    private async Task<Image> Frame()
    {
        for (int i = 0; i < 3; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private static float Difference(Image current, Image dry, Rect2? region = null)
    {
        Rect2 area = region ?? new Rect2(0, 0, 1, 1);
        float sum = 0;
        int samples = 0;
        for (int y = (int)(area.Position.Y * dry.GetHeight()); y < area.End.Y * dry.GetHeight(); y += 2)
        for (int x = (int)(area.Position.X * dry.GetWidth()); x < area.End.X * dry.GetWidth(); x += 2)
        {
            var delta = current.GetPixel(x, y) - dry.GetPixel(x, y);
            sum += Mathf.Abs(delta.R) + Mathf.Abs(delta.G) + Mathf.Abs(delta.B);
            samples++;
        }
        return sum / (3 * samples);
    }
}
