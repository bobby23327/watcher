using Godot;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class PatrolStormOpticsRender : AsyncSceneTest
{
    private const int ParticleSlots = 1536, TrailSlots = 4096;
    private const int ImpactRow = 4;
    private const float MinImpactRadius = 0.025f, MaxImpactRadius = 0.070f;
    private const float Step = 1f / 30f;
    private PatrolStormOptics _lens;
    private ShaderMaterial _drops, _trails, _scatter, _sheet;
    private readonly Vector2 _wind = new(17, 0);
    private static readonly Rect2 Whole = new(0, 0, 1, 1);
    private const string BeginMarker = "rain_compute_begin_";
    private const string EndMarker = "rain_compute_end";
    private int _profileSample = -1;
    private readonly ConcurrentDictionary<int, (double Gpu, double Cpu)> _cost = new();

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Storm optics requires Forward+ graphics.");
        var plate = new TextureRect { Texture = Chart(), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
        Root.AddChild(plate);
        plate.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        bool profile = Array.IndexOf(OS.GetCmdlineUserArgs(), "--profile") >= 0;
        using var dryPlate = profile ? null : await Frame();
        double initialPipelines = Performance.GetMonitor(Performance.Monitor.PipelineCompilationsCanvas);
        if (profile) RenderingServer.FramePreDraw += MarkComputeStart;
        _lens = GD.Load<PackedScene>("res://game/storm_optics/storm_optics.tscn").Instantiate<PatrolStormOptics>();
        Root.AddChild(_lens);
        _drops = Material("Drops");
        _trails = Material("Runoff");
        _scatter = Material("LightScatter");
        _sheet = Material("ThinFilm");
        if (profile)
            await ProfileDownpour();
        else
        {
            await VerifyDryPreparation(dryPlate, initialPipelines);
            await VerifyOptics();
        }
        Quit();
    }

    private async Task VerifyDryPreparation(Image dryPlate, double initialPipelines)
    {
        await DrawFrame();
        using var drawn = Root.GetTexture().GetImage();
        if (_lens.Visible || !dryPlate.GetData().AsSpan().SequenceEqual(drawn.GetData()))
            throw new InvalidOperationException("Preparing the rain canvas altered the dry view.");
        double prepared = Performance.GetMonitor(Performance.Monitor.PipelineCompilationsCanvas) - initialPipelines;
        int programs = _lens.GetChildren().OfType<CanvasItem>().Count(item => item.Material is ShaderMaterial);
        if (prepared < programs)
            throw new InvalidOperationException($"The dry draw prepared only {prepared} of the rain canvas pipelines.");
    }

    private ShaderMaterial Material(string node) => (ShaderMaterial)_lens.GetNode<CanvasItem>(node).Material;

    private async Task VerifyOptics()
    {
        foreach (var size in new[] { new Vector2I(640, 360), new Vector2I(896, 560) })
        {
            Root.Size = size;
            _lens.Reset();
            using var dry = await Frame();
            await CheckRain(dry);
            await CheckMerging();
            await CheckDownstreamPulse(dry);
            await CheckSlidingFrames();
            await CheckContact(dry);
            await CheckImpactBlur(dry);
            await CheckOvercastBead();
            await CheckLightScatter();
            await CheckFilmFrames(dry);
            await CheckFilmPool(dry);
        }
        GD.Print("GPU rain deposition, collection, runoff, flow refraction, scattering and drying passed.");
    }

    private static Texture2Drd State(ShaderMaterial material, string name) =>
        material.GetShaderParameter(name).AsGodotObject() as Texture2Drd
        ?? throw new InvalidOperationException($"Missing GPU rain state texture {name}.");

    private static Image Read(ShaderMaterial material, string name, Vector2I size, Image.Format format)
    {
        var image = State(material, name).GetImage();
        if (image == null || image.GetSize() != size || image.GetFormat() != format)
            throw new InvalidOperationException($"Cannot read {name} as {size} {format}.");
        return image;
    }

    private Image Particles() => Read(_drops, "glass_particles", new Vector2I(ParticleSlots, WetGlassGpu.BeadRows), Image.Format.Rgbaf);
    private static Image NewParticleState() => Image.CreateEmpty(ParticleSlots, WetGlassGpu.BeadRows, false, Image.Format.Rgbaf);
    private Image Trails() => Read(_trails, "glass_trails", new Vector2I(TrailSlots, 3), Image.Format.Rgbaf);
    private Image Film() => Read(_sheet, "lens_flow", new Vector2I(48, 28), Image.Format.Rgbah);

    private async Task ProfileDownpour()
    {
        // The two callbacks surround the solver's FramePreDraw subscription in signal order.
        RenderingServer.FramePreDraw += MarkComputeEnd;
        Root.Size = new Vector2I(1280, 720);
        var viewport = Root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
        for (int i = 0; i < 480; i++)
        {
            _lens.Advance(1f / 60f, 0.65f, _wind);
            await DrawFrame();
        }
        var cpu = new double[240];
        var gpu = new double[cpu.Length];
        for (int i = -60; i < cpu.Length; i++)
        {
            _profileSample = i;
            long start = Stopwatch.GetTimestamp();
            _lens.Advance(1f / 60f, 0.65f, _wind);
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            await DrawFrame();
            if (i < 0) continue;
            cpu[i] = ms;
            gpu[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
        }
        _profileSample = -1;
        int latency = (int)RenderingServer.GetRenderingDevice().GetFrameDelay();
        for (int i = 0; i < latency + 3; i++) await DrawFrame();
        RenderingServer.FramePreDraw -= MarkComputeStart;
        RenderingServer.FramePreDraw -= MarkComputeEnd;
        ReportProfile(cpu, gpu);
    }

    private void ReportProfile(double[] cpu, double[] gpu)
    {
        using var particles = Particles();
        using var trails = Trails();
        var solveGpu = new double[cpu.Length];
        var submitCpu = new double[cpu.Length];
        for (int i = 0; i < cpu.Length; i++)
        {
            if (!_cost.TryGetValue(i, out var elapsed))
                throw new InvalidOperationException($"Missing completed rain compute markers for sample {i}.");
            solveGpu[i] = elapsed.Gpu;
            submitCpu[i] = elapsed.Cpu;
        }
        Array.Sort(cpu);
        Array.Sort(gpu);
        Array.Sort(solveGpu);
        Array.Sort(submitCpu);
        if (cpu[228] <= 0 || gpu[228] <= 0 || solveGpu[228] <= 0 || submitCpu[228] <= 0)
            throw new InvalidOperationException("The CPU and GPU profile must contain positive timings at the 95th percentile.");
        float time = _trails.GetShaderParameter("glass_time").AsSingle();
        GD.Print($"65 mm/h, {Root.Size}, {CountDrops(particles)} beads, {CountStrips(trails, time)} strips, " +
            $"CPU Advance p50/p95 {cpu[120]:F3}/{cpu[228]:F3} ms, render-thread submit {submitCpu[120]:F3}/{submitCpu[228]:F3} ms, " +
            $"rain compute GPU {solveGpu[120]:F3}/{solveGpu[228]:F3} ms, chart + lens viewport GPU {gpu[120]:F3}/{gpu[228]:F3} ms.");
    }

    private void MarkComputeStart()
    {
        int sample = _profileSample;
        if (sample >= 0) RenderingServer.CallOnRenderThread(Callable.From(() =>
            RenderingServer.GetRenderingDevice().CaptureTimestamp(BeginMarker + sample)));
    }

    private void MarkComputeEnd()
    {
        int sample = _profileSample;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            var rd = RenderingServer.GetRenderingDevice();
            if (sample >= 0) rd.CaptureTimestamp(EndMarker);
            CollectTimestamps(rd);
        }));
    }

    private void CollectTimestamps(RenderingDevice rd)
    {
        int frame = -1;
        ulong gpu = 0, cpu = 0;
        uint count = rd.GetCapturedTimestampsCount();
        for (uint i = 0; i < count; i++)
        {
            string name = rd.GetCapturedTimestampName(i);
            if (name.StartsWith(BeginMarker, StringComparison.Ordinal))
            {
                frame = int.Parse(name.AsSpan(BeginMarker.Length));
                cpu = rd.GetCapturedTimestampCpuTime(i);
                gpu = rd.GetCapturedTimestampGpuTime(i);
            }
            if (name == EndMarker && frame >= 0)
            {
                // RD driver GPU timestamps use nanoseconds, host capture uses microseconds.
                _cost[frame] = ((rd.GetCapturedTimestampGpuTime(i) - gpu) / 1e6,
                    (rd.GetCapturedTimestampCpuTime(i) - cpu) / 1e3);
                return;
            }
        }
    }

    private async Task DrawFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private static ImageTexture Chart()
    {
        using var image = Image.CreateEmpty(320, 180, false, Image.Format.Rgb8);
        for (int y = 0; y < image.GetHeight(); y++)
        for (int x = 0; x < image.GetWidth(); x++)
        {
            bool tile = ((x / 2 + y / 2) % 2) != 0;
            image.SetPixel(x, y, tile ? new Color(0.84f, 0.69f, 0.60f) : new Color(0.12f, 0.21f, 0.25f));
        }
        return ImageTexture.CreateFromImage(image);
    }

    private async Task CheckRain(Image dry)
    {
        _lens.Advance(3, 0.03f, _wind);
        using var drizzle = await Frame();
        using var lightDrops = Particles();
        int few = CountDrops(lightDrops);
        _lens.Reset();
        // Several simulation calls can precede one draw, including a reset and a new storm.
        for (int i = 0; i < 90; i++) _lens.Advance(Step, 0.40f, _wind);
        using var storm = await Frame();
        using var heavyDrops = Particles();
        int many = CountDrops(heavyDrops);
        CheckDistribution(heavyDrops, many);
        CheckImpactProfiles(lightDrops, heavyDrops);
        if (ActiveImpacts(heavyDrops, 3) == 0)
            throw new InvalidOperationException("A downpour must deposit fresh impact blur at rain contacts.");
        var sparse = Change(dry, drizzle, Whole);
        var dense = Change(dry, storm, Whole);
        GD.Print($"Rain {dry.GetSize()} 3mm/h={few} drops {sparse.Coverage:P2}, 40mm/h={many} drops {dense.Coverage:P2}");
        if (!(few > 0 && many > 2 * few && sparse.Coverage > 0 && dense.Coverage > 2 * sparse.Coverage && dense.Coverage < 0.25f))
            throw new InvalidOperationException("Rain rates must yield discrete droplets and leave clear glass between impacts.");
        using var trails = Trails();
        CheckTrailGeometry(trails);
        using var pool = Film();
        if (WaterDepth(pool) <= 0 || LargestMomentum(pool) <= 0)
            throw new InvalidOperationException("GPU rain must feed both depth and momentum into the optical film.");
        await CheckShelter(dry, storm, heavyDrops);
    }

    private static int CountDrops(Image particles)
    {
        int count = 0;
        for (int i = 0; i < particles.GetWidth(); i++)
            if (particles.GetPixel(i, 1).A > 0.5f) count++;
        return count;
    }

    private static int ActiveImpacts(Image particles, float time)
    {
        int count = 0;
        for (int i = 0; i < particles.GetWidth(); i++)
            if (particles.GetPixel(i, ImpactRow).A > time) count++;
        return count;
    }

    private static void CheckImpactProfiles(Image light, Image heavy)
    {
        var drizzle = ImpactStats(light);
        var downpour = ImpactStats(heavy);
        GD.Print($"Impact samples {drizzle.Count}/{downpour.Count}, mean diameter as % of height " +
            $"{200 * drizzle.Mean.X:F2}/{200 * downpour.Mean.X:F2}, mean lifetime {drizzle.Mean.Y:F3}/{downpour.Mean.Y:F3} s.");
        if (downpour.Count <= drizzle.Count || downpour.Mean.X <= drizzle.Mean.X || downpour.Mean.Y <= drizzle.Mean.Y)
            throw new InvalidOperationException("Heavy rain should produce more contacts with larger average footprints and longer recovery.");
    }

    private static (int Count, Vector2 Mean) ImpactStats(Image particles)
    {
        var sum = Vector2.Zero;
        var min = Vector2.One;
        var max = Vector2.Zero;
        int count = 0;
        for (int i = 0; i < particles.GetWidth(); i++)
        {
            var state = particles.GetPixel(i, 2);
            if (state.A == 0) continue;
            var profile = new Vector2(state.B, state.A);
            sum += profile;
            min = min.Min(profile);
            max = max.Max(profile);
            count++;
        }
        if (count < 2 || min.X < MinImpactRadius || max.X > MaxImpactRadius || min.Y < 0.18f || max.Y > 0.55f
            || max.X - min.X < 0.001f || max.Y - min.Y < 0.02f)
            throw new InvalidOperationException($"Expected varied, bounded impact radii and lifetimes, got {min} to {max} in {count} samples.");
        return (count, sum / count);
    }

    private static int CountStrips(Image trails, float time = 0)
    {
        int count = 0;
        for (int i = 0; i < trails.GetWidth(); i++)
        {
            var widths = trails.GetPixel(i, 1);
            if (widths.R + widths.G > 0 && time - widths.B < 3.8f) count++;
        }
        return count;
    }

    private static void CheckDistribution(Image particles, int count)
    {
        int fine = 0, central = 0, sides = 0;
        for (int i = 0; i < particles.GetWidth(); i++)
        {
            if (particles.GetPixel(i, 1).A < 0.5f) continue;
            var p = particles.GetPixel(i, 0);
            if (p.B < 0.0045f) fine++;
            if (p.G < 0.30f || p.G >= 0.70f) continue;
            if (p.R >= 0.34f && p.R < 0.66f) central++;
            if (p.R < 0.16f || p.R >= 0.84f) sides++;
        }
        GD.Print($"Equal-area bead counts, centre {central}, sides {sides}.");
        if (count < 240 || fine < count * 0.65f || central == 0 || central >= sides * 0.53f)
            throw new InvalidOperationException("The central sightline should retain occasional beads and fewer arrivals than the sides.");
    }

    private static void CheckTrailGeometry(Image trails)
    {
        var ends = new Dictionary<(float, Vector2), float>();
        var starts = new List<(float Seed, Vector2 From, float Slope)>();
        for (int i = 0; i < trails.GetWidth(); i++)
        {
            var w = trails.GetPixel(i, 1);
            if (w.R + w.G <= 0) continue;
            var p = trails.GetPixel(i, 0);
            var a = new Vector2(p.R, p.G);
            var b = new Vector2(p.B, p.A);
            if (b.Y <= a.Y || w.R < 0 || w.G < 0)
                throw new InvalidOperationException("Wet segments must have a downward tangent and non-negative bank widths.");
            float slope = (b.X - a.X) / (b.Y - a.Y);
            ends[(w.A, b)] = slope;
            starts.Add((w.A, a, slope));
        }
        foreach (var (seed, a, slope) in starts)
            if (ends.TryGetValue((seed, a), out var previous) && Mathf.Abs(slope - previous) > 0.001f) return;
        throw new InvalidOperationException($"Missing a continuous, bending runoff track in {starts.Count} live segments.");
    }

    private static float WaterDepth(Image film)
    {
        float depth = 0;
        for (int y = 0; y < film.GetHeight(); y++)
        for (int x = 0; x < film.GetWidth(); x++) depth += film.GetPixel(x, y).B;
        return depth;
    }

    private static float LargestMomentum(Image film)
    {
        float peak = 0;
        for (int y = 0; y < film.GetHeight(); y++)
        for (int x = 0; x < film.GetWidth(); x++)
        {
            var state = film.GetPixel(x, y);
            peak = Mathf.Max(peak, Mathf.Abs(state.R) + Mathf.Abs(state.G));
        }
        return peak;
    }

    private async Task CheckShelter(Image dry, Image storm, Image before)
    {
        _lens.Advance(0.35f, 0, _wind);
        using var draining = await Frame();
        using var after = Particles();
        int still = 0;
        for (int i = 0; i < before.GetWidth(); i++)
        {
            if (after.GetPixel(i, 1).A == 0) continue;
            var old = before.GetPixel(i, 0);
            var p = after.GetPixel(i, 0);
            if (before.GetPixel(i, 1).A == 0 || p.A != old.A)
                throw new InvalidOperationException("Shelter must stop new arrivals immediately.");
            if (after.GetPixel(i, 1).A != 1 || before.GetPixel(i, 1).A != 1) continue;
            if (p.R != old.R || p.G != old.G)
                throw new InvalidOperationException("An attached bead moved before release.");
            still++;
        }
        if (!_lens.Visible || still == 0 || Change(storm, draining, Whole).Coverage < 0.001f)
            throw new InvalidOperationException("Sheltering should retain pinned beads while wet streaks advance.");
        _lens.Advance(30, 0, _wind);
        await CheckCleared(dry);
        _lens.Advance(1, 0.65f, _wind);
        _lens.Reset();
        await CheckCleared(dry);
    }

    private async Task CheckCleared(Image dry)
    {
        using var clear = await Frame();
        using var p = Particles();
        using var t = Trails();
        using var f = Film();
        if (_lens.Visible || Change(dry, clear, Whole).Coverage != 0 || CountDrops(p) != 0 || ActiveImpacts(p, 0) != 0
            || CountStrips(t) != 0 || WaterDepth(f) != 0)
            throw new InvalidOperationException("Dry or reset glass must clear all GPU history and reproduce the background.");
    }

    private static void Bead(Image p, int slot, Vector2 pos, float radius, float seed, float age, bool sliding)
    {
        p.SetPixel(slot, 0, new Color(pos.X, pos.Y, radius, seed));
        p.SetPixel(slot, 1, new Color(age, 0, 1, sliding ? 2 : 1));
        p.SetPixel(slot, 2, new Color(sliding ? 0.2f : 0, 0, 0, 0));
        p.SetPixel(slot, 3, new Color(pos.X, pos.Y, radius, age));
    }

    private async Task CheckSlidingFrames()
    {
        _lens.Advance(0, 0.03f, _wind);
        await DrawFrame();
        using var state = NewParticleState();
        Bead(state, 0, new Vector2(0.5f, 0.45f), 0.012f, 0.37f, 0.7f, true);
        await UploadState(_drops, "glass_particles", state);
        _lens.Advance(Step, 0, _wind);
        var patch = new Rect2(0.485f, 0.42f, 0.03f, 0.067f);
        using var start = await Frame();
        using var quarter = await DryingFrame(Step / 4);
        using var half = await DryingFrame(Step / 4);
        using var threeQuarters = await DryingFrame(Step / 4);
        float first = Change(start, quarter, patch).Mean, second = Change(quarter, half, patch).Mean;
        float third = Change(half, threeQuarters, patch).Mean;
        GD.Print($"Sliding bead at 120 Hz, successive image differences {first:F4}, {second:F4}, {third:F4}.");
        if (Mathf.Min(first, Mathf.Min(second, third)) < 0.0005f)
            throw new InvalidOperationException("A sliding head must advance visibly between consecutive simulation ticks.");
        _lens.Reset();
        await DrawFrame();
    }

    private Task<Image> DryingFrame(float seconds)
    {
        _lens.Advance(seconds, 0, _wind);
        return Frame();
    }

    private async Task CheckMerging()
    {
        _lens.Advance(Step, 0.40f, _wind);
        await DrawFrame();
        using var input = NewParticleState();
        Bead(input, 0, new Vector2(0.2f, 0.4f), 0.005f, 0.14f, 0.8f, false);
        Bead(input, 1, new Vector2(0.202f, 0.4f), 0.005f, 0.29f, 0.5f, false);
        Bead(input, 2, new Vector2(0.6f, 0.3f), 0.009f, 0.44f, 0.8f, true);
        Bead(input, 3, new Vector2(0.6f, 0.310f), 0.004f, 0.56f, 0.5f, false);
        await UploadState(_drops, "glass_particles", input);
        _lens.Advance(Step, 0, _wind);
        await DrawFrame();
        using var result = Particles();
        if (CountDrops(result) != 2 || result.GetPixel(0, 0).B < 0.0058f || result.GetPixel(2, 0).B <= 0.00905f ||
            result.GetPixel(1, 1).A != 0 || result.GetPixel(3, 1).A != 0)
            throw new InvalidOperationException("Both a pinned bead and a sliding front must collect the volume they touch.");
        _lens.Reset();
        await DrawFrame();
    }

    private static async Task UploadState(ShaderMaterial material, string name, Image input)
    {
        var texture = State(material, name).TextureRdRid;
        var bytes = input.GetData();
        var upload = new TaskCompletionSource<Error>(TaskCreationOptions.RunContinuationsAsynchronously);
        RenderingServer.CallOnRenderThread(Callable.From(() =>
            upload.SetResult(RenderingServer.GetRenderingDevice().TextureUpdate(texture, 0, bytes))));
        if (await upload.Task != Error.Ok) throw new InvalidOperationException($"Could not seed {name} on the GPU.");
    }

    private async Task CheckDownstreamPulse(Image dry)
    {
        const int first = 1901, second = first + 1;
        _lens.Advance(0, 0.03f, _wind);
        _lens.Advance(1.7f, 0, _wind);
        await DrawFrame();
        using var path = Image.CreateEmpty(TrailSlots, 3, false, Image.Format.Rgbaf);
        SetSegment(path, first, 0.32f, 0.44f, 0, 0, 1);
        SetSegment(path, second, 0.44f, 0.56f, 1.6f, first + 1, 0);
        await UploadState(_trails, "glass_trails", path);
        _lens.Advance(Step, 0, _wind);
        using var running = await Frame();
        using var widths = Trails();
        if (widths.GetPixel(first, 2).A >= 1 || widths.GetPixel(second, 2).A < 0.015f ||
            widths.GetPixel(second, 1).R <= path.GetPixel(second, 1).R * 1.015f)
            throw new InvalidOperationException("An upstream pulse must transfer water and widen the connected segment.");
        _lens.Advance(2.4f, 0, _wind);
        using var receded = await Frame();
        var upper = new Rect2(0.49f, 0.34f, 0.02f, 0.08f);
        var lower = new Rect2(0.49f, 0.46f, 0.02f, 0.08f);
        if (Change(dry, running, upper).Coverage < 0.15f || Change(dry, receded, upper).Coverage != 0 ||
            Change(dry, receded, lower).Coverage < 0.05f)
            throw new InvalidOperationException("The older upstream film must dry while its downstream continuation still refracts.");
        _lens.Reset();
        await DrawFrame();
    }

    private static void SetSegment(Image trail, int slot, float from, float to, float born, int link, float pulse)
    {
        const float width = 0.009f;
        trail.SetPixel(slot, 0, new Color(0.5f, from, 0.5f, to));
        trail.SetPixel(slot, 1, new Color(width * (1 + pulse), width * (1 + pulse), born, 0.37f));
        trail.SetPixel(slot, 2, new Color(link, width, width, pulse));
    }

    private async Task CheckContact(Image dry)
    {
        _lens.Show();
        using var bead = NewParticleState();
        Bead(bead, 0, Vector2.One * 0.5f, 0.0069f, 0.17f, 0.04f, false);
        using var texture = ImageTexture.CreateFromImage(bead);
        var original = _drops.GetShaderParameter("glass_particles");
        _drops.SetShaderParameter("glass_particles", texture);
        using var hit = await Frame();
        Bead(bead, 0, Vector2.One * 0.5f, 0.0069f, 0.17f, 0.4f, false);
        texture.Update(bead);
        using var settled = await Frame();
        var centre = new Rect2(0.4975f, 0.495f, 0.005f, 0.01f);
        float softened = Change(hit, settled, centre).Mean;
        float fresh = Contrast(hit, centre), held = Contrast(settled, centre);
        GD.Print($"Lens contact change={softened:F5}, fresh contrast={fresh:F5}, held={held:F5}.");
        if (softened <= 0.001f || fresh >= 0.96f * held || Change(dry, hit, new Rect2(0.02f, 0.1f, 0.42f, 0.82f)).Coverage != 0)
            throw new InvalidOperationException("A fresh bead must change local refraction and keep adjacent dry glass clear.");
        Bead(bead, 0, Vector2.One * 0.5f, 0.0069f, 0.17f, 0.4f, true);
        texture.Update(bead);
        using var sliding = await Frame();
        if (Change(dry, sliding, centre).Mean < 0.01f)
            throw new InvalidOperationException("A released drop must keep a refracting head as it slides.");
        _drops.SetShaderParameter("glass_particles", original);
        _lens.Reset();
    }

    private async Task CheckImpactBlur(Image dry)
    {
        _lens.Advance(0, 0.03f, _wind);
        await DrawFrame();
        using var state = NewParticleState();
        // The original drop has already been absorbed. Its stationary contact should finish clearing independently.
        SeedImpact(state, 0, 0.5f, MaxImpactRadius, 0.55f);
        SeedImpact(state, 1, 0.7f, MinImpactRadius, 0.20f);
        await UploadState(_drops, "glass_particles", state);
        ShowInjectedImpacts();
        using var wet = await Frame();
        await CheckImpactColour();
        await CheckOverlapOrder();
        _lens.Advance(0.28f, 0, _wind);
        ShowInjectedImpacts();
        using var fading = await Frame();
        _lens.Advance(0.32f, 0, _wind);
        ShowInjectedImpacts();
        using var clear = await Frame();
        CheckImpactFrames(dry, wet, fading, clear);
        _lens.Reset();
    }

    private static void CheckImpactFrames(Image dry, Image wet, Image fading, Image clear)
    {
        var centre = new Rect2(0.498f, 0.496f, 0.004f, 0.008f);
        var shoulder = new Rect2(0.498f, 0.541f, 0.004f, 0.006f);
        var shortHit = new Rect2(0.698f, 0.496f, 0.004f, 0.008f);
        float core = Contrast(wet, centre) / Contrast(dry, centre);
        float outer = Contrast(wet, shoulder) / Contrast(dry, shoulder);
        float recovering = Contrast(fading, centre) / Contrast(dry, centre);
        GD.Print($"Impact contrast relative to dry, centre {core:F2}, shoulder {outer:F2}, recovering centre {recovering:F2}.");
        if (core >= 0.18f || outer <= core + 0.20f || outer >= 0.82f || recovering <= core + 0.20f || recovering >= 0.90f)
            throw new InvalidOperationException("Impact blur must fall off radially and restore the original detail over time.");
        var small = Change(dry, wet, shortHit);
        if (small.Mean < 0.004f || Change(fading, dry, shortHit).Coverage != 0)
            throw new InvalidOperationException($"A small contact must visibly soften and clear before the larger one ({small}).");
        float dryStart = 0.5f + MaxImpactRadius;
        if (Change(wet, dry, new Rect2(0, dryStart, 1, 1 - dryStart)).Coverage != 0 || Change(clear, dry, Whole).Coverage != 0)
            throw new InvalidOperationException("Blur must stay inside the capped footprint and clear completely after expiry.");
    }

    private static void SeedImpact(Image state, int slot, float x, float radius, float duration)
    {
        const float settledContactAge = 0.04f;
        state.SetPixel(slot, ImpactRow, new Color(x, 0.5f, 1, duration - settledContactAge));
        state.SetPixel(slot, 2, new Color(0, 0, radius, duration));
    }

    private void ShowInjectedImpacts()
    {
        // Direct texture uploads bypass the solver's draw gate.
        _lens.GetNode<MultiMeshInstance2D>("ImpactBlur").Show();
        _lens.GetNode<BackBufferCopy>("WetGlassCopy").Show();
    }

    private async Task CheckOverlapOrder()
    {
        var impacts = Material("ImpactBlur");
        var original = impacts.GetShaderParameter("glass_particles");
        using var state = NewParticleState();
        SeedImpact(state, 0, 0.50f, MaxImpactRadius, 0.55f);
        SeedImpact(state, 1, 0.51f, MinImpactRadius, 0.24f);
        using var texture = ImageTexture.CreateFromImage(state);
        impacts.SetShaderParameter("glass_particles", texture);
        using var forward = await Frame();
        SeedImpact(state, 1, 0.50f, MaxImpactRadius, 0.55f);
        SeedImpact(state, 0, 0.51f, MinImpactRadius, 0.24f);
        texture.Update(state);
        using var reverse = await Frame();
        var overlap = new Rect2(0.499f, 0.491f, 0.014f, 0.018f);
        if (Change(forward, reverse, overlap).Mean > 0.001f)
            throw new InvalidOperationException("Overlapping contacts must blend independently of their GPU slot order.");
        impacts.SetShaderParameter("glass_particles", original);
    }

    private async Task CheckImpactColour()
    {
        var wall = new ColorRect { Color = new Color(0.25f, 0.33f, 0.49f) };
        Root.AddChild(wall);
        wall.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        using var blurred = await Frame();
        _lens.Hide();
        using var flat = await Frame();
        if (Change(blurred, flat, Whole).Coverage != 0)
            throw new InvalidOperationException("Impact blur must preserve the colour of a uniformly lit surface.");
        _lens.Show();
        wall.Free();
    }

    private async Task CheckOvercastBead()
    {
        var wall = new ColorRect { Color = new Color(0.20f, 0.21f, 0.22f) };
        Root.AddChild(wall);
        wall.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var sky = new ColorRect { Color = new Color(0.52f, 0.49f, 0.44f), Size = Root.GetVisibleRect().Size * new Vector2(1, 0.3f) };
        wall.AddChild(sky);
        using var dry = await Frame();
        using var bead = NewParticleState();
        Bead(bead, 0, Vector2.One * 0.5f, 0.007f, 0.37f, 0.4f, false);
        var original = _drops.GetShaderParameter("glass_particles");
        using var texture = ImageTexture.CreateFromImage(bead);
        _drops.SetShaderParameter("glass_particles", texture);
        _lens.Advance(0, 0.03f, _wind);
        using var wet = await Frame();
        sky.Hide();
        using var shaded = await Frame();
        var footprint = new Rect2(0.496f, 0.491f, 0.008f, 0.018f);
        var relief = Change(dry, wet, footprint);
        var reflectedSky = Change(shaded, wet, footprint);
        GD.Print($"Overcast bead, visible relief {relief.Mean:F4}, reflected sky {reflectedSky.Mean:F4}.");
        if (relief.Mean < 0.010f || reflectedSky.Mean < 0.009f)
            throw new InvalidOperationException("A bead on a dim wall must visibly catch the surrounding sky.");
        await CheckWetImpact(dry, sky);
        _drops.SetShaderParameter("glass_particles", original);
        _lens.Reset();
        wall.Free();
    }

    private async Task CheckWetImpact(Image dry, ColorRect sky)
    {
        sky.Color = Colors.White;
        sky.Show();
        using var bead = await Frame();
        var impacts = Material("ImpactBlur");
        var original = impacts.GetShaderParameter("glass_particles");
        using var state = NewParticleState();
        SeedImpact(state, 0, 0.5f, MaxImpactRadius, 0.55f);
        using var texture = ImageTexture.CreateFromImage(state);
        impacts.SetShaderParameter("glass_particles", texture);
        ShowInjectedImpacts();
        using var blurred = await Frame();
        var patch = new Rect2(0.487f, 0.48f, 0.026f, 0.04f);
        int spread = ReflectedPixelsOutsideBead(dry, bead, blurred, patch);
        GD.Print($"Contact blur spreads the reflection onto {spread} previously clear wall pixels.");
        if (spread < 3 || Change(bead, blurred, patch).Mean < 0.001f)
            throw new InvalidOperationException("A contact must spread the bead's own reflection into the blurred image.");
        impacts.SetShaderParameter("glass_particles", original);
    }

    private static int ReflectedPixelsOutsideBead(Image dry, Image bead, Image blurred, Rect2 region)
    {
        int count = 0;
        for (int y = (int)(dry.GetHeight() * region.Position.Y); y < dry.GetHeight() * region.End.Y; y++)
        for (int x = (int)(dry.GetWidth() * region.Position.X); x < dry.GetWidth() * region.End.X; x++)
        {
            float wall = dry.GetPixel(x, y).R;
            if (bead.GetPixel(x, y).R == wall && blurred.GetPixel(x, y).R > wall + 1.5f / 255f) count++;
        }
        return count;
    }

    private async Task CheckFilmFrames(Image dry)
    {
        _lens.Advance(0, 0.03f, _wind);
        _lens.Advance(Step, 0, _wind);
        await DrawFrame();
        using var water = Image.CreateEmpty(48, 28, false, Image.Format.Rgbah);
        FillFilmPatch(water, 0);
        await UploadState(_sheet, "lens_flow", water);
        using var start = await Frame();
        using var half = await DryingFrame(Step / 2);
        using var threeQuarters = await DryingFrame(Step / 4);
        using var full = await DryingFrame(Step / 4);
        var patch = new Rect2(0.04f, 0.35f, 0.08f, 0.09f);
        float middle = Change(dry, half, patch).Mean, later = Change(dry, threeQuarters, patch).Mean;
        float initial = Change(dry, start, patch).Mean, final = Change(dry, full, patch).Mean;
        using var previous = Read(_sheet, "previous_flow", water.GetSize(), Image.Format.Rgbah);
        GD.Print($"Interpolated film change over dry glass: {initial:F4}, {middle:F4}, {later:F4}, {final:F4}.");
        if (initial > 0.001f || middle < 0.002f || later < middle + 0.002f || final < later * 0.90f
            || previous.GetPixel(4, 11).B != water.GetPixel(4, 11).B)
            throw new InvalidOperationException("A new water deposit must grow across display frames, up to the next solved state.");
        _lens.Reset();
        await DrawFrame();
    }

    private async Task CheckFilmPool(Image dry)
    {
        _lens.Show();
        _lens.GetNode<ColorRect>("ThinFilm").Show();
        var original = _sheet.GetShaderParameter("lens_flow");
        var previous = _sheet.GetShaderParameter("previous_flow");
        var originalTime = _sheet.GetShaderParameter("film_time");
        using var water = Image.CreateEmpty(48, 28, false, Image.Format.Rgbah);
        FillFilmPatch(water, 0.19f);
        using var texture = ImageTexture.CreateFromImage(water);
        _sheet.SetShaderParameter("lens_flow", texture);
        _sheet.SetShaderParameter("previous_flow", texture);
        _sheet.SetShaderParameter("film_time", 0.0f);
        using var right = await Frame();
        var patch = new Rect2(0.04f, 0.35f, 0.08f, 0.09f);
        float margin = Change(dry, right, patch).Coverage;
        if (margin < 0.32f || Change(dry, right, new Rect2(0.30f, 0.20f, 0.40f, 0.60f)).Coverage != 0)
            throw new InvalidOperationException($"A saturated patch must produce continuous local refraction ({margin:P2}).");
        FillFilmPatch(water, -0.19f);
        texture.Update(water);
        await CheckFlowSampling(right, patch);
        await CheckFilmAtHorizon();
        _sheet.SetShaderParameter("lens_flow", original);
        _sheet.SetShaderParameter("previous_flow", previous);
        _sheet.SetShaderParameter("film_time", originalTime);
        _lens.Reset();
    }

    private static void FillFilmPatch(Image image, float speedX)
    {
        for (int y = 8; y < 15; y++)
        for (int x = 1; x < 8; x++)
            image.SetPixel(x, y, new Color(speedX, 0.28f, 1, 0));
    }

    private async Task CheckFilmAtHorizon()
    {
        var wall = new ColorRect { Color = new Color(0.18f, 0.20f, 0.22f) };
        Root.AddChild(wall);
        wall.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        wall.AddChild(new ColorRect { Color = Colors.White, Size = Root.GetVisibleRect().Size * new Vector2(1, 0.40f) });
        using var wet = await Frame();
        _lens.Hide();
        using var dry = await Frame();
        _lens.Show();
        var horizon = new Rect2(0.045f, 0.39f, 0.08f, 0.02f);
        var below = new Rect2(0.045f, 0.45f, 0.08f, 0.04f);
        float nearby = Change(dry, wet, horizon).Mean, distant = Change(dry, wet, below).Mean;
        GD.Print($"Film across a horizon: change on the silhouette {nearby:F4}, in the dark field below {distant:F4}.");
        if (nearby < 0.003f || distant > 0.001f)
            throw new InvalidOperationException("A shallow film must soften the skyline locally without copying it into the dark field.");
        wall.Free();
    }

    private async Task CheckFlowSampling(Image right, Rect2 patch)
    {
        using var left = await Frame();
        _sheet.SetShaderParameter("film_time", 0.45f);
        using var moving = await Frame();
        _sheet.SetShaderParameter("film_time", 1.9999f);
        using var wrap = await Frame();
        float turn = Change(right, left, patch).Mean;
        float travel = Change(left, moving, patch).Mean;
        float seam = Change(left, wrap, patch).Mean;
        GD.Print($"Film refraction: reversed flow {turn:F4}, advancing {travel:F4}, cycle seam {seam:F5}.");
        if (turn < 0.004f || travel < 0.004f || seam > travel * 0.08f)
            throw new InvalidOperationException("The water detail must follow local flow continuously across its phase wrap.");
    }

    private async Task CheckLightScatter()
    {
        var wall = new ColorRect { Color = new Color(0.32f, 0.32f, 0.32f) };
        Root.AddChild(wall);
        wall.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var size = Root.GetVisibleRect().Size;
        var lamp = new ColorRect { Color = new Color(1, 0.93f, 0.79f), Size = Vector2.One * (0.037f * size.Y),
            Position = size * new Vector2(0.515f, 0.45f) };
        wall.AddChild(lamp);
        using var dry = await Frame();
        using var bead = NewParticleState();
        Bead(bead, 0, Vector2.One * 0.5f, 0.011f, 0.93f, 0.30f, false);
        using var texture = ImageTexture.CreateFromImage(bead);
        var original = _scatter.GetShaderParameter("glass_particles");
        _scatter.SetShaderParameter("glass_particles", texture);
        _lens.Show();
        using var lit = await Frame();
        await CheckLightResponse(lamp, dry, lit);
        _scatter.SetShaderParameter("glass_particles", original);
        _lens.Reset();
        wall.Free();
    }

    private async Task CheckLightResponse(ColorRect lamp, Image dry, Image lit)
    {
        var patch = new Rect2(0.455f, 0.48f, 0.11f, 0.11f);
        var glow = Change(dry, lit, patch);
        if (glow.Coverage < 0.08f || Change(dry, lit, new Rect2(0.10f, 0.20f, 0.22f, 0.60f)).Coverage != 0)
            throw new InvalidOperationException($"A nearby lamp must spread light only through the wet footprint: {glow}.");
        lamp.Position = new Vector2(0.15f, 0.20f) * Root.GetVisibleRect().Size;
        using var away = await Frame();
        _lens.Hide();
        using var plate = await Frame();
        if (Change(away, plate, Whole).Coverage != 0)
            throw new InvalidOperationException("The damp lens must lose the halo when the lamp moves away.");
        GD.Print($"Wet light near the lamp: {glow.Mean:F4} mean change; lamp outside footprint: clear.");
    }

    private async Task<Image> Frame()
    {
        for (int i = 0; i < 3; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private static (float Mean, float Coverage) Change(Image a, Image b, Rect2 region)
    {
        float sum = 0;
        int count = 0, changed = 0;
        for (int y = (int)(a.GetHeight() * region.Position.Y); y < a.GetHeight() * region.End.Y; y++)
        for (int x = (int)(a.GetWidth() * region.Position.X); x < a.GetWidth() * region.End.X; x++)
        {
            Color d = a.GetPixel(x, y) - b.GetPixel(x, y);
            float difference = (Mathf.Abs(d.R) + Mathf.Abs(d.G) + Mathf.Abs(d.B)) / 3f;
            sum += difference;
            if (difference > 0.003f) changed++;
            count++;
        }
        return (sum / count, (float)changed / count);
    }

    private static float Contrast(Image source, Rect2 region)
    {
        float sum = 0;
        int count = 0;
        for (int y = (int)(source.GetHeight() * region.Position.Y); y < source.GetHeight() * region.End.Y; y++)
        for (int x = (int)(source.GetWidth() * region.Position.X); x < source.GetWidth() * region.End.X; x++)
        {
            float r = source.GetPixel(x, y).R;
            sum += Mathf.Abs(r - source.GetPixel(x + 1, y).R) + Mathf.Abs(r - source.GetPixel(x, y + 1).R);
            count++;
        }
        return sum / count;
    }
}
