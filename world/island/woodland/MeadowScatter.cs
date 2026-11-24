using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class MeadowScatter : RefCounted
{
    public enum Tuft
    {
        Fescue,
        Marram,
        SeaThrift,
        SweptFescue,
        OpenFescue,
        BankStraw,
    }

    private static readonly IReadOnlyDictionary<Tuft, string> MeshNames = new Dictionary<Tuft, string>
    {
        [Tuft.Fescue] = "red_fescue",
        [Tuft.Marram] = "marram",
        [Tuft.SeaThrift] = "sea_thrift",
        [Tuft.SweptFescue] = "swept_fescue",
        [Tuft.OpenFescue] = "open_fescue",
        [Tuft.BankStraw] = "bank_straw",
    };
    public const float HeightEpsilon = 0.1f;
    private const float GrassRootEmbedment = 0.005f;
    public TurfMesh Turf = new TurfMesh();
    public readonly List<Transform3D>[] Grass = Array.ConvertAll(Enum.GetValues<Tuft>(), _ => new List<Transform3D>());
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
            var mid = b.Lerp(c, 0.5f);
            GrowSector(a, b, mid, field, density);
            GrowSector(a, mid, c, field, density);
        }
    }

    private Vector3 RockMargin(Vector3 centre, Vector3 edge, MeadowField field)
    {
        // Salt-scoured edges expose the rock lip around each individual column.
        var patch = field.Noise.GetNoise2D(edge.X * 2.1f, edge.Z * 2.1f);
        return edge.Lerp(centre, 0.12f + 0.1f * patch);
    }

    private Vector3 RoundedMargin(Vector3 centre, Vector3 edge, MeadowField field, float influence)
    {
        if (influence == 0) return RockMargin(centre, edge, field);
        var delta = new Vector2(edge.X - centre.X, edge.Z - centre.Z);
        float r = delta.Length();
        float lobe = field.Noise.GetNoise2D(edge.X * 3.6f, edge.Z * 3.6f);
        float reach = Geology.ColumnRadius * (0.74f + 0.39f * lobe);
        // Ease into the rock lip so a moss tongue can approach a crack without bridging open air.
        float limit = r * 0.96f;
        float overlap = Mathf.Max(0, 0.15f - Mathf.Abs(reach - limit));
        float radius = Mathf.Max(0, Mathf.Min(reach, limit) - overlap * overlap / 0.60f);
        return RockMargin(centre, edge, field).Lerp(centre.Lerp(edge, radius / r), influence);
    }

    private void GrowSector(Vector3 a, Vector3 start, Vector3 end, MeadowField field, float density)
    {
        var b = RockMargin(a, start, field);
        var c = RockMargin(a, end, field);
        var influence = MeadowField.WestHollowInfluence(a);
        var surfaces = new Vector3[influence > 0 ? 3 : 1][];
        var from = RoundedMargin(a, start, field, influence);
        for (int i = 0; i < surfaces.Length; i++)
        {
            var edge = i + 1 == surfaces.Length ? end : start.Lerp(end, (i + 1f) / surfaces.Length);
            var to = RoundedMargin(a, edge, field, influence);
            surfaces[i] = Turf.AddCap(a, from, to, field);
            if (i == 1 && influence > 0.25f) PlantBankStraw(a, from.Lerp(to, 0.5f), surfaces[i], field);
            from = to;
        }
        // Keep the original sowing domain and draws; refining one rim cannot reseed the rest of the island.
        var domain = surfaces.Length == 1 ? surfaces[0] : TurfMesh.ClipToGrass([a, b, c], field);
        float count = density * Mathf.Abs((b - a).Cross(c - a).Y) * 0.5f;
        int plants = Mathf.FloorToInt(count + _random.Randf());
        for (int j = 0; j < plants; j++) Sow(a, b, c, field, domain, surfaces);
    }

    private void PlantBankStraw(Vector3 centre, Vector3 lip, Vector3[] surface, MeadowField field)
    {
        float patch = field.Noise.GetNoise2D(lip.X * 19f, lip.Z * 19f);
        if (patch < 0.34f) return;
        var foot = lip.MoveToward(centre, 0.055f);
        if (!TurfMesh.TrySurfaceHeight(surface, foot, out var top)) return;
        foot.Y = top - GrassRootEmbedment;
        float yaw = Mathf.Atan2(-0.28f, 0.96f) - Mathf.Atan2(lip.Z - centre.Z, lip.X - centre.X);
        Plant(Tuft.BankStraw, foot, yaw, 0.76f + 0.45f * patch);
    }

    private void Sow(Vector3 a, Vector3 b, Vector3 c, MeadowField field, Vector3[] domain, Vector3[][] surfaces)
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
        if (growth <= 0.0f) return;
        var chance = Mathf.Min(1f, 0.36f + growth * 1.3f);
        var roll = _random.Randf();
        if (roll > chance) return;
        if (!TurfMesh.TrySurfaceHeight(domain, point, out _)) return;
        var exposure = field.WestHollowExposure(point, growth);
        var tuft = SelectTuft(point, field, exposure);
        var scale = _random.RandfRange(0.7f, 1.17f) * (0.74f + 0.48f * Mathf.SmoothStep(0.0f, 0.8f, growth));
        var yaw = _random.RandfRange(-1.4f, 1.4f) * (1f - 0.72f * exposure);
        if (roll > chance * (1f - 0.69f * exposure)) return;
        foreach (var surface in surfaces)
        {
            if (!TurfMesh.TrySurfaceHeight(surface, point, out float top)) continue;
            point.Y = top - GrassRootEmbedment;
            Plant(tuft, point, yaw, scale * (1f - 0.28f * exposure));
            break;
        }
    }

    private void Plant(Tuft tuft, Vector3 point, float yaw, float scale)
    {
        var basis = new Basis(Vector3.Up, yaw).Scaled(Vector3.One * scale);
        Grass[(int)tuft].Add(new Transform3D(basis, point));
    }

    private Tuft SelectTuft(Vector3 point, MeadowField field, float exposure)
    {
        var gust = field.Noise.GetNoise2D(point.X * 1.24f, point.Z * 1.24f);
        var roll = _random.Randf();
        if (gust > 0.16f && roll < 0.19f)
            return Tuft.SeaThrift;
        if (roll < 0.23f + gust * 0.26f)
            return Tuft.Marram;
        if (exposure > 0.60f) return Tuft.OpenFescue;
        if (exposure > 0.26f) return Tuft.SweptFescue;
        return Tuft.Fescue;
    }

    public MultiMesh Batch(Tuft tuft)
    {
        var stand = new MultiMesh();
        stand.TransformFormat = MultiMesh.TransformFormatEnum.Transform3D;
        var path = $"res://world/island/woodland/species/{MeshNames[tuft]}.res";
        stand.Mesh = GD.Load<ArrayMesh>(path) ?? throw new InvalidOperationException($"Missing grass mesh {path}.");
        stand.InstanceCount = Grass[(int)tuft].Count;
        for (int i = 0; i < stand.InstanceCount; i++)
        {
            stand.SetInstanceTransform(i, Grass[(int)tuft][i]);
        }
        return stand;
    }
}
