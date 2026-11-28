using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreSprayViewTest : AsyncSceneTest
{
    private const int MaxWaitFrames = 1200;
    private const int ProbeEveryFrames = 6;
    private const float FirstVisibleAge = 0.65f;
    private const float LastVisibleAge = 0.98f;
    private const float MinimumLuminanceChange = 0.025f;
    private const int MinimumVisiblePixels = 35;
    private readonly bool _capture = OS.GetCmdlineUserArgs().Contains("--capture");
    private readonly bool _fairWeather = OS.GetCmdlineUserArgs().Contains("--fair-weather");
    private Main _game;
    private Ocean _ocean;
    private Surf _surf;
    private Camera3D _eye;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Shore spray requires GPU readback.");
        SetUpPatrol();
        try
        {
            if (OS.GetCmdlineUserArgs().Contains("--capture-orbit")) await CaptureStrikeOrbit();
            else if (OS.GetCmdlineUserArgs().Contains("--capture-cycle")) await CaptureStrikeCycle();
            else if (_fairWeather) await CheckFairCycle();
            else
            {
                if (OS.GetCmdlineUserArgs().Contains("--capture-volume")) await PhotographWaterBody();
                else await CheckRisingColumn();
                if (_capture) await CaptureSequence("shore-spray-rock", 72);
            }
        }
        finally
        {
            Paused = false;
            await ReleaseGame();
        }
        Quit();
    }

    private async Task CheckRisingColumn()
    {
        var shader = (ShaderMaterial)_surf.MaterialOverride;
        var history = (Texture2D)shader.GetShaderParameter("coastal_spray_history");
        var hit = await FindWaterBody(history, shader, FirstVisibleAge, LastVisibleAge);
        FaceIncomingWave(hit);
        await Frame();
        Paused = true;
        await CheckSpray(hit);
        if (OS.GetCmdlineUserArgs().Contains("--timing"))
            await ShoreSprayDrawTiming.Measure(_eye, _surf, _game.Station);
        Paused = false;
    }

    protected Ocean PatrolSea => _ocean;

    protected void SetUpPatrol()
    {
        Root.Mode = Window.ModeEnum.Windowed;
        Root.Size = new Vector2I(800, 450);
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.EnableVoyage = false;
        _game.SuspendOnFocusLoss = false;
        _game.GetNode<WatchStation>("WatchStation").InitialWeather = _fairWeather ? WatchStation.SeaState.BlueHour : WatchStation.SeaState.Squall;
        Root.AddChild(_game);
        _game.Player.SetPhysicsProcess(false);
        _game.Player.SetProcess(false);
        _eye = _game.Player.Lens;
        _eye.MakeCurrent();
        _ocean = _game.Station.GetNode<Ocean>("Weather/Sea");
        _surf = _ocean.GetNode<Surf>("Surf");
        if (_game.Station.Clock.SetHour(15) != Error.Ok) throw new InvalidOperationException("Cannot set afternoon light.");
        _game.Station.Clock.SetProcess(false);
    }

    private void FaceIncomingWave(ShoreStormBreaker hit, bool close = false)
    {
        var center = _ocean.ToGlobal(new Vector3(hit.Cell.Position.X, hit.Event.G + 1, hit.Cell.Position.Y));
        var outward = _ocean.GlobalBasis * new Vector3(hit.Cell.Outward.X, 0, hit.Cell.Outward.Y);
        var along = Vector3.Up.Cross(outward);
        center += close ? outward * 0.35f + Vector3.Up * (_ocean.TideLevel - 0.7f) : outward * 1.6f + Vector3.Up;
        var eye = close ? center + outward * 4.5f + along * 5.0f + Vector3.Up * 3.2f
            : center + outward * 12f + along * 7f + Vector3.Up * 3.2f;
        var height = Vector3.Up * SurveyWalker.EyeHeight;
        _game.Start.LookAtFromPosition(eye - height, center - height);
        _game.SpawnPlayer();
        _eye.LookAtFromPosition(eye, center);
        _eye.ResetPhysicsInterpolation();
    }

    private async Task CheckSpray(ShoreStormBreaker hit)
    {
        using var on = await SettledFrame();
        _surf.Hide();
        using var off = await SettledFrame();
        _surf.Show();
        using var restored = await SettledFrame();
        int changed = VisibleSprayPixels(on, off, restored);
        GD.Print($"Frozen patrol view at {hit.Cell.Position}: drive {hit.Event.A:F3} m, energy {hit.Event.B:F3}, {changed} repeatable spray pixels.");
        if (_capture && (on.SavePng("res://.godot/shore-spray-rock-on.png") != Error.Ok
            || off.SavePng("res://.godot/shore-spray-rock-off.png") != Error.Ok))
            throw new InvalidOperationException("Could not save the paired shoreline captures.");
        if (changed < MinimumVisiblePixels) throw new InvalidOperationException("The water column did not render over its impact site.");
    }

    private const string FairCapture = "res://.godot/shore-spray-fair";
    private static readonly Vector2 FairRockPoint = new(-3.727f, -47.515f);

    private async Task CheckFairCycle()
    {
        var shader = (ShaderMaterial)_surf.MaterialOverride;
        var history = (Texture2D)shader.GetShaderParameter("coastal_spray_history");
        var rocks = _ocean.ImpactCells.Where(c => c.Position.DistanceSquaredTo(FairRockPoint) < 0.04f).ToArray();
        if (rocks.Length != 1) throw new InvalidOperationException("The surveyed fair-weather rock must have one impact cell.");
        var hit = await FindWaterBody(history, shader, 0, 0.14f, 0.08f, 0.65f, 0.02f, rocks);
        FaceIncomingWave(hit, close: true);
        var launch = _ocean.ToGlobal(new(hit.Cell.Position.X, hit.Event.G + _ocean.TideLevel, hit.Cell.Position.Y));
        if (_capture && DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(FairCapture)) != Error.Ok)
            throw new System.IO.IOException("Could not create the fair-weather capture directory.");
        GD.Print($"Tracking fair rock {hit.Cell.Position}, birth {hit.Event.R:F3}, energy {hit.Event.B:F3}, drive {hit.Event.A:F3} m, launch {hit.Event.G + _ocean.TideLevel:F3} m, tide {_ocean.TideLevel:F3} m.");
        int peak = 0, consecutive = 0, longest = 0;
        float peakAge = 0;
        for (int frame = 0; frame < 72; frame++)
        {
            Paused = true;
            float age = (float)shader.GetShaderParameter("impact_clock") - hit.Event.R;
            int pixels = await MeasureFairFrame(launch, frame, age, peak);
            if (pixels > peak) (peak, peakAge) = (pixels, age);
            consecutive = pixels >= MinimumVisiblePixels ? consecutive + 1 : 0;
            longest = Math.Max(longest, consecutive);
            Paused = false;
            await Frame();
        }
        GD.Print($"Fair rock peak at {peakAge:F3} s: {peak} repeatable local spray pixels, {longest} consecutive visible frames.");
        if (longest < 6) throw new InvalidOperationException("The fair-weather crest must stay visible for at least 0.1 s at 60 Hz.");
    }

    private async Task<int> MeasureFairFrame(Vector3 launch, int frame, float age, int best)
    {
        using var on = await SettledFrame();
        _surf.Hide();
        using var off = await SettledFrame();
        _surf.Show();
        using var restored = await SettledFrame();
        var uv = _eye.UnprojectPosition(launch + Vector3.Up * 0.4f) / Root.GetVisibleRect().Size;
        var center = (Vector2I)(uv * on.GetSize());
        var crop = new Rect2I(center - new Vector2I(70, 50), new Vector2I(140, 100));
        int pixels = VisibleSprayPixels(on, off, restored, crop);
        if (!_capture) return pixels;
        float rise = _ocean.SampleHeight(new(launch.X, launch.Z)) - launch.Y;
        GD.Print($"Fair lap age {age:F3} s, sea above launch {rise:F3} m, pixels {pixels}.");
        if (on.SavePng($"{FairCapture}/{frame:D3}.png") != Error.Ok) throw new System.IO.IOException("Cannot record the fair crest.");
        if (pixels > best && (on.SavePng(FairCapture + "-on.png") != Error.Ok || off.SavePng(FairCapture + "-off.png") != Error.Ok))
            throw new System.IO.IOException("Cannot save the fair crest at its most visible phase.");
        return pixels;
    }

    private static int VisibleSprayPixels(Image first, Image bare, Image restored, Rect2I? crop = null)
    {
        var frame = new Rect2I(Vector2I.Zero, first.GetSize());
        var region = (crop ?? new Rect2I(frame.Size / 5, frame.Size * 3 / 5)).Intersection(frame);
        int changed = 0;
        for (int y = region.Position.Y; y < region.End.Y; y++)
        for (int x = region.Position.X; x < region.End.X; x++)
        {
            float initial = first.GetPixel(x, y).Luminance - bare.GetPixel(x, y).Luminance;
            float repeat = restored.GetPixel(x, y).Luminance - bare.GetPixel(x, y).Luminance;
            // A backlit plume can darken a bright horizon; both appearances must follow the visibility toggle.
            if (Math.Sign(initial) == Math.Sign(repeat) && Mathf.Min(Mathf.Abs(initial), Mathf.Abs(repeat)) > MinimumLuminanceChange)
                changed++;
        }
        return changed;
    }

    private async Task CaptureStrikeCycle()
    {
        var material = (ShaderMaterial)_surf.MaterialOverride;
        var history = (Texture2D)material.GetShaderParameter("coastal_spray_history");
        var hit = await FindWaterBody(history, material, 0f, 0.14f, minimumDrive: 3f);
        FaceIncomingWave(hit);
        GD.Print($"Recording shore strike at {hit.Cell.Position}, drive {hit.Event.A:F2} m.");
        await CaptureSequence("shore-strike-cycle", 180);
    }

    private async Task CaptureStrikeOrbit()
    {
        const float freezeAge = 1.65f;
        var material = (ShaderMaterial)_surf.MaterialOverride;
        var history = (Texture2D)material.GetShaderParameter("coastal_spray_history");
        var hit = await FindWaterBody(history, material, 0f, 0.14f, minimumDrive: 3f);
        var outward = _ocean.GlobalBasis * new Vector3(hit.Cell.Outward.X, 0, hit.Cell.Outward.Y);
        var root = _ocean.ToGlobal(new Vector3(hit.Cell.Position.X, hit.Event.G, hit.Cell.Position.Y));
        var aim = root + 2.3f * outward + 3.1f * Vector3.Up;
        SetOrbitCamera(0, aim, outward);
        while ((float)material.GetShaderParameter("impact_clock") < hit.Event.R + freezeAge) await Frame();
        Paused = true;
        float clock = (float)material.GetShaderParameter("impact_clock");
        await WaitForNativeCrest(material, hit);
        await RecordOrbit(aim, outward);
        if ((float)material.GetShaderParameter("impact_clock") != clock)
            throw new InvalidOperationException("The impact advanced during the camera orbit.");
        GD.Print($"Frozen patrol orbit at {hit.Cell.Position}, drive {hit.Event.A:F2} m, age {clock - hit.Event.R:F3} s.");
    }

    private void SetOrbitCamera(float phase, Vector3 aim, Vector3 outward)
    {
        const float radius = 13f;
        float yaw = Mathf.DegToRad(78f) * Mathf.Sin(phase);
        float elevation = Mathf.DegToRad(12f + 23f * (1f - Mathf.Cos(phase)));
        var along = Vector3.Up.Cross(outward);
        var direction = (Mathf.Cos(yaw) * outward + Mathf.Sin(yaw) * along) * Mathf.Cos(elevation);
        _eye.LookAtFromPosition(aim + radius * (direction + Mathf.Sin(elevation) * Vector3.Up), aim);
        _eye.ResetPhysicsInterpolation();
    }

    private async Task RecordOrbit(Vector3 aim, Vector3 outward)
    {
        const int frames = 120;
        const string path = "res://.godot/shore-strike-orbit";
        if (DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(path)) != Error.Ok)
            throw new System.IO.IOException("Could not create the orbit capture directory.");
        for (int i = 0; i < frames; i++)
        {
            SetOrbitCamera(Mathf.Tau * i / frames, aim, outward);
            using var image = await SettledFrame();
            if (image.SavePng($"{path}/{i:D3}.png") != Error.Ok)
                throw new System.IO.IOException($"Could not save orbit frame {i}.");
        }
    }

    private async Task CaptureSequence(string directory, int frames)
    {
        string path = "res://.godot/" + directory;
        if (DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(path)) != Error.Ok)
            throw new InvalidOperationException("Could not create the spray capture directory.");
        for (int frame = 0; frame < frames; frame++)
        {
            await Frame();
            await Frame();
            using var image = SdrReferenceCapture.Read(Root);
            if (image.SavePng($"{path}/{frame:D3}.png") != Error.Ok) throw new InvalidOperationException("Could not save spray frame.");
        }
    }

    private async Task PhotographWaterBody()
    {
        var shader = (ShaderMaterial)_surf.MaterialOverride;
        var history = (Texture2D)shader.GetShaderParameter("coastal_spray_history");
        var hit = await FindWaterBody(history, shader);
        Paused = true;
        var origin = _ocean.ToGlobal(new Vector3(hit.Cell.Position.X, hit.Event.G, hit.Cell.Position.Y));
        var outwards = _ocean.GlobalBasis * new Vector3(hit.Cell.Outward.X, 0, hit.Cell.Outward.Y);
        var tangent = Vector3.Up.Cross(outwards);
        var aim = origin + 2.6f * outwards + 3.4f * Vector3.Up;
        _eye.LookAtFromPosition(aim + outwards * 14f + tangent * 10f + Vector3.Up * 4f, aim);
        _eye.ResetPhysicsInterpolation();
        var oblique = _eye.GlobalTransform;
        await WaitForNativeCrest(shader, hit);
        int pixels = await PhotographNativeCrest();
        RequireVisibleWater(pixels, shader, hit.Cell.Position);
        await PhotographOverhead(aim, outwards, tangent);
        _eye.GlobalTransform = oblique;
        _eye.ResetPhysicsInterpolation();
        GD.Print($"Patrol closed breaker changed {pixels} pixels, drive {hit.Event.A:F2} m, launch {hit.Cell.Position}.");
        Paused = false;
    }

    private async Task<int> PhotographNativeCrest()
    {
        var mesh = _surf.GetNode<MultiMeshInstance3D>("SurgeCrests").Multimesh;
        using var water = await SettledFrame();
        mesh.VisibleInstanceCount = 0;
        using var bare = await SettledFrame();
        mesh.VisibleInstanceCount = -1;
        using var restored = await SettledFrame();
        SaveWaterView(water, "patrol-oblique");
        SaveWaterView(bare, "patrol-without-body");
        return VisibleSprayPixels(water, bare, restored);
    }

    private async Task WaitForNativeCrest(ShaderMaterial material, ShoreStormBreaker hit)
    {
        // Moving the frozen camera still crossfades the native crest selection on the display clock.
        var table = (Texture2D)material.GetShaderParameter("crest_selection");
        ulong deadline = Time.GetTicksMsec() + 3000;
        do
        {
            await Frame();
            using var selected = table.GetImage();
            for (int x = 0; x < selected.GetWidth(); x++)
            {
                Color key = selected.GetPixel(x, 0);
                if (key.B >= 1 && key.A == hit.Event.R && new Vector2(key.R, key.G).IsEqualApprox(hit.Cell.Position)
                    && selected.GetPixel(x, 1).B >= 0.999f) return;
            }
        } while (Time.GetTicksMsec() < deadline);
        throw new InvalidOperationException($"Native crest selection did not settle at {hit.Cell.Position}.");
    }

    private async Task PhotographOverhead(Vector3 aim, Vector3 outward, Vector3 tangent)
    {
        _eye.LookAtFromPosition(aim + outward * 5f + tangent * 4f + Vector3.Up * 22f, aim);
        _eye.ResetPhysicsInterpolation();
        using var overhead = await SettledFrame();
        SaveWaterView(overhead, "patrol-overhead");
    }

    private static void RequireVisibleWater(int pixels, ShaderMaterial shader, Vector2 shore)
    {
        if (pixels >= MinimumVisiblePixels) return;
        var selection = (Texture2D)shader.GetShaderParameter("crest_selection");
        using var selected = selection.GetImage();
        var active = Enumerable.Range(0, selected.GetWidth()).Select(i => selected.GetPixel(i, 0)).Where(c => c.B > 0);
        throw new InvalidOperationException($"Closed breaker at {shore} covers only {pixels} patrol pixels. " +
            $"GPU chose crests at {string.Join(", ", active.Select(c => new Vector2(c.R, c.G)))}.");
    }

    private async Task<ShoreStormBreaker> FindWaterBody(Texture2D history, ShaderMaterial shader,
        float firstAge = ShoreStormBreaker.FirstPhotoAgeS, float lastAge = ShoreStormBreaker.LastPhotoAgeS,
        float minimumDrive = ShoreStormBreaker.MinimumDriveM, float maximumDrive = float.PositiveInfinity,
        float minimumEnergy = ShoreStormBreaker.MinimumEnergy, CoastalImpactCell[] cells = null)
    {
        int stride = cells == null ? ProbeEveryFrames : 1;
        for (int frame = 0; frame < MaxWaitFrames; frame += stride)
        {
            for (int i = 0; i < stride; i++) await Frame();
            float clock = (float)shader.GetShaderParameter("impact_clock");
            var strongest = ShoreStormBreaker.Find(history, cells ?? _ocean.ImpactCells, clock, firstAge, lastAge, minimumDrive, maximumDrive, minimumEnergy);
            if (strongest.HasValue) return strongest.Value;
        }
        throw new InvalidOperationException("No rock breaker reached the photography phase.");
    }

    private static void SaveWaterView(Image image, string name)
    {
        const string directory = "res://.godot/shore-optics-validation/";
        if (DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(directory)) != Error.Ok ||
            image.SavePng(directory + name + ".png") != Error.Ok) throw new System.IO.IOException($"Cannot save {name}.");
    }

    private async Task<Image> SettledFrame()
    {
        for (int i = 0; i < 5; i++) await Frame();
        return SdrReferenceCapture.Read(Root);
    }

    protected async Task Frame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    protected async Task ReleaseGame()
    {
        foreach (AudioStreamPlayer3D voice in _game.FindChildren("*", "AudioStreamPlayer3D", true, false)) voice.Stop();
        foreach (AudioStreamPlayer voice in _game.FindChildren("*", "AudioStreamPlayer", true, false)) voice.Stop();
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        ulong until = Time.GetTicksMsec() + OceanParticlesBenchmark.AudioDrainMs;
        while (Time.GetTicksMsec() < until) await ToSignal(this, SignalName.ProcessFrame);
    }
}
