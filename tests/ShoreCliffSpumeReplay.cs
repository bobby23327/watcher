using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreCliffSpumeReplay : ShoreTallImpactReplay
{
    private const string Folder = "res://.godot/shore-cliff-spume/";
    private const string Opacity = "cliff_spume_opacity";
    private const float PhotoAge = 1.55f;
    private const double DayHour = 15.0, LowSunHour = 16.10;
    private static readonly float[] Ages = [0.10f, 0.45f, 0.75f, 1.10f, PhotoAge, 2.05f, 2.65f, 3.20f, 3.80f, 4.55f];
    private readonly bool _film = OS.GetCmdlineUserArgs().Contains("--capture");
    private readonly bool _cycle = OS.GetCmdlineUserArgs().Contains("--capture-cycle");
    private readonly bool _timing = OS.GetCmdlineUserArgs().Contains("--spume-timing");
    private readonly record struct Coverage(int Pixels, Vector2 Centroid, float Mass, float RedBlue);
    private sealed record Footprint(byte[] Delta, Coverage Coverage);

    protected override async Task RunTest()
    {
        SetUpPatrol();
        try
        {
            BindPatrolSpray();
            if (!ImpactMaterial.Shader.GetShaderUniformList().Any(f => f.AsGodotDictionary()["name"].AsString() == Opacity))
                throw new InvalidOperationException("The running shore material has no cliff spume layer.");
            Directory.CreateDirectory(ProjectSettings.GlobalizePath(Folder));
            var hit = await AwaitStrike();
            SetShot(false);
            if (_timing) await MeasureTiming(hit.Event.R);
            else if (_cycle) await RecordCycle(hit.Event.R);
            else await ObserveLife(hit.Event.R);
        }
        finally { Freeze(false); await ReleaseGame(); }
        Quit();
    }

    private async Task RecordCycle(float birth)
    {
        const int framesPerSecond = 20, last = 94;
        int first = Math.Max(0, (int)Math.Ceiling((Clock - birth - 0.002f) * framesPerSecond));
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(Folder + "cycle"));
        for (int i = first; i <= last; i++)
        {
            await Advance(birth + i / (float)framesPerSecond);
            Freeze(true);
            float age = Clock - birth;
            if (Math.Abs(age - i / (float)framesPerSecond) > 0.025f)
                throw new InvalidOperationException($"Crest film skipped the intended phase at frame {i}: {age:F3}s.");
            SetGain(1);
            using var on = await Still();
            SetGain(0);
            using var off = await Still();
            Save(on, $"cycle/{i:D3}-on");
            Save(off, $"cycle/{i:D3}-off");
            SetGain(1);
            Freeze(false);
        }
        GD.Print($"Rock spume film: {last - first + 1} same-phase pairs at {framesPerSecond} fps, " +
            $"wave ages {first / (float)framesPerSecond:F2}..{last / (float)framesPerSecond:F2}s.");
    }

    private void SetGain(float gain)
    {
        ImpactMaterial.SetShaderParameter(Opacity, gain);
        var half = PatrolSpray.GetNodeOrNull<MultiMeshInstance3D>("HalfSpraySheets");
        if (half?.MaterialOverride is ShaderMaterial mat) mat.SetShaderParameter(Opacity, gain);
    }

    private async Task ObserveLife(float birth)
    {
        var coverage = new Coverage[Ages.Length];
        for (int i = 0; i < Ages.Length; i++)
        {
            await Advance(birth + Ages[i]);
            Freeze(true);
            coverage[i] = (await Exposure($"day-{i:D2}", _film)).Coverage;
            GD.Print($"Spume age {Clock - birth:F2}s, stable affected {coverage[i].Pixels}px, centroid {coverage[i].Centroid}, weight {coverage[i].Mass:F0}.");
            if (Ages[i] == PhotoAge) await ObserveLightAndApproach(coverage[i]);
            Freeze(false);
        }
        CheckLife(coverage);
    }

    private async Task ObserveLightAndApproach(Coverage day)
    {
        var original = PatrolEye.GlobalTransform;
        LogSun("day");
        SetHour(LowSunHour);
        // Apply the station's clear-sky sun and fill to this frozen storm without changing the waves.
        var sky = Station.Ocean.Atmosphere;
        var daylight = Station.Clock.Daylight;
        sky.Illuminate(daylight.SunDirection, daylight.Moon, Vector2.Zero, 0f, 1f, 1f);
        PatrolSea.UpdateScattering(sky.Sun, sky.Environment, sky.Moon);
        await StillFrame(10);
        var low = await Exposure("low-sun", _film);
        LogSun("clear-sky low sun lighting fixture");
        GD.Print($"Spume added red/blue ratio, storm {day.RedBlue:F3}, clear-sky low sun {low.Coverage.RedBlue:F3}.");
        if (low.Coverage.Pixels < 20 || low.Coverage.RedBlue < day.RedBlue * 1.15f)
            throw new InvalidOperationException("The isolated contribution of the airborne mist did not respond to warm raking light.");
        SetHour(DayHour);
        await StillFrame(10);
        await Approach();
        PatrolEye.GlobalTransform = original;
        PatrolEye.ResetPhysicsInterpolation();
        await StillFrame(5);
    }

    private WatchStation Station => PatrolSea.GetNode<WatchStation>("../..");

    private void SetHour(double hour)
    {
        if (Station.Clock.SetHour(hour) != Error.Ok) throw new InvalidOperationException($"Cannot set solar time {hour}.");
        // Publish the real solar carriers while the sea and its impact clock remain frozen.
        Station.Ocean._Process(0);
    }

    private void LogSun(string label)
    {
        var sun = Station.Ocean.Atmosphere.Sun;
        GD.Print($"Spume {label}, solar time {Station.Clock.Hour:F2}h, {sun.Name}, color {sun.LightColor}, energy {sun.LightEnergy:F3}, direction {sun.GlobalBasis.Z}.");
    }

    private static void CheckLife(Coverage[] phases)
    {
        int peak = phases.Max(p => p.Pixels);
        int apex = Array.FindIndex(phases, p => p.Pixels == peak);
        float drift = phases[1].Centroid.DistanceTo(phases[6].Centroid);
        GD.Print($"Spume lifecycle peak {peak}px at {Ages[apex]:F2}s, initial {phases[0].Pixels}px, last {phases[^1].Pixels}px; " +
            $"0.45s to 2.65s airborne centroid travel {drift:F1}px.");
        if (peak < 50 || apex == 0 || phases[0].Pixels > peak * 0.6f ||
            phases[1].Pixels < 15 || phases[6].Pixels < 15 || drift < 6 || phases[^1].Pixels > 0.25f * peak ||
            phases.Skip(2).Take(6).Count(p => p.Pixels >= 15) < 3)
            throw new InvalidOperationException("The real rocky-shore strike did not produce a delayed, sustained airborne mist cap.");
    }

    private async Task Approach()
    {
        float[] distances = [24, 20, 16, 12];
        var reference = new Footprint[distances.Length];
        for (int i = distances.Length - 1; i >= 0; i--)
        {
            AimAt(distances[i]);
            reference[i] = await Exposure("", false);
        }
        float worst = 0;
        for (int step = 0; step <= 24; step++)
        {
            AimAt(24f - 0.5f * step);
            if (step % 8 != 0) { await Frame(); continue; }
            var moving = await Exposure("", false, 1);
            worst = Math.Max(worst, RelativeError(reference[step / 8], moving));
        }
        GD.Print($"Spume approach 24 to 12m, same-age mask error {worst:P1}, near visible {reference[^1].Coverage.Pixels}px.");
        if (reference.Count(p => p.Coverage.Pixels >= 15) < 3 || worst > 0.36f)
            throw new InvalidOperationException("Approaching the frozen event changed the visible mist cap.");
    }

    private void AimAt(float range)
    {
        var aim = StrikeRoot + Vector3.Up * 2.55f;
        var direction = (StrikeOutward + Vector3.Up.Cross(StrikeOutward) * 0.33f + Vector3.Up * 0.15f).Normalized();
        PatrolEye.LookAtFromPosition(aim + direction * range, aim);
        PatrolEye.ResetPhysicsInterpolation();
    }

    private static float RelativeError(Footprint expected, Footprint actual)
    {
        long delta = 0, total = 0;
        for (int i = 0; i < expected.Delta.Length; i++)
        {
            delta += Math.Abs(expected.Delta[i] - actual.Delta[i]);
            total += expected.Delta[i];
        }
        return delta / (float)Math.Max(1, total);
    }

    private async Task<Footprint> Exposure(string label, bool save, int settle = 5)
    {
        float clock = Clock;
        SetGain(1);
        await StillFrame(settle);
        using var on = SdrReferenceCapture.Read(Root);
        SetGain(0);
        using var off = await Still();
        SetGain(1);
        using var repeat = await Still();
        if (Clock != clock) throw new InvalidOperationException("The wave clock advanced during paired exposures.");
        if (save)
        {
            Save(on, label + "-on");
            Save(off, label + "-off");
        }
        var roi = Crop(on.GetSize());
        return Footprints(on, off, repeat, roi);
    }

    private Rect2I Crop(Vector2I size)
    {
        Vector2 Project(Vector3 w)
        {
            var camera = PatrolEye.GetCameraTransform().AffineInverse() * w;
            var clip = PatrolEye.GetCameraProjection() * new Vector4(camera.X, camera.Y, camera.Z, 1);
            return new Vector2(clip.X / clip.W + 1, 1 - clip.Y / clip.W) * 0.5f * size;
        }
        Vector2 toe = Project(StrikeRoot), apex = Project(StrikeRoot + 12 * Vector3.Up);
        float span = toe.DistanceTo(Project(StrikeRoot + 5f * PatrolEye.GlobalBasis.X));
        return new Rect2I((int)(toe.X - span), (int)apex.Y, (int)(2 * span), (int)(toe.Y - apex.Y))
            .Intersection(new(Vector2I.Zero, size));
    }

    private static Footprint Footprints(Image on, Image off, Image restored, Rect2I roi)
    {
        using var first = on.GetRegion(roi);
        using var bare = off.GetRegion(roi);
        using var last = restored.GetRegion(roi);
        first.Convert(Image.Format.Rgb8); bare.Convert(Image.Format.Rgb8);
        byte[] colorA = first.GetData(), colorB = bare.GetData();
        long red = 0, blue = 0;
        first.Convert(Image.Format.L8); bare.Convert(Image.Format.L8); last.Convert(Image.Format.L8);
        var a = first.GetData(); var b = bare.GetData(); var c = last.GetData();
        var matte = new byte[a.Length];
        float mass = 0;
        var moment = Vector2.Zero;
        int count = 0;
        for (int p = 0; p < a.Length; p++)
        {
            int one = a[p] - b[p], two = c[p] - b[p];
            int amplitude = Math.Min(Math.Abs(one), Math.Abs(two));
            if (Math.Sign(one) != Math.Sign(two) || amplitude < 5 || Math.Abs(one - two) > 4) continue;
            matte[p] = (byte)amplitude;
            if (one > 0)
            {
                red += Math.Max(0, colorA[p * 3] - colorB[p * 3]);
                blue += Math.Max(0, colorA[p * 3 + 2] - colorB[p * 3 + 2]);
            }
            moment += amplitude * ((Vector2)roi.Position + new Vector2(p % roi.Size.X, p / roi.Size.X));
            mass += amplitude;
            count++;
        }
        return new(matte, new(count, moment / Math.Max(1, mass), mass, red / (float)Math.Max(1, blue)));
    }

    private async Task StillFrame(int count)
    {
        for (int i = 0; i < count; i++) await Frame();
    }

    private static void Save(Image image, string name)
    {
        if (image.SavePng(Folder + name + ".png") != Error.Ok) throw new IOException($"Could not save {name}.");
    }

    private async Task MeasureTiming(float birth)
    {
        await Advance(birth + PhotoAge);
        Freeze(true);
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new(1920, 1080);
        Root.Msaa3D = Viewport.Msaa.Disabled;
        Root.Scaling3DScale = 1;
        PatrolEye.CullMask &= ~(1u << 22);
        await StillFrame(8);
        using var shot = SdrReferenceCapture.Read(Root);
        if (shot.GetSize() != new Vector2I(1920, 1080)) throw new InvalidOperationException($"Expected 1080p, got {shot.GetSize()}.");
        var coverage = (await Exposure("timing", _film)).Coverage;
        if (coverage.Pixels < 50) throw new InvalidOperationException("No spume was visible from the timing camera.");
        GD.Print($"Timing same natural cliff impact, wave age {Clock-birth:F3}s, {coverage.Pixels} visible changed pixels in the strike region at 1920x1080. eye {PatrolEye.GlobalPosition.DistanceTo(StrikeRoot):F1}m from rock, FOV {PatrolEye.Fov:F1} degrees, GPU {RenderingServer.GetRenderingDevice().GetDeviceName()}.");
        using var timing = new ShoreStormTiming(PatrolSpray, PatrolEye, Root);
        await ShoreCliffSpumeTiming.Measure(timing, PatrolSpray, SetGain, Folder + "gpu.csv");
    }
}
