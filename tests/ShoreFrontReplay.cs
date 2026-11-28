using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreFrontReplay : ShoreSprayViewTest
{
    private const int WaveFps = 60, Seconds = 8, SampleStride = 12, PhotoStride = 3;
    private const int ReachM = 28, BinM = 2, BinCount = ReachM / BinM;
    private const float BankToleranceM = 5f, FirstClock = 7f;
    private const float StormMinimumVisibleM = 6.5f, FairMinimumVisibleM = 2.6f;
    private const int StormMinimumArrivalBands = 3, FairMinimumArrivalBands = 5;
    private readonly bool _fair = OS.GetCmdlineUserArgs().Contains("--fair-weather");
    private readonly bool _trace = OS.GetCmdlineUserArgs().Contains("--trace-front");
    private readonly bool _capture = OS.GetCmdlineUserArgs().Contains("--capture");
    private readonly HashSet<(Vector2I Pixel, float Birth)> _arrivals = [];
    private readonly bool[] _visited = new bool[BinCount];
    private readonly int[] _litSamples = new int[BinCount];
    private readonly List<(float Time, int Bin)> _times = [];
    private Camera3D _camera;
    private Ocean _sea;
    private Surf _surf;
    private ShaderMaterial _draw;
    private CoastalImpactCell[] _sites;
    private int _peakLit, _samples;
    private Vector2I _captureSize;
    private Vector3 _aim;
    private Vector2 Center => _fair ? new(-3.7f, -47.5f) : new(-42.8f, 47.9f);
    private Vector2 Normal => _fair ? Vector2.Up : new Vector2(-0.76f, 0.65f).Normalized();
    private Vector2 Tangent => new(Normal.Y, -Normal.X);
    private string Folder => $"res://.godot/shore-front-{(_fair ? "fair" : "storm")}";
    private float Clock => (float)_draw.GetShaderParameter("impact_clock");
    private float Along(Vector2 point) => (point - Center).Dot(Tangent);

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("The shore front needs GPU readback.");
        Prepare();
        try
        {
            await WarmUp();
            GD.Print($"Coastal observation begins at {Clock:F3}s.");
            float start = Clock;
            for (int step = 0; step < WaveFps * Seconds; step++)
            {
                if (step % SampleStride == 0) await Observe(start, step);
                else if (_capture && step % PhotoStride == 0) Save(step);
                await AdvanceTo(start + (step + 1f) / WaveFps);
            }
            ReadArrivals(start);
            if (Math.Abs(Clock - start - Seconds) > 0.03f)
                throw new InvalidOperationException($"The coastal replay requires --fixed-fps {WaveFps}, measured {Clock - start:F3}s.");
            Report();
        }
        finally { Freeze(false); await ReleaseGame(); }
        Quit();
    }

    private async Task WarmUp()
    {
        for (int i = 0; i <= WaveFps * (FirstClock + 1); i++)
        {
            if (Clock >= FirstClock - 0.003f) return;
            await Frame();
        }
        throw new InvalidOperationException($"Shore-front wave clock stopped at {Clock:F3}s.");
    }

    private async Task AdvanceTo(float target)
    {
        // A post-draw signal can arrive after more than one sea update. Keep both films on the wave clock.
        for (int i = 0; i < WaveFps && Clock < target - 0.004f; i++) await Frame();
        if (Clock < target - 0.004f) throw new InvalidOperationException($"Shore-front wave clock stopped at {Clock:F3}s.");
    }

    private void Prepare()
    {
        SetUpPatrol();
        _sea = PatrolSea;
        _camera = _sea.GetViewport().GetCamera3D();
        _surf = _sea.GetNode<Surf>("Surf");
        _draw = (ShaderMaterial)_surf.MaterialOverride;

        _sites = _sea.ImpactCells.Where(c => c.Kind == CoastalImpactKind.Rock &&
            Math.Abs(Along(c.Position)) < ReachM / 2f && Math.Abs((c.Position - Center).Dot(Normal)) < BankToleranceM).ToArray();
        SetCamera();
        if (_capture) Directory.CreateDirectory(ProjectSettings.GlobalizePath(_trace ? Folder + "/trace" : Folder));
    }

    private void SetCamera()
    {
        var outward = new Vector3(Normal.X, 0, Normal.Y);
        var aim = new Vector3(Center.X, _sea.TideLevel + 1.4f, Center.Y);
        _camera.Fov = 47;
        _aim = _sea.ToGlobal(aim);
        _camera.LookAtFromPosition(_sea.ToGlobal(aim + outward * 21f + Vector3.Up * 9f), _aim);
        _camera.ResetPhysicsInterpolation();
        GD.Print($"Watching {ReachM}m at {Center}, {_sites.Length} surveyed rock sites.");
    }

    private async Task Observe(float start, int step)
    {
        Freeze(true);
        await Settle();
        using var on = SdrReferenceCapture.Read(Root);
        _captureSize = on.GetSize();
        CheckProjection();
        ReadArrivals(start);
        if (_capture) Save(step, on);
        _surf.Hide();
        await Settle();
        using var off = SdrReferenceCapture.Read(Root);
        _surf.Show();
        await Settle();
        using var restored = SdrReferenceCapture.Read(Root);
        if (_trace && _capture) SaveTracePair(step, off, restored);
        int lit = 0;
        for (int i = 0; i < BinCount; ++i)
            if (Visible(on, off, restored, i)) { _litSamples[i]++; lit++; }
        _peakLit = Math.Max(_peakLit, lit);
        _samples++;
        Freeze(false);
    }

    private void ReadArrivals(float start)
    {
        using var image = _sea.ImpactEvents.GetImage();
        using var history = _trace ? ((Texture2D)_draw.GetShaderParameter("coastal_spray_history")).GetImage() : null;
        foreach (var cell in _sites)
        {
            var pixel = (Vector2I)(cell.Position + Vector2.One * (CoastalImpactGpu.Side / 2f)).Floor();
            Color hit = image.GetPixelv(pixel);
            if (hit.B <= 0 || hit.R < start || !_arrivals.Add((pixel, hit.R))) continue;
            int bin = Mathf.FloorToInt((Along(cell.Position) + ReachM / 2f) / BinM);
            _visited[bin] = true;
            _times.Add((hit.R, bin));
            if (_trace) TraceArrival(cell, pixel, hit, history, bin);
        }
    }

    private void TraceArrival(CoastalImpactCell cell, Vector2I pixel, Color hit, Image history, int bin)
    {
        int stride = CoastalImpactGpu.SprayBands * CoastalImpactGpu.Side;
        int slot = Enumerable.Range(0, CoastalImpactGpu.SpraySlots).FirstOrDefault(i =>
        {
            Color record = history.GetPixelv(pixel + Vector2I.Down * (i * stride));
            return record.B > 0 && record.R == hit.R;
        }, -1);
        float drive = slot < 0 ? 0 : history.GetPixelv(pixel + Vector2I.Down * (slot * stride)).A;
        var launch = _sea.ToGlobal(new Vector3(cell.Position.X, hit.G + _sea.TideLevel, cell.Position.Y));
        float rise = _sea.SampleHeight(new Vector2(launch.X, launch.Z)) - launch.Y;
        GD.Print($"Front hit {hit.R:F3}s at {cell.Position}, bin {bin}, energy {hit.B:F3}, slot {slot}, " +
            $"drive {drive:F3}m, water above birth {rise:F2}m at {Clock:F3}s, skyward toe px {ScreenPixel(launch + Vector3.Up * 0.4f)}.");
    }

    private void SaveTracePair(int step, Image off, Image restored)
    {
        string stem = $"{Folder}/trace/{step / PhotoStride:D3}";
        if (off.SavePng(stem + "-off.png") != Error.Ok || restored.SavePng(stem + "-restored.png") != Error.Ok)
            throw new IOException("Could not save the paired waterline diagnostic.");
    }

    private Vector2 ScreenPixel(Vector3 world)
    {
        Vector3 local = _camera.GetCameraTransform().AffineInverse() * world;
        Vector4 clip = _camera.GetCameraProjection() * new Vector4(local.X, local.Y, local.Z, 1f);
        if (clip.W <= 0) throw new InvalidOperationException("Shore transect extends behind the camera.");
        return (Vector2.One + new Vector2(clip.X, -clip.Y) / clip.W) * 0.5f * (Vector2)_captureSize;
    }

    private void CheckProjection()
    {
        Vector2 center = (Vector2)_captureSize * 0.5f;
        Vector2 aim = ScreenPixel(_aim);
        if (aim.DistanceTo(center) > 2f || ScreenPixel(_aim + Vector3.Up).Y >= aim.Y)
            throw new InvalidOperationException($"Camera no longer frames the survey: aim {aim}, image center {center}.");
    }

    private Vector2 Project(float along, float height, float across = 0f)
    {
        var point = Center + Tangent * along + Normal * across;
        return ScreenPixel(_sea.ToGlobal(new Vector3(point.X, height + _sea.TideLevel, point.Y)));
    }

    private bool Visible(Image on, Image off, Image restored, int bin)
    {
        float left = bin * BinM - ReachM / 2f;
        // The paired images measure stable spray in screen strips projected from a fixed coastal transect.
        float right = left + BinM, middle = left + 0.5f * BinM;
        var a = new Vector2(Project(left, 0.8f).X, Project(middle, 5f, -BankToleranceM).Y);
        var b = new Vector2(Project(right, 0.8f).X, Project(middle, -0.8f, BankToleranceM).Y);
        var low = (Vector2I)a.Min(b).Floor().Max(Vector2.Zero);
        var high = (Vector2I)a.Max(b).Floor().Min(on.GetSize());
        int changed = 0;
        for (int y = low.Y; y < high.Y; y++)
        for (int x = low.X; x < high.X; x++)
        {
            float bare = off.GetPixel(x, y).Luminance;
            float first = on.GetPixel(x, y).Luminance - bare, again = restored.GetPixel(x, y).Luminance - bare;
            if (Math.Sign(first) == Math.Sign(again) && Math.Abs(first - again) < 0.010f &&
                Math.Min(Math.Abs(first), Math.Abs(again)) > 0.025f && ++changed >= 8) return true;
        }
        return false;
    }

    private void Report()
    {
        int strikes = _times.Count;
        int burstBins = _times.Select(t => _times.Where(s => s.Time >= t.Time && s.Time < t.Time + 0.75f)
            .Select(s => s.Bin).Distinct().Count()).DefaultIfEmpty(0).Max();
        int wetBins = _visited.Count(on => on);
        float visibleM = BinM * _litSamples.Sum() / (float)_samples;
        GD.Print($"Shore front {_sites.Length} rocks, {Seconds}s: {strikes} strikes across {wetBins}/{BinCount} bands; " +
            $"peak 0.75s arrivals {burstBins} bands; onscreen mean {visibleM:F2}m, peak {_peakLit * BinM}m. " +
            $"Visible samples per band: {string.Join(',', _litSamples)}.");
        float minimumVisibleM = _fair ? FairMinimumVisibleM : StormMinimumVisibleM;
        int minimumArrivals = _fair ? FairMinimumArrivalBands : StormMinimumArrivalBands;
        if (visibleM < minimumVisibleM || burstBins < minimumArrivals)
            throw new InvalidOperationException($"The shore front needs {minimumVisibleM:F1}m average visible spray " +
                $"and arrivals in {minimumArrivals} distinct bands within 0.75s.");
    }

    private void Save(int step, Image image)
    {
        if (image.SavePng($"{Folder}/{step / PhotoStride:D3}.png") != Error.Ok)
            throw new IOException("Could not write shore-front replay.");
    }

    private void Save(int step)
    {
        using var image = SdrReferenceCapture.Read(Root);
        Save(step, image);
    }

    private void Freeze(bool value) { Paused = value; Engine.TimeScale = value ? 0 : 1; }
    private async Task Settle() { for (int i = 0; i < 4; i++) await Frame(); }

}
