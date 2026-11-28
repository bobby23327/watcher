using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreCliffSpumeScout : ShoreTallImpactReplay
{
    private const string Folder = "res://.godot/shore-spume-scout/";
    private const float SeparationM = 21f;
    private const int DesiredSites = 8;
    private static readonly Vector2 Pier = new(-44.77f, 46.32f);
    private readonly List<Vector2> _sites = [];
    private readonly record struct View(string Tag, float Out, float Along, float Elevation, float LookAbove, float Fov);
    private static readonly View[] EarlyAngles = [
        new("low", 17, 3, 2.4f, 2.4f, 49), new("along", 7, 18, 5.0f, 2.1f, 50),
        new("high", 19, -18, 15f, 1.7f, 55)
    ];
    private static readonly View[] Angles = [
        new("low", 23, 4, 2.0f, 3.0f, 53), new("along", 10, 27, 3.6f, 3.6f, 51),
        new("high", 27, -24, 17, 4.0f, 60)
    ];
    // Survey photographs selected for the three grounded concept plates. World coordinates are in metres.
    private readonly record struct Plate(string Name, Vector2 Site, float Birth, float Age, float Drive, Vector3 Eye, Vector3 Forward, int Angle, bool Early);
    private static readonly Plate[] Plates = [
        new("site-01-low", new(-20.774f,-54.820f), 6.783f, .967f, 2.154f, new(-32.777f,7.400f,-34.797f), new(.510f,-.123f,-.851f), 0, false),
        new("site-06-along", new(57.505f,-37.756f), 8.783f, .717f, 1.881f, new(75.592f,5.900f,-30.984f), new(-.926f,-.148f,-.347f), 1, true),
        new("site-08-high", new(-107.805f,-2.417f), 11.833f, .667f, 2.290f, new(-133.978f,15.900f,-2.442f), new(.891f,-.453f,.001f), 2, true)
    ];
    private readonly bool _replay = OS.GetCmdlineUserArgs().Contains("--scout-replay");
    private readonly bool _fair = OS.GetCmdlineUserArgs().Contains("--fair-weather");
    private readonly bool _early = OS.GetCmdlineUserArgs().Contains("--scout-early");
    private string Output => Folder + (_fair ? "fair" : "squall") + (_early ? "/" : "-exposed/");

    protected override async Task RunTest()
    {
        SetUpPatrol();
        try
        {
            BindPatrolSpray();
            Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
            Root.Size = new(1280, 720);
            if (_replay) await ReplayPlates();
            else await ScoutBanks();
        }
        finally { Freeze(false); await ReleaseGame(); }
        Quit();
    }

    private async Task ScoutBanks()
    {
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(Output));
        using var index = new StreamWriter(ProjectSettings.GlobalizePath(Output + "shots.csv"));
        index.WriteLine("site,angle,x,z,birth,age,drive_m,energy,eye_x,eye_y,eye_z,height_above_mean_sea_m,height_above_local_water_m,forward_x,forward_y,forward_z,fov_deg,stable_visible_pixels");
        await Survey(index);
        if (_sites.Count < 3) throw new InvalidOperationException($"Only {_sites.Count} spatially separate natural cliff strikes were photographed.");
    }

    private async Task ReplayPlates()
    {
        string folder = Folder + "final/";
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(folder));
        var history = (Texture2D)ImpactMaterial.GetShaderParameter("coastal_spray_history");
        foreach (var plate in Plates)
        {
            await Advance(plate.Birth + plate.Age);
            Freeze(true);
            using var image = history.GetImage();
            var strike = MatchStrike(image, plate);
            var angle = (plate.Early ? EarlyAngles : Angles)[plate.Angle];
            PlaceCamera(strike, angle, plate.Early);
            float error = PatrolEye.GlobalPosition.DistanceTo(plate.Eye);
            float timeError = Math.Abs(Clock - strike.Event.R - plate.Age);
            float turn = Mathf.RadToDeg((-PatrolEye.GlobalBasis.Z).AngleTo(plate.Forward));
            if (error > 0.005f || timeError > 0.003f || turn > 0.06f)
                throw new InvalidOperationException($"Plate {plate.Name} differs by {error}m, {turn} degrees or {timeError}s.");
            int area = await CaptureStrike(plate.Name, folder);
            GD.Print($"Reproduced {plate.Name}, event {strike.Cell.Position} @ {strike.Event.R:F4}, drive {strike.Event.A:F4}m, " +
                $"recorded camera error {error:F5}m, angle error {turn:F4} degrees, age error {timeError:F5}s, FOV {angle.Fov}, {area} stable spray pixels.");
            Freeze(false);
        }
    }

    private ShoreStormBreaker MatchStrike(Image image, Plate plate)
    {
        var cell = PatrolSea.ImpactCells.Single(c => c.Kind == CoastalImpactKind.Rock && c.Position.DistanceTo(plate.Site) < 0.002f);
        var pixel = (Vector2I)(cell.Position + Vector2.One * CoastalImpactGpu.Side / 2f).Floor();
        for (int slot = 0; slot < CoastalImpactGpu.SpraySlots; slot++)
        {
            var record = image.GetPixelv(pixel + Vector2I.Down * (CoastalImpactGpu.Side * CoastalImpactGpu.SprayBands * slot));
            if (Math.Abs(record.R - plate.Birth) < 0.003f && Math.Abs(record.A - plate.Drive) < 0.025f)
                return new(cell, record);
        }
        throw new InvalidOperationException($"The recorded native wave at {plate.Site}, {plate.Birth}s was not found.");
    }

    private async Task Survey(StreamWriter index)
    {
        var history = (Texture2D)ImpactMaterial.GetShaderParameter("coastal_spray_history");
        var rocks = PatrolSea.ImpactCells.Where(c => c.Kind == CoastalImpactKind.Rock &&
            c.Position.DistanceTo(Pier) > (_early ? 24f : 27f) && (_early || c.Position.Length() < 116f)).ToArray();
        for (int probe = 0; probe < 160 && _sites.Count < DesiredSites; probe++)
        {
            for (int frame = 0; frame < 15; frame++) await Frame();
            if (Clock < (_early ? 2f : 7f)) continue;
            using var image = history.GetImage();
            float threshold = _early ? (probe < 70 && !_fair ? 1.3f : 0.72f)
                : (_fair ? 0.65f : probe < 110 ? 2.10f : 1.40f);
            var strikes = Active(image, rocks, Clock, threshold).ToArray();
            if (strikes.Length == 0) continue;
            Freeze(true);
            foreach (var strike in strikes)
            {
                if (_sites.Any(site => site.DistanceTo(strike.Cell.Position) < SeparationM)) continue;
                _sites.Add(strike.Cell.Position);
                foreach (var angle in _early ? EarlyAngles : Angles) await PhotographStrike(index, strike, angle);
                index.Flush();
                if (_sites.Count >= DesiredSites) break;
            }
            Freeze(false);
        }
    }

    private IEnumerable<ShoreStormBreaker> Active(Image image, CoastalImpactCell[] rocks, float clock, float threshold)
    {
        var hits = new List<ShoreStormBreaker>();
        foreach (var cell in rocks)
        {
            if (_sites.Any(site => site.DistanceTo(cell.Position) < SeparationM)) continue;
            var pixel = (Vector2I)(cell.Position + Vector2.One * CoastalImpactGpu.Side / 2f).Floor();
            for (int slot = 0; slot < CoastalImpactGpu.SpraySlots; slot++)
            {
                var hit = image.GetPixelv(pixel + Vector2I.Down * (CoastalImpactGpu.Side * CoastalImpactGpu.SprayBands * slot));
                float age = clock - hit.R;
                if (hit.A >= threshold && hit.B >= 0.38f && age >= (_early ? 0.65f : 0.85f) && age <= (_early ? 1.95f : 2.15f)) hits.Add(new(cell, hit));
            }
        }
        return hits.OrderByDescending(h => h.Event.A);
    }

    private async Task PhotographStrike(StreamWriter index, ShoreStormBreaker strike, View angle)
    {
        Vector2 p = strike.Cell.Position;
        string name = $"site-{_sites.Count:D2}-{angle.Tag}";
        var levels = PlaceCamera(strike, angle);
        int area = await CaptureStrike(name);
        var position = PatrolEye.GlobalPosition;
        var f = -PatrolEye.GlobalBasis.Z;
        string Row(float value) => value.ToString("F3", CultureInfo.InvariantCulture);
        index.WriteLine(string.Join(",", _sites.Count, angle.Tag, Row(p.X), Row(p.Y), Row(strike.Event.R), Row(Clock - strike.Event.R),
            Row(strike.Event.A), Row(strike.Event.B), Row(position.X), Row(position.Y), Row(position.Z), Row(position.Y - levels.Mean), Row(position.Y - levels.Local),
            Row(f.X), Row(f.Y), Row(f.Z), Row(angle.Fov), area));
        GD.Print($"Scout {name} rock {p}, drive {strike.Event.A:F2}m at age {Clock - strike.Event.R:F2}s, {area} stable spray pixels.");
    }

    private (float Mean, float Local) PlaceCamera(ShoreStormBreaker strike, View angle, bool? surveyEarly = null)
    {
        Vector2 p = strike.Cell.Position;
        var water = PatrolSea.ToGlobal(new(p.X, PatrolSea.TideLevel, p.Y));
        var normal = PatrolSea.GlobalBasis * new Vector3(strike.Cell.Outward.X, 0, strike.Cell.Outward.Y);
        var tangent = Vector3.Up.Cross(normal);
        var position = water + normal * angle.Out + tangent * angle.Along + Vector3.Up * angle.Elevation;
        bool early = surveyEarly ?? _early;
        var target = water + Vector3.Up * ((early ? 0 : Mathf.Clamp(strike.Event.G, 0, 5)) + angle.LookAbove);
        var eyeWater = PatrolSea.SampleHeight(new(position.X, position.Z));
        if (!early) position.Y = Math.Max(position.Y, Math.Max(water.Y + 6.5f, eyeWater + angle.Elevation));
        for (int i = 0; !early && i <= 6; i++)
        {
            float t = 0.1f * i;
            var sight = position.Lerp(target, t);
            float surface = PatrolSea.SampleHeight(new(sight.X, sight.Z));
            position.Y += Math.Max(0, (surface + 1.0f - sight.Y) / (1f - t));
        }
        PatrolEye.Fov = angle.Fov;
        PatrolEye.LookAtFromPosition(position, target);
        PatrolEye.ResetPhysicsInterpolation();
        return (water.Y, eyeWater);
    }

    private async Task<int> CaptureStrike(string name, string folder = null)
    {
        using var on = await Still();
        PatrolSpray.Hide();
        using var off = await Still();
        PatrolSpray.Show();
        using var repeat = await Still();
        if (on.GetSize() != new Vector2I(1280, 720)) throw new InvalidOperationException($"Wrong scout frame {on.GetSize()}.");
        int area = Count(on, off, repeat);
        if (on.SavePng((folder ?? Output) + name + ".png") != Error.Ok) throw new IOException("Cannot save the natural scout image.");
        return area;
    }

    private static int Count(Image first, Image bare, Image repeat)
    {
        var size = first.GetSize();
        var crop = new Rect2I(size.X / 4, size.Y / 6, size.X / 2, 2 * size.Y / 3);
        byte[] Luma(Image shot)
        {
            using var patch = shot.GetRegion(crop);
            patch.Convert(Image.Format.L8);
            return patch.GetData();
        }
        var a = Luma(first);
        var b = Luma(bare);
        var c = Luma(repeat);
        int visible = 0;
        for (int i = 0; i < a.Length; i++)
        {
            int one = a[i] - b[i], two = c[i] - b[i];
            if (Math.Sign(one) == Math.Sign(two) && Math.Min(Math.Abs(one), Math.Abs(two)) >= 8 && Math.Abs(one - two) <= 5)
                visible++;
        }
        return visible;
    }
}
