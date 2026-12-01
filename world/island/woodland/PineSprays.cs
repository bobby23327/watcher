using Godot;
using LeafVertex = MeshBuilder.ShadedVertex;

public sealed class PineSprays
{
    public enum Form { NeedleSprays, LayeredFans, NeedleCards }
    public static readonly Color Shade = new Color(0.035f, 0.079f, 0.052f);
    public static readonly Color Foliage = new Color(0.094f, 0.188f, 0.091f);
    public static readonly Color SunTip = new Color(0.225f, 0.315f, 0.141f);
    public const int Whorls = 6;
    public MeshBuilder Mesh;
    public RandomNumberGenerator Random;
    public Form CrownForm { get; init; }

    public PineSprays(MeshBuilder target, RandomNumberGenerator generator)
    {
        Mesh = target;
        Random = generator;
    }

    public void Cluster(Vector3 start, Vector3 tip, float spread)
    {
        var axis = (tip - start).Normalized();
        if (CrownForm == Form.LayeredFans)
        {
            LayeredCluster(start, tip, axis, spread);
            return;
        }
        for (int i = 0; i < 4; i++)
        {
            var t = (i + 0.5f) / 4.0f;
            foreach (var signValue in new Godot.Collections.Array<float> { -1.0f, 1.0f })
            {
                float angle = signValue * Random.RandfRange(0.35f, 1.15f);
                var heading = axis.Rotated(Vector3.Up, angle);
                heading.Y += Random.RandfRange(-0.18f, 0.62f);
                var length = spread * Random.RandfRange(0.63f, 1.06f) * (1.2f - 0.31f * t);
                Spray(start.Lerp(tip, t), heading.Normalized(), length);
            }
        }
        Spray(tip, axis, spread * 0.79f);
    }

    private void LayeredCluster(Vector3 start, Vector3 tip, Vector3 axis, float spread)
    {
        int count = Random.RandiRange(3, 4);
        float side = Random.Randf() < 0.5f ? -1 : 1;
        for (int i = 0; i < count; i++, side = -side)
        {
            var t = (i + Random.RandfRange(0.15f, 0.8f)) / count;
            var direction = axis.Rotated(Vector3.Up, side * Random.RandfRange(0.44f, 1.14f));
            direction.Y += Random.RandfRange(-0.24f, 0.36f);
            Fan(start.Lerp(tip, t), direction.Normalized(), spread * Random.RandfRange(0.72f, 1.18f));
        }
        Spray(tip, axis, spread * 0.97f);
    }

    private void Fan(Vector3 foot, Vector3 axis, float length)
    {
        var across = axis.Cross(Vector3.Up).Normalized().Rotated(axis, Random.RandfRange(-0.43f, 0.43f));
        var up = across.Cross(axis);
        var tint = Foliage.Lerp(SunTip, Random.RandfRange(0.04f, 0.36f));
        var centre = foot + axis * length * 0.48f;
        var crest = new LeafVertex(centre + up * length * 0.095f, up, tint, 0.34f);
        var keel = new LeafVertex(centre - up * length * 0.035f, -up, tint.Lerp(Shade, 0.48f), 0.34f);
        var root = new LeafVertex(foot, up, Shade, 0);
        var end = new LeafVertex(foot + axis * length, (up + axis * 0.35f).Normalized(), tint.Lerp(SunTip, 0.36f), 1);
        FanEdge(root, end, crest, keel, axis, across, length, 1);
        FanEdge(root, end, crest, keel, axis, across, length, -1);
    }

    private void FanEdge(LeafVertex root, LeafVertex end, LeafVertex crest, LeafVertex keel,
        Vector3 axis, Vector3 across, float length, int side)
    {
        var previous = root;
        var outward = across * side;
        float width = length * Random.RandfRange(0.14f, 0.22f);
        float fullness = Random.RandfRange(0.72f, 1.22f);
        float lift = length * Random.RandfRange(-0.028f, 0.039f);
        float taper = Random.RandfRange(0.78f, 1.06f);
        for (int i = 1; i <= 4; i++)
        {
            float t = i / 5f;
            float arc = Mathf.Sin(Mathf.Pi * Mathf.Pow(t, fullness));
            var position = root.Position + axis * (length * t) + outward * (width * Mathf.Pow(arc, taper)) + crest.Normal * (lift * arc);
            var normal = (crest.Normal + outward * (0.47f * arc) + axis * (0.30f * t)).Normalized();
            var edge = new LeafVertex(position, normal, crest.Tint.Lerp(end.Tint, t * t), t);
            FanFacet(crest, keel, previous, edge, side);
            previous = edge;
        }
        FanFacet(crest, keel, previous, end, side);
    }

    private void FanFacet(LeafVertex crest, LeafVertex keel, LeafVertex a, LeafVertex b, int side)
    {
        if (side < 0) (a, b) = (b, a);
        Mesh.Triangle(crest, a, b);
        Mesh.Triangle(keel, b with { Normal = -b.Normal }, a with { Normal = -a.Normal });
    }

    private void Spray(Vector3 root, Vector3 axis, float length)
    {
        var across = axis.Cross(Vector3.Up).Normalized();
        across = across.Rotated(axis, Random.RandfRange(-0.76f, 0.76f));
        var ridge = across.Cross(axis).Normalized();
        var tint = Foliage.Lerp(SunTip, Random.RandfRange(0.0f, 0.68f));
        var cards = CrownForm == Form.NeedleCards;
        for (int i = 0; i < Whorls; i++)
        {
            var u = i / (float)Whorls;
            var v = (i + 1.0f) / (float)Whorls;
            var width = length * (0.055f + 0.17f * Mathf.Sin(Mathf.Pi * (0.1f + u * 0.84f)));
            var from = root + axis * length * u + ridge * width * 0.25f;
            var to = root + axis * length * v + ridge * width * 0.21f;
            Needle(from, to, axis * length, -across * width, tint, cards);
            Needle(from, to, axis * length, across * width, tint, cards);
        }
        if (cards) NeedleCard(root, axis * length, across * length, ridge * length, tint);
    }

    private void Needle(Vector3 from, Vector3 to, Vector3 length, Vector3 side, Color tint, bool cards)
    {
        float barbing = Random.RandfRange(0.12f, 0.21f);
        var color = tint.Darkened(Random.RandfRange(0.01f, 0.2f));
        // Advance the same random stream so the near and far crowns share branch and spray placement.
        if (cards) return;
        var barb = from + side + length * barbing;
        var heel = from + side * 0.69f - length * 0.067f;
        Mesh.Triangle(from, to, barb, color, new Vector3(0.36f, 0.57f, 0.88f));
        Mesh.Triangle(heel, from, barb, color.Lerp(Shade, 0.44f), new Vector3(0.52f, 0.36f, 0.88f));
    }

    private void NeedleCard(Vector3 root, Vector3 length, Vector3 across, Vector3 ridge, Color tint)
    {
        var shoulder = root + length * 0.54f;
        var crest = shoulder + ridge * 0.052f;
        var tip = root + length * 1.04f;
        var left = shoulder - across * 0.17f;
        var right = shoulder + across * 0.17f;
        var color = tint.Darkened(0.11f);
        var rootWeights = new Vector3(0.36f, 0.64f, 0.88f);
        Mesh.Triangle(root, crest, left, color, rootWeights);
        Mesh.Triangle(root, right, crest, color, new Vector3(rootWeights.X, rootWeights.Z, rootWeights.Y));
        Mesh.Triangle(crest, tip, left, color, new Vector3(0.64f, 0.88f, 0.88f));
        Mesh.Triangle(right, tip, crest, color, new Vector3(0.88f, 0.88f, 0.64f));
    }
}
