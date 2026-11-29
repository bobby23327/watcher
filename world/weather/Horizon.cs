using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class Horizon : Node3D
{
    public const int OffshorePillars = 9;
    private const int PierCorners = 8;
    public const int IceFrontSections = 672;
    public static readonly Vector2 WallArc = new Vector2(-1.98f, 2.67f);
    public static readonly Godot.Collections.Array<Vector2> FrozenCrossSection = new()
    {
        new Vector2(-1.85f, -0.22f),
        new Vector2(-1.36f, 0.015f),
        new Vector2(-0.98f, 0.075f),
        new Vector2(-0.7f, 0.16f),
        new Vector2(-0.43f, 0.24f),
        new Vector2(-0.22f, 0.33f),
        new Vector2(-0.055f, 0.45f),
        new Vector2(0.035f, 0.57f),
        new Vector2(0.065f, 0.67f),
        new Vector2(0.035f, 0.74f),
        new Vector2(-0.04f, 0.8f),
        new Vector2(-0.15f, 0.84f),
        new Vector2(-0.27f, 0.83f),
        new Vector2(-0.36f, 0.77f),
        new Vector2(-0.4f, 0.67f),
        new Vector2(-0.45f, 0.7f),
        new Vector2(-0.48f, 0.79f),
        new Vector2(-0.46f, 0.88f),
        new Vector2(-0.38f, 0.96f),
        new Vector2(-0.23f, 1.015f),
        new Vector2(-0.05f, 1.025f),
        new Vector2(0.12f, 0.98f),
        new Vector2(0.31f, 0.86f),
        new Vector2(0.56f, 0.62f),
        new Vector2(0.87f, 0.3f),
        new Vector2(1.2f, 0.08f)
    };
    public static readonly Godot.Collections.Array<float> BreakerHeadings = new() { -1.82f, -1.17f, -0.72f, -0.25f, 0.22f, 0.98f, 1.48f, 2.01f, 2.42f };
    public static readonly Godot.Collections.Array<Vector3> PlungingLip = new()
    {
        new Vector3(0.0f, 0.28f, 0.36f),
        new Vector3(0.13f, 0.43f, 0.35f),
        new Vector3(0.26f, 0.6f, 0.32f),
        new Vector3(0.4f, 0.76f, 0.275f),
        new Vector3(0.56f, 0.9f, 0.22f),
        new Vector3(0.73f, 1.015f, 0.15f),
        new Vector3(0.88f, 1.06f, 0.096f),
        new Vector3(0.995f, 1.045f, 0.065f),
        new Vector3(1.075f, 1.0f, 0.045f),
        new Vector3(1.14f, 0.93f, 0.03f),
        new Vector3(1.16f, 0.865f, 0.006f)
    };
    [ExportToolButton("Bake crystal wall")]
    public Callable BakeWallButton => Callable.From(BakeCrystalWall);
    private MeshInstance3D _wall;
    private readonly record struct Pier(Vector3 Origin, Vector3[] Lower, Vector3[] Waist, Vector3[] Upper, Vector3 Fracture);

    public override void _Ready()
    {
        _wall = GetNode<MeshInstance3D>("CrystallizedSea");
        var breakwaters = GetNode<MeshInstance3D>("AbandonedBreakwaters");
        var piers = SurveyPiers();
        breakwaters.Mesh = BuildPillars(piers);
        for (int index = 0; index < piers.Length; index++)
            AddPierCollision(breakwaters, piers[index], index);
    }

    private void BakeCrystalWall()
    {
        const string path = "res://world/weather/crystal_wall.res";
        var mesh = BuildCrystalWall();
        var error = ResourceSaver.Save(mesh, path, ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok) throw new InvalidOperationException($"Cannot bake {path}: {error}.");
        mesh.TakeOverPath(path);
        _wall.Mesh = mesh;
    }

    public void SetVisibilityBlend(Vector2 blend)
    {
        _wall.Visible = blend.Y > 0.015f;
        ((ShaderMaterial)_wall.MaterialOverride).SetShaderParameter("emergence", blend.Y);
    }

    internal ArrayMesh BuildPillars() => BuildPillars(SurveyPiers());

    private ArrayMesh BuildPillars(Pier[] piers)
    {
        using var surfaces = new SurfaceTool();
        surfaces.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var (_, lower, waist, upper, fracture) in piers)
        {
            JoinRings(surfaces, lower, waist);
            JoinRings(surfaces, waist, upper);
            for (int corner = 0; corner < PierCorners; corner++)
                Triangle(surfaces, upper[corner], upper[(corner + 1) % PierCorners], fracture);
        }
        return Finish(surfaces);
    }

    private static Pier[] SurveyPiers()
    {
        var piers = new Pier[OffshorePillars];
        for (int index = 0; index < OffshorePillars; index++)
        {
            var @base = new Vector3(-112.0f + 38.0f * index, -7.0f, -93.0f - index * 15.5f);
            var height = 30.0f + Mathf.Sin(index * 7.9f) * 9.0f - 10.0f * (index == 3 ? 1 : 0);
            piers[index] = PierProfile(@base, height, index);
        }
        return piers;
    }

    private static Pier PierProfile(Vector3 @base, float height, int index)
    {
        using var rng = new RandomNumberGenerator();
        rng.Seed = (ulong)(5187 + index);
        var lower = new Vector3[PierCorners];
        var waist = new Vector3[PierCorners];
        var upper = new Vector3[PierCorners];
        var rotationAxis = new Basis(Vector3.Up, 0.29f + Mathf.Sin(index * 4.2f) * 0.24f);
        var tilt = new Vector3(rng.RandfRange(-3.2f, 3.2f), 0, rng.RandfRange(-2.8f, 2.8f));
        for (int corner = 0; corner < PierCorners; corner++)
        {
            var theta = Mathf.Tau * corner / PierCorners + Mathf.Pi / 8.0f;
            var edge = rotationAxis * new Vector3(Mathf.Sign(Mathf.Cos(theta)) * Mathf.Pow(Mathf.Abs(Mathf.Cos(theta)), 0.32f) * 4.3f, 0, Mathf.Sign(Mathf.Sin(theta)) * Mathf.Pow(Mathf.Abs(Mathf.Sin(theta)), 0.32f) * 3.2f);
            lower[corner] = @base + edge * 1.5f;
            waist[corner] = @base + edge + Vector3.Up * height * 0.47f + tilt * 0.28f;
            upper[corner] = @base + edge * 0.91f + Vector3.Up * (height + rng.RandfRange(-2.8f, 1.4f)) + tilt;
        }
        return new(@base, lower, waist, upper, @base + tilt + Vector3.Up * (height - 1.7f));
    }

    private static void AddPierCollision(Node3D parent, Pier pier, int index)
    {
        var (origin, lower, waist, upper, _) = pier;
        var points = new Vector3[3 * PierCorners];
        for (int corner = 0; corner < PierCorners; corner++)
        {
            points[corner] = lower[corner] - origin;
            points[PierCorners + corner] = waist[corner] - origin;
            points[2 * PierCorners + corner] = upper[corner] - origin;
        }
        var body = new StaticBody3D { Name = $"Pier{index + 1}", Position = origin };
        body.AddChild(new CollisionShape3D
        {
            Name = "Hull", Shape = new ConvexPolygonShape3D { Points = points }
        });
        parent.AddChild(body);
    }

    private ArrayMesh BuildCrystalWall()
    {
        var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        Vector3[] last = IceSection(WallArc.X);
        for (int section = 1; section < IceFrontSections + 1; section++)
        {
            var theta = Mathf.Lerp(WallArc.X, WallArc.Y, (float)section / IceFrontSections);
            var next = IceSection(theta);
            JoinWaveSections(surface, last, next);
            last = next;
        }
        for (int breaker = 0; breaker < BreakerHeadings.Count; breaker++)
        {
            AddPlungingLip(surface, BreakerHeadings[breaker], breaker);
        }
        surface.GenerateNormals();
        return Finish(surface);
    }

    private float WallHeight(float theta)
    {
        var swell = Mathf.Pow(0.5f + 0.5f * Mathf.Sin(theta * 10.6f + 0.65f * Mathf.Sin(theta * 3.3f)), 1.8f);
        var brokenSteps = 1.45f * Mathf.Floor(3.0f * Mathf.Sin(theta * 43.0f + Mathf.Sin(theta * 15.0f))) + Mathf.Sin(theta * 154.0f) * 1.3f;
        var trough = 14.5f * Mathf.Exp(-Mathf.Pow((theta - 0.65f) / 0.125f, 2.0f));
        return 56.0f + 40.0f * swell + 13.0f * Mathf.Cos(theta * 3.8f) + 4.0f * Mathf.Sin(theta * 23.0f) + brokenSteps - trough;
    }

    private float ShelfDistance(float theta)
    {
        return 535.0f + 44.0f * Mathf.Sin(theta * 3.1f) + 19.0f * Mathf.Sin(theta * 7.7f);
    }

    private Vector3[] IceSection(float theta)
    {
        var radial = new Vector3(Mathf.Sin(theta), 0, -Mathf.Cos(theta));
        var tangent = new Vector3(Mathf.Cos(theta), 0, Mathf.Sin(theta));
        var height = WallHeight(theta);
        var shelf = ShelfDistance(theta);
        var crestShear = 18.0f + 13.0f * Mathf.Sin(theta * 14.2f);
        var points = new List<Vector3>();
        foreach (Vector2 profile in FrozenCrossSection)
        {
            var shelfHeight = Mathf.Max(0.0f, profile.Y);
            var ribs = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(theta * 116.0f - 5.0f * shelfHeight), 3.0f);
            var swell = Mathf.Sin(theta * 61.0f + 3.5f * shelfHeight + Mathf.Sin(theta * 9.0f));
            var distanceM = shelf + profile.X * height - ribs * 8.3f - swell * 3.0f;
            var tilt = crestShear * Mathf.Pow(shelfHeight, 2.7f);
            var plate = 3.2f * Mathf.Floor(Mathf.Sin(theta * 78.0f) * 1.8f) / 1.8f + 2.3f * Mathf.Cos(theta * 157.0f);
            var rise = profile.Y * height + plate * Mathf.SmoothStep(0.77f, 1.01f, shelfHeight);
            var point = radial * distanceM + tangent * tilt + Vector3.Up * rise;
            points.Add(point);
        }
        return points.ToArray();
    }

    private void JoinWaveSections(SurfaceTool surface, Vector3[] left, Vector3[] right)
    {
        for (int row = 0; row < left.Length - 1; row++)
        {
            Vector2 profile = FrozenCrossSection[row];
            Vector2 nextProfile = FrozenCrossSection[row + 1];
            var lip = Mathf.SmoothStep(0.69f, 1.02f, profile.Y);
            var nextLip = Mathf.SmoothStep(0.69f, 1.02f, nextProfile.Y);
            IceVertex(surface, left[row], lip);
            IceVertex(surface, left[row + 1], nextLip);
            IceVertex(surface, right[row], lip);
            IceVertex(surface, left[row + 1], nextLip);
            IceVertex(surface, right[row + 1], nextLip);
            IceVertex(surface, right[row], lip);
        }
    }

    private void AddPlungingLip(SurfaceTool surface, float theta, int index)
    {
        var radial = new Vector3(Mathf.Sin(theta), 0, -Mathf.Cos(theta));
        var tangent = new Vector3(Mathf.Cos(theta), 0, Mathf.Sin(theta));
        var height = WallHeight(theta);
        var origin = radial * (ShelfDistance(theta) + height * 0.18f);
        IReadOnlyList<Vector3> previous = Array.Empty<Vector3>();
        for (int step = 0; step < PlungingLip.Count; step++)
        {
            Vector3 profile = PlungingLip[step];
            var mid = origin + tangent * profile.X * height * (0.92f + 0.2f * Mathf.Cos(index * 1.7f)) + Vector3.Up * profile.Y * height;
            mid += radial * height * (0.7f * (1.0f - Mathf.SmoothStep(0.0f, 0.81f, profile.X)) - profile.X * (0.62f + 0.11f * Mathf.Sin(index * 1.73f)));
            var ring = CorniceRing(mid, radial, tangent, step, profile.Z * height);
            if (step > 0)
            {
                JoinCornice(surface, previous, ring, (float)step / PlungingLip.Count);
            }
            previous = ring;
        }
    }

    private Vector3[] CorniceRing(Vector3 mid, Vector3 radial, Vector3 tangent, int step, float radius)
    {
        Vector3 prior = PlungingLip[Mathf.Max(0, step - 1)];
        Vector3 next = PlungingLip[Mathf.Min(PlungingLip.Count - 1, step + 1)];
        var axis = (tangent * (next.X - prior.X) + Vector3.Up * (next.Y - prior.Y) - radial * 0.14f).Normalized();
        var across = axis.Cross(radial).Normalized();
        var ring = new List<Vector3>();
        for (int corner = 0; corner < 7; corner++)
        {
            var angle = Mathf.Tau * corner / 7.0f;
            ring.Add(mid + (radial * Mathf.Cos(angle) * 1.35f + across * Mathf.Sin(angle)) * radius);
        }
        return ring.ToArray();
    }

    private void JoinCornice(SurfaceTool surface, IReadOnlyList<Vector3> previous, IReadOnlyList<Vector3> next, float tip)
    {
        for (int corner = 0; corner < previous.Count; corner++)
        {
            var adjacent = (corner + 1) % previous.Count;
            foreach (Vector3 point in new Godot.Collections.Array<Vector3> { previous[corner], next[corner], next[adjacent], previous[corner], next[adjacent], previous[adjacent] })
            {
                IceVertex(surface, point, 0.72f + 0.28f * tip);
            }
        }
    }

    private void IceVertex(SurfaceTool surface, Vector3 point, float crest)
    {
        surface.SetColor(new Color(crest, 0.0f, 0.0f));
        surface.AddVertex(point);
    }

    private void JoinRings(SurfaceTool surface, IReadOnlyList<Vector3> lower, IReadOnlyList<Vector3> upper)
    {
        for (int index = 0; index < lower.Count; index++)
        {
            var next = (index + 1) % lower.Count;
            Triangle(surface, lower[index], upper[index], upper[next]);
            Triangle(surface, lower[index], upper[next], lower[next]);
        }
    }

    private void Triangle(SurfaceTool surface, Vector3 a, Vector3 b, Vector3 c)
    {
        // Each broken facet catches the low sun at a different angle.
        var normal = (c - a).Cross(b - a).Normalized();
        foreach (Vector3 point in new Godot.Collections.Array<Vector3> { a, b, c })
        {
            surface.SetNormal(normal);
            surface.AddVertex(point);
        }
    }

    private ArrayMesh Finish(SurfaceTool surface)
    {
        surface.Index();
        return surface.Commit();
    }
}
