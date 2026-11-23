using Godot;

[Tool]
public partial class MeadowScatter : RefCounted
{
    public enum Species
    {
        Fescue,
        Marram,
        Thrift,
    }

    public static readonly Godot.Collections.Array<ArrayMesh> SpeciesMeshes = new()
    {
        GD.Load<ArrayMesh>("res://world/island/woodland/species/red_fescue.res"),
        GD.Load<ArrayMesh>("res://world/island/woodland/species/marram.res"),
        GD.Load<ArrayMesh>("res://world/island/woodland/species/sea_thrift.res")
    };
    public const float HeightEpsilon = 0.1f;
    private const float GrassRootEmbedment = 0.005f;
    public TurfMesh Turf = new TurfMesh();
    public Godot.Collections.Array<Godot.Collections.Array> Grass = new() { new Godot.Collections.Array { }, new Godot.Collections.Array { }, new Godot.Collections.Array { } };
    private RandomNumberGenerator _random = new RandomNumberGenerator();

    public void Build(RockSurface rock, MeadowField field, float density, int seedValue)
    {
        _random.Seed = (ulong)seedValue;
        for (int i = 0; i < rock.Vertices.Count; i += 3)
        {
            var a = rock.Vertices[i];
            var b = rock.Vertices[i + 1];
            var c = rock.Vertices[i + 2];
            var centre = (a + b + c) / 3.0f;
            if (field.Strength(centre) < -0.22f || !field.AllowsGrowth(centre))
                continue;
            if (!field.AllowsGrowth(a) || !field.AllowsGrowth(b) || !field.AllowsGrowth(c))
                continue;
            if (rock.ElevationAt(new Vector2(centre.X, centre.Z)) > centre.Y + HeightEpsilon)
                continue;
            var lip = RockMargin(a, b.Lerp(c, 0.5f), field);
            GrowSector(a, RockMargin(a, b, field), lip, field, density);
            GrowSector(a, lip, RockMargin(a, c, field), field, density);
        }
    }

    private Vector3 RockMargin(Vector3 centre, Vector3 edge, MeadowField field)
    {
        // Salt-scoured edges expose the rock lip around each individual column.
        var patch = field.Noise.GetNoise2D(edge.X * 2.1f, edge.Z * 2.1f);
        return edge.Lerp(centre, 0.12f + 0.1f * patch);
    }

    private void GrowSector(Vector3 a, Vector3 b, Vector3 c, MeadowField field, float density)
    {
        var surface = Turf.AddCap(a, b, c, field);
        var count = density * Mathf.Abs((b - a).Cross(c - a).Y) * 0.5f;
        var plantCount = Mathf.FloorToInt(count + _random.Randf());
        for (int j = 0; j < plantCount; j++)
        {
            Sow(a, b, c, field, surface);
        }
    }

    private void Sow(Vector3 a, Vector3 b, Vector3 c, MeadowField field, Vector3[] surface)
    {
        var u = _random.Randf();
        var v = _random.Randf();
        if (u + v > 1.0f)
        {
            u = 1.0f - u;
            v = 1.0f - v;
        }
        var point = a + (b - a) * u + (c - a) * v;
        var growth = field.Strength(point);
        if (growth <= 0.0f || _random.Randf() > Mathf.Clamp(0.36f + growth * 1.3f, 0.0f, 1.0f))
            return;
        if (!TurfMesh.TrySurfaceHeight(surface, point, out var top)) return;
        point.Y = top - GrassRootEmbedment;
        var species = SelectSpecies(point, field);
        var scale = _random.RandfRange(0.7f, 1.17f) * (0.74f + 0.48f * Mathf.SmoothStep(0.0f, 0.8f, growth));
        var basis = new Basis(Vector3.Up, _random.RandfRange(-1.4f, 1.4f)).Scaled(Vector3.One * scale);
        Grass[(int)species].Add(new Transform3D(basis, point));
    }

    private Species SelectSpecies(Vector3 point, MeadowField field)
    {
        var gust = field.Noise.GetNoise2D(point.X * 1.24f, point.Z * 1.24f);
        var roll = _random.Randf();
        if (gust > 0.16f && roll < 0.19f)
            return Species.Thrift;
        if (roll < 0.23f + gust * 0.26f)
            return Species.Marram;
        return Species.Fescue;
    }

    public MultiMesh Batch(Species species)
    {
        var stand = new MultiMesh();
        stand.TransformFormat = MultiMesh.TransformFormatEnum.Transform3D;
        stand.Mesh = SpeciesMeshes[(int)species];
        stand.InstanceCount = Grass[(int)species].Count;
        for (int i = 0; i < stand.InstanceCount; i++)
        {
            stand.SetInstanceTransform(i, (Transform3D)Grass[(int)species][i]);
        }
        return stand;
    }
}
