using Godot;
using System.Collections.Generic;

public partial class TidalDeposits : RefCounted
{
    public static readonly Color WetSlate = new Color("#303f40");
    public static readonly Color Ferric = new Color("#6d5a48");
    public static readonly Color ShellTint = new Color("#c0b49a");
    public static readonly Color Wood = new Color("#726351");
    public static readonly Color WornEnd = new Color("#9b886a");
    public static readonly Color KelpTint = new Color("#575c36");
    private const float SkirtSamplingSpacing = 0.18f;
    private const float SkirtEmbedFraction = 0.08f;
    public const int ShellRibs = 7;
    public const int ShoalRocks = 132;
    public const int ShingleBanks = 36;
    public const int KelpBeds = 88;
    internal readonly StrandlineBake Strandline = new();
    private MeshBuilder Shingle => Strandline.Surface;
    public MeshBuilder Outcrops = new MeshBuilder();
    public MeshBuilder Kelp = new MeshBuilder(MeshBuilder.VertexData.WindWeighted);
    public RandomNumberGenerator Rng = new RandomNumberGenerator();
    public ShelfProfile Profile;
    public ShelfMesh Survey;

    public void Build(ShelfProfile settings, ShelfMesh terrain)
    {
        Survey = terrain;
        Profile = settings;
        Rng.Seed = (ulong)settings.SedimentSeed;
        ScatterOutcrops();
        ScatterShingle();
        ScatterShells();
        ScatterKelp();
        Driftwood();
        DressSwash();
        DressRockLedges("cliff_collision", Vector2.Zero);
        DressRockLedges("satellite_cliff_collision", SiteLayout.Horizontal(CoastalLayout.SatelliteOrigin));
    }

    private Vector3 Ground(Vector2 point)
    {
        return new Vector3(point.X, Survey.SurfaceHeight(point), point.Y);
    }

    private Vector2 CoastalPatch()
    {
        var outer = Rng.Randf() < 0.37f;
        var radii = outer ? Profile.OuterIslandRadii : new Vector2(31.0f, 21.5f);
        var centre = outer ? Profile.OuterIsland : Vector2.Zero;
        return centre + Vector2.FromAngle(Rng.Randf() * Mathf.Tau) * radii * Rng.RandfRange(1.17f, 2.2f);
    }

    private void ScatterOutcrops()
    {
        for (int i = 0; i < ShoalRocks; i++)
        {
            var site = CoastalPatch();
            if (Survey.SurfaceHeight(site) > -0.8f || site.DistanceTo(new Vector2(-9.8f, -24.8f)) < 5.6f)
                continue;
            var size = Rng.RandfRange(0.36f, 1.85f);
            var rockCount = Rng.RandiRange(2, 5);
            for (int n = 0; n < rockCount; n++)
            {
                var p = site + Vector2.FromAngle(Rng.Randf() * Mathf.Tau) * Rng.RandfRange(0.0f, 2.5f);
                var large = size * Rng.RandfRange(0.37f, 1.0f);
                var tint = WetSlate.Lerp(Ferric, Rng.RandfRange(0.02f, 0.42f));
                Cobble(Outcrops, Ground(p), large, tint);
            }
        }
        foreach (Vector2 site in new Godot.Collections.Array<Vector2> { new Vector2(-18.8f, 26.7f), new Vector2(-17.2f, 27.6f), new Vector2(-17.9f, 29.4f) })
        {
            Cobble(Outcrops, Ground(site), Rng.RandfRange(0.48f, 1.05f), WetSlate);
        }
    }

    private void Cobble(MeshBuilder surface, Vector3 @base, float size, Color tint, Vector3? ledgeNormal = null)
    {
        var sides = Rng.RandiRange(6, 8);
        var turning = Rng.RandfRange(-0.7f, 0.7f) + 0.48f;
        var top = @base + new Vector3(size * 0.12f, size * Rng.RandfRange(0.29f, 0.46f), 0);
        var rim = new List<Vector3>();
        for (int i = 0; i < sides; i++)
        {
            var direction = Vector2.FromAngle(Mathf.Tau * (float)i / sides);
            var shape = (direction * new Vector2(size, size * 0.57f)).Rotated(turning);
            shape *= Rng.RandfRange(0.81f, 1.16f);
            rim.Add(new Vector3(shape.X, 0, shape.Y));
        }
        bool loose = surface == Shingle;
        var feet = loose ? rim.ConvertAll(p => LooseFoot(@base, p * 0.77f, ledgeNormal)).ToArray() : FittedSkirt(@base, size, rim);
        var flank = @base + Vector3.Up * size * 0.09f;
        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides;
            var a = flank + rim[i];
            var b = flank + rim[next];
            if (loose) { a.Y += feet[i].Y - @base.Y; b.Y += feet[next].Y - @base.Y; }
            surface.Quad(feet[i], a, b, feet[next], tint.Darkened(0.17f));
            surface.Triangle(top, b, a, tint.Lightened(Rng.RandfRange(0.01f, 0.12f)));
            if (loose) surface.Triangle(@base, feet[i], feet[next], tint.Darkened(0.18f));
        }
    }

    private Vector3 LooseFoot(Vector3 centre, Vector3 offset, Vector3? ledgeNormal)
    {
        var foot = centre + offset;
        foot.Y = ledgeNormal is Vector3 n ? centre.Y - n.Dot(offset) / n.Y : Survey.SurfaceHeight(SiteLayout.Horizontal(foot));
        return foot;
    }

    private Vector3[] FittedSkirt(Vector3 centre, float size, List<Vector3> rim)
    {
        var feet = new Vector3[rim.Count];
        for (int i = 0; i < feet.Length; i++)
            feet[i] = centre + rim[i] * 0.83f - Vector3.Up * size * 0.57f;
        for (int i = 0; i < feet.Length; i++)
        {
            int next = (i + 1) % feet.Length;
            Vector2 a = new(feet[i].X, feet[i].Z);
            Vector2 b = new(feet[next].X, feet[next].Z);
            int samples = Mathf.Max(1, Mathf.CeilToInt(a.DistanceTo(b) / SkirtSamplingSpacing));
            float bottom = float.PositiveInfinity;
            for (int step = 0; step <= samples; step++)
                bottom = Mathf.Min(bottom, Survey.SurfaceHeight(a.Lerp(b, (float)step / samples)));
            bottom -= size * SkirtEmbedFraction;
            feet[i].Y = Mathf.Min(feet[i].Y, bottom);
            feet[next].Y = Mathf.Min(feet[next].Y, bottom);
        }
        return feet;
    }

    private void ScatterShingle()
    {
        for (int i = 0; i < ShingleBanks; i++)
        {
            var x = Rng.RandfRange(-18.7f, -2.8f);
            var z = Profile.SwashZ(x) - Rng.RandfRange(3.2f, 6.9f);
            var pebbleCount = Rng.RandiRange(5, 13);
            for (int j = 0; j < pebbleCount; j++)
            {
                var site = new Vector2(x + Rng.Randfn() * 1.25f, z + Rng.Randfn() * 0.4f);
                if (Survey.SurfaceHeight(site) > 0.06f)
                {
                    var tint = WetSlate.Lerp(Ferric, Rng.Randf());
                    Strandline.Begin(ShoreBody.MaterialKind.Pebble, Vector3.Right);
                    Cobble(Shingle, Ground(site), Rng.RandfRange(0.045f, 0.24f), tint);
                }
            }
        }
    }

    private void ScatterShells()
    {
        for (int i = 0; i < 55; i++)
        {
            var x = Rng.RandfRange(-18.3f, -0.7f);
            var p = new Vector2(x, Profile.SwashZ(x) - Rng.RandfRange(4.3f, 11.1f));
            if (Survey.SurfaceHeight(p) > 0.26f)
            {
                Shell(Ground(p), Rng.RandfRange(0.04f, 0.11f));
            }
        }
    }

    private void Shell(Vector3 @base, float width)
    {
        var theta = Rng.Randf() * Mathf.Tau;
        Strandline.Begin(ShoreBody.MaterialKind.Shell, new Vector3(Mathf.Cos(theta), 0, Mathf.Sin(theta)));
        var crown = @base + Vector3.Up * width * 0.42f;
        for (int i = 0; i < ShellRibs; i++)
        {
            var a = Vector2.FromAngle(theta + Mathf.Lerp(-1.08f, 1.08f, (float)i / ShellRibs));
            var b = Vector2.FromAngle(theta + Mathf.Lerp(-1.08f, 1.08f, (float)(i + 1) / ShellRibs));
            Vector2 bed = new(@base.X, @base.Z);
            var left = Ground(bed + a * width);
            var right = Ground(bed + b * width);
            var shade = ShellTint.Darkened((float)(i % 2) * 0.16f);
            Shingle.Triangle(crown, right, left, shade);
            if (i == 0) Shingle.Triangle(@base, crown, left, shade.Darkened(0.2f));
            if (i == ShellRibs - 1) Shingle.Triangle(@base, right, crown, shade.Darkened(0.2f));
            Shingle.Triangle(@base, left, right, shade.Darkened(0.12f));
        }
    }

    private void ScatterKelp()
    {
        for (int i = 0; i < KelpBeds; i++)
        {
            var patch = CoastalPatch();
            var bedSize = Rng.RandiRange(4, 9);
            for (int j = 0; j < bedSize; j++)
            {
                var site = patch + new Vector2(Rng.Randfn(), Rng.Randfn()) * 1.4f;
                var root = Ground(site);
                if (root.Y < -1.3f && root.Y > -13.8f)
                {
                    var frondCount = Rng.RandiRange(3, 6);
                    for (int n = 0; n < frondCount; n++)
                    {
                        Frond(root, Rng.RandfRange(0.5f, Mathf.Min(2.2f, -root.Y * 0.65f)));
                    }
                }
            }
        }
    }

    private void Frond(Vector3 root, float height)
    {
        var axis = Vector2.FromAngle(Rng.Randf() * Mathf.Tau);
        var side = new Vector3(axis.Y, 0, -axis.X);
        var reach = new Vector3(axis.X, 0, axis.Y) * height * Rng.RandfRange(0.19f, 0.52f);
        var previous = root;
        var previousWidth = 0.012f;
        var tint = KelpTint.Lerp(new Color("#394830"), Rng.Randf());
        const int sections = 5;
        for (int segment = 1; segment < sections + 1; segment++)
        {
            var t = (float)segment / sections;
            var p = root + Vector3.Up * height * t + reach * (t * t);
            p += side * Mathf.Sin(t * 8.0f + reach.X) * height * 0.06f;
            var width = Mathf.Max(0.003f, Mathf.Sin(Mathf.Pi * t) * height * 0.069f);
            var weights = new Vector4(t - 1.0f / sections, t - 1.0f / sections, t, t);
            Kelp.Quad(previous - side * previousWidth, previous + side * previousWidth, p + side * width, p - side * width, tint, weights);
            previous = p;
            previousWidth = width;
        }
    }

    private void Driftwood()
    {
        foreach (Vector2 site in new Godot.Collections.Array<Vector2>
        {
            new Vector2(-14.9f, 27.1f),
            new Vector2(-16.5f, 26.6f),
            new Vector2(-6.4f, 27.3f),
            new Vector2(-10.2f, 26.6f)
        })
        {
            var crossShore = Vector2.FromAngle(Rng.RandfRange(-0.47f, 0.38f));
            float length = Rng.RandfRange(1.25f, 2.75f);
            float radius = Rng.RandfRange(0.06f, 0.12f);
            Branch(site, crossShore, length, radius);
        }
    }

    private void Branch(Vector2 site, Vector2 axis, float length, float radius)
    {
        var a = Ground(site) + Vector3.Up * radius;
        var b = Ground(site + axis * length) + Vector3.Up * radius;
        Strandline.Begin(ShoreBody.MaterialKind.Driftwood, b - a);
        Shingle.Tube(a, b, radius, Wood, 7);
        var fork = a.Lerp(b, 0.60f);
        var spur = axis.Rotated(0.68f) * Mathf.Min(length * 0.36f, 0.55f);
        Shingle.Tube(fork, fork + new Vector3(spur.X, radius * 1.25f, spur.Y), radius * 0.46f, WornEnd, 6);
    }

    private Vector2 BeachOutward(float x)
    {
        float dz = Profile.SwashZ(x + 0.5f) - Profile.SwashZ(x - 0.5f);
        return new Vector2(-dz, 1).Normalized();
    }

    private void DressRockLedges(string shape, Vector2 origin)
    {
        var caps = new RockSurface(GD.Load<ConcavePolygonShape3D>($"res://world/island/meshes/{shape}.res"));
        var used = new List<Vector2>();
        for (int face = 0; face < caps.Vertices.Count && used.Count < 12; face += 3)
        {
            var centre = (caps.Vertices[face] + caps.Vertices[face + 1] + caps.Vertices[face + 2]) / 3;
            var local = SiteLayout.Horizontal(centre);
            var world = local + origin;
            float bed = caps.ElevationAt(local);
            if (Mathf.Abs(bed - centre.Y) > 0.015f || bed < -0.45f || bed > 1.2f || bed < Survey.SurfaceHeight(world) + 0.06f) continue;
            if (used.Exists(p => p.DistanceSquaredTo(local) < 2.25f)) continue;
            used.Add(local);
            Strandline.Begin(ShoreBody.MaterialKind.Pebble, Vector3.Right);
            var normal = (caps.Vertices[face + 2] - centre).Cross(caps.Vertices[face + 1] - centre).Normalized();
            Cobble(Shingle, new Vector3(world.X, bed, world.Y), Rng.RandfRange(0.09f, 0.18f), WetSlate, normal);
        }
        if (used.Count == 0) throw new System.InvalidOperationException($"No tidal ledges on {shape}.");
    }

    private void DressSwash()
    {
        const int patches = 12;
        for (int i = 0; i < patches; i++)
        {
            float x = Mathf.Lerp(-18.2f, -2.6f, (i + 0.5f) / patches);
            var p = new Vector2(x, Profile.SwashZ(x) + Rng.RandfRange(-1.2f, 0.65f));
            var outward = BeachOutward(x);
            Strandline.Begin(ShoreBody.MaterialKind.Pebble, Vector3.Right);
            Cobble(Shingle, Ground(p), Rng.RandfRange(0.09f, 0.18f), WetSlate.Lerp(Ferric, Rng.Randf()));
            Shell(Ground(p + outward * 0.40f), Rng.RandfRange(0.065f, 0.11f));
            if (i % 3 == 1) Plank(p - outward * 0.5f, outward);
            if (i % 6 == 3) Branch(p + outward * 0.85f, outward.Orthogonal(), 0.92f, 0.055f);
        }
    }

    private void Plank(Vector2 p, Vector2 outward)
    {
        var axis = outward.Orthogonal().Rotated(Rng.RandfRange(-0.55f, 0.55f));
        var cross = axis.Orthogonal() * Rng.RandfRange(0.08f, 0.14f);
        var end = axis * Rng.RandfRange(0.42f, 0.82f);
        Vector2[] rim = [p - end - cross, p + end - cross, p + end * 0.86f,
            p + end * 1.06f + cross * 0.46f, p + end * 0.94f + cross, p - end + cross];
        var a = Ground(p - end);
        var b = Ground(p + end);
        Strandline.Begin(ShoreBody.MaterialKind.Plank, b - a);
        Vector3 Bottom(Vector2 pos) => new(pos.X, a.Lerp(b, 0.5f + (pos - p).Dot(end) / (2 * end.LengthSquared())).Y, pos.Y);
        var thick = Vector3.Up * 0.052f;
        for (int i = 0; i < rim.Length; i++)
        {
            var here = Bottom(rim[i]);
            var next = Bottom(rim[(i + 1) % rim.Length]);
            Shingle.Triangle(Bottom(p) + thick, here + thick, next + thick, Wood.Lightened(0.11f));
            Shingle.Triangle(Bottom(p), next, here, Wood.Darkened(0.13f));
            Shingle.Quad(here, next, next + thick, here + thick, i is 0 or 4 ? Wood : WornEnd);
        }
    }
}
