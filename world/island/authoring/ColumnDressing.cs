using Godot;

public partial class ColumnDressing : RefCounted
{
    public static readonly Color Fescue = new Color(0.32f, 0.225f, 0.093f);
    public static readonly Color Straw = new Color(0.53f, 0.405f, 0.19f);
    public static readonly Color Lichen = new Color(0.13f, 0.16f, 0.057f);
    public static readonly Color Salt = new Color(0.49f, 0.51f, 0.43f);
    public const float BladeKneeWeight = 0.36f;
    public MeshBuilder Flora = new MeshBuilder(MeshBuilder.VertexData.WindWeighted);

    public void Scatter(Vector2 site, Vector3[] rim, float humidity, RandomNumberGenerator random)
    {
        var edge = random.RandiRange(0, rim.Length - 1);
        var anchor = rim[edge].Lerp(rim[(edge + 1) % rim.Length], random.RandfRange(0.18f, 0.82f));
        var middle = new Vector3(site.X, anchor.Y + 0.055f, site.Y);
        if (humidity > 0.05f && random.Randf() < 0.54f)
        {
            LichenPatch(anchor.Lerp(middle, 0.35f), random);
        }
        if (humidity > -0.12f && random.Randf() < 0.23f)
        {
            Tussock(anchor.Lerp(middle, 0.33f), random);
        }
        if (random.Randf() < 0.071f)
        {
            SaltSpines(anchor.Lerp(middle, 0.27f), random);
        }
    }

    public void Tussock(Vector3 root, RandomNumberGenerator random)
    {
        var scale = random.RandfRange(0.58f, 1.35f);
        var bladeCount = random.RandiRange(16, 32);
        for (int blade = 0; blade < bladeCount; blade++)
        {
            var angle = random.Randf() * Mathf.Tau;
            var tip = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            var offset = tip * random.RandfRange(0.0f, 0.13f) * scale;
            var @base = root + offset;
            var wind = (new Vector3(0.85f, 0, -0.26f) + tip * 0.85f) * random.RandfRange(0.12f, 0.38f);
            var bend = @base + (wind * 0.25f + Vector3.Up * random.RandfRange(0.23f, 0.47f)) * scale;
            var end = bend + (wind + Vector3.Down * random.RandfRange(-0.08f, 0.16f)) * scale;
            var width = new Vector3(-tip.Z, 0, tip.X) * random.RandfRange(0.009f, 0.022f) * scale;
            var color = Fescue.Lerp(Straw, random.Randf() * 0.85f);
            Flora.Quad(@base - width, @base + width, bend + width * 0.65f, bend - width * 0.65f, color.Darkened(0.15f), new Vector4(0.0f, 0.0f, BladeKneeWeight, BladeKneeWeight));
            Flora.Triangle(bend - width * 0.65f, bend + width * 0.65f, end, color, new Vector3(BladeKneeWeight, BladeKneeWeight, 1.0f));
        }
    }

    public void LichenPatch(Vector3 root, RandomNumberGenerator random)
    {
        var clumpCount = random.RandiRange(4, 9);
        for (int clump = 0; clump < clumpCount; clump++)
        {
            var heading = Vector2.FromAngle(random.Randf() * Mathf.Tau);
            var offset = heading * random.RandfRange(0.04f, 0.28f);
            var centre = root + new Vector3(offset.X, 0.04f, offset.Y);
            var radius = random.RandfRange(0.065f, 0.21f);
            var tint = Lichen * random.RandfRange(0.48f, 1.18f);
            for (int i = 0; i < 6; i++)
            {
                var a = Vector2.FromAngle(i * Mathf.Tau / 6) * radius;
                var b = Vector2.FromAngle((i + 1) * Mathf.Tau / 6) * radius;
                Flora.Triangle(centre, centre + new Vector3(b.X, -0.035f, b.Y), centre + new Vector3(a.X, -0.035f, a.Y), tint);
            }
        }
    }

    public void SaltSpines(Vector3 root, RandomNumberGenerator random)
    {
        var shardCount = random.RandiRange(3, 7);
        for (int shard = 0; shard < shardCount; shard++)
        {
            var offset = new Vector3(random.RandfRange(-0.13f, 0.13f), 0.025f, random.RandfRange(-0.14f, 0.14f));
            var height = random.RandfRange(0.027f, 0.081f);
            Flora.Tube(root + offset, root + offset + Vector3.Up * height, height * 0.38f, Salt, 4);
        }
    }
}
