using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreTallImpactReplay : ShoreSprayViewTest
{
    private const string Folder = "res://.godot/shore-tall-patrol";
    private const string Opacity = "tall_spray_opacity";
    private const float PeakAge = 1.25f;
    private static readonly Vector2 WindwardBank = new(-42.8f, 47.9f);
    private readonly bool _capture = OS.GetCmdlineUserArgs().Contains("--capture");
    private readonly bool _film = OS.GetCmdlineUserArgs().Contains("--capture-cycle");
    private Camera3D _eye;
    private Surf _surf;
    private ShaderMaterial _material;
    private Vector3 _root, _outward;
    protected float Clock => (float)_material.GetShaderParameter("impact_clock");

    protected override async Task RunTest()
    {
        SetUpPatrol();
        try
        {
            BindPatrolSpray();
            // Compare the existing liquid columns with and without their tall sheet at the same wave age.
            _material.SetShaderParameter("cliff_spume_opacity", 0f);
            if (_capture || _film) Directory.CreateDirectory(ProjectSettings.GlobalizePath(Folder));
            var hit = await AwaitStrike();
            SetShot(false);
            if (_film) await Record(hit.Event.R, PeakAge);
            await Advance(hit.Event.R + PeakAge);
            Freeze(true);
            await Photograph("patrol");
            SetShot(true);
            await Photograph("oblique");
            if (_film) { SetShot(false); Freeze(false); await Record(hit.Event.R, 2.55f); }
        }
        finally { Freeze(false); await ReleaseGame(); }
        Quit();
    }

    protected Camera3D PatrolEye => _eye;
    protected Surf PatrolSpray => _surf;
    protected ShaderMaterial ImpactMaterial => _material;
    protected Vector3 StrikeRoot => _root;
    protected Vector3 StrikeOutward => _outward;

    protected void BindPatrolSpray()
    {
        _eye = PatrolSea.GetViewport().GetCamera3D();
        _surf = PatrolSea.GetNode<Surf>("Surf");
        _surf.Resolution = Surf.SprayResolution.Full;
        _material = (ShaderMaterial)_surf.MaterialOverride;
    }

    private protected async Task<ShoreStormBreaker> AwaitStrike()
    {
        var history = (Texture2D)_material.GetShaderParameter("coastal_spray_history");
        var bank = PatrolSea.ImpactCells.Where(c => c.Position.DistanceSquaredTo(WindwardBank) < 100).ToArray();
        for (int sample = 0; sample < 520; sample++)
        {
            await Frame(); await Frame(); await Frame();
            var hit = ShoreStormBreaker.Find(history, bank, Clock, 0, 0.18f, 2.60f, float.PositiveInfinity, 0.78f);
            if (!hit.HasValue) continue;
            var strike = hit.Value;
            _root = PatrolSea.ToGlobal(new(strike.Cell.Position.X, strike.Event.G + PatrolSea.TideLevel, strike.Cell.Position.Y));
            _outward = PatrolSea.GlobalBasis * new Vector3(strike.Cell.Outward.X, 0, strike.Cell.Outward.Y);
            GD.Print($"Patrol rock {strike.Cell.Position}, birth {strike.Event.R:F3}, drive {strike.Event.A:F2}m, energy {strike.Event.B:F3}, launch {_root}.");
            return strike;
        }
        throw new InvalidOperationException("No energetic rock strike reached the windward bank.");
    }

    protected void SetShot(bool oblique)
    {
        var tangent = Vector3.Up.Cross(_outward);
        var aim = _root + Vector3.Up * (oblique ? 2.65f : 2.25f);
        var eye = aim + _outward * (oblique ? 9 : 15) + tangent * (oblique ? 9 : 5) + Vector3.Up * (oblique ? 2.6f : 2.1f);
        _eye.LookAtFromPosition(eye, aim);
        _eye.ResetPhysicsInterpolation();
    }

    private async Task Photograph(string shot)
    {
        float clock = Clock;
        _material.SetShaderParameter(Opacity, 1f);
        using var on = await Still();
        _material.SetShaderParameter(Opacity, 0f);
        using var off = await Still();
        _material.SetShaderParameter(Opacity, 1f);
        using var restored = await Still();
        _surf.Hide();
        using var bare = await Still();
        _surf.Show();
        _material.SetShaderParameter(Opacity, 0f);
        using var originalRestored = await Still();
        _material.SetShaderParameter(Opacity, 1f);
        if (Clock != clock) throw new InvalidOperationException("The wave advanced during the frozen A/B exposure.");
        if (_capture) { Save(on, shot + "-on"); Save(off, shot + "-off"); Save(bare, shot + "-bare"); }
        var basin = CaptureRegion(on.GetSize());
        var tall = ChangedRows(on, off, restored, basin);
        var original = ChangedRows(off, bare, originalRestored, basin);
        int heightGain = original.Top - tall.Top;
        GD.Print($"Tall {shot}, clock {clock:F3}, capture {on.GetSize()}, region {basin}, stable {tall.Pixels}px, tall top {tall.Top}, base spray top {original.Top}, height gain {heightGain}px.");
        if (original.Pixels < 25 || tall.Pixels < 45 || heightGain < 8)
            throw new InvalidOperationException($"The new water column must visibly overtop the existing spray in the {shot} view.");
    }

    private Rect2I CaptureRegion(Vector2I size)
    {
        Vector2 Pixel(Vector3 world) => _eye.UnprojectPosition(world) * (Vector2)size / Root.GetVisibleRect().Size;
        Vector2 toe = Pixel(_root), cap = Pixel(_root + Vector3.Up * 10);
        float halfWidth = toe.DistanceTo(Pixel(_root + _eye.GlobalBasis.X * 3.0f));
        var rect = new Rect2I((int)(toe.X - halfWidth), (int)cap.Y, (int)(2 * halfWidth), (int)(toe.Y - cap.Y + 4));
        return rect.Intersection(new(Vector2I.Zero, size));
    }

    private static (int Pixels, int Top) ChangedRows(Image on, Image off, Image repeat, Rect2I region)
    {
        // A few adjacent pixels on a row exclude isolated rain flecks from the measured apex.
        int top = region.End.Y, count = 0;
        for (int y = region.Position.Y; y < region.End.Y; ++y)
        {
            int row = 0;
            for (int x = region.Position.X; x < region.End.X; ++x)
            {
                float a = on.GetPixel(x, y).Luminance, b = off.GetPixel(x, y).Luminance, c = repeat.GetPixel(x, y).Luminance;
                if (Math.Sign(a - b) == Math.Sign(c - b) && Math.Abs(a - c) < 0.025f &&
                    Math.Min(Math.Abs(a - b), Math.Abs(c - b)) > 0.035f) row++;
            }
            if (row >= 4) { top = Math.Min(top, y); count += row; }
        }
        return (count, top);
    }

    protected async Task<Image> Still()
    {
        for (int i = 0; i < 5; i++) await Frame();
        return SdrReferenceCapture.Read(Root);
    }

    private async Task Record(float birth, float until)
    {
        int frame = Math.Max(0, (int)Math.Ceiling((Clock - birth) * 20 - 0.01f));
        for (; frame <= until * 20; ++frame)
        {
            await Advance(birth + frame / 20f);
            using var image = SdrReferenceCapture.Read(Root);
            Save(image, $"wave-{frame:D3}");
        }
    }

    protected async Task Advance(float target)
    {
        for (int frame = 0; frame < 480 && Clock < target - 0.002f; ++frame) await Frame();
        if (Clock < target - 0.002f) throw new InvalidOperationException("The patrol wave clock stopped.");
    }

    protected void Freeze(bool value) { Paused = value; Engine.TimeScale = value ? 0 : 1; }

    private static void Save(Image image, string name)
    {
        if (image.SavePng($"{Folder}/{name}.png") != Error.Ok) throw new IOException($"Could not save {name}.");
    }
}
