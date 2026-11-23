using Godot;

public sealed class PineSprays
{
    public static readonly Color Shade = new Color(0.035f, 0.079f, 0.052f);
    public static readonly Color Foliage = new Color(0.094f, 0.188f, 0.091f);
    public static readonly Color SunTip = new Color(0.225f, 0.315f, 0.141f);
    public const int Whorls = 6;
    public MeshBuilder Mesh;
    public RandomNumberGenerator Random;

    public PineSprays(MeshBuilder target, RandomNumberGenerator generator)
    {
        Mesh = target;
        Random = generator;
    }

    public void Cluster(Vector3 start, Vector3 tip, float spread)
    {
        var axis = (tip - start).Normalized();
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

    private void Spray(Vector3 root, Vector3 axis, float length)
    {
        var across = axis.Cross(Vector3.Up).Normalized();
        across = across.Rotated(axis, Random.RandfRange(-0.76f, 0.76f));
        var ridge = across.Cross(axis).Normalized();
        var tint = Foliage.Lerp(SunTip, Random.RandfRange(0.0f, 0.68f));
        for (int i = 0; i < Whorls; i++)
        {
            var u = i / (float)Whorls;
            var v = (i + 1.0f) / (float)Whorls;
            var width = length * (0.055f + 0.17f * Mathf.Sin(Mathf.Pi * (0.1f + u * 0.84f)));
            var from = root + axis * length * u + ridge * width * 0.25f;
            var to = root + axis * length * v + ridge * width * 0.21f;
            foreach (float signValue in new Godot.Collections.Array<float> { -1.0f, 1.0f })
            {
                var barb = from + across * width * signValue + axis * length * Random.RandfRange(0.12f, 0.21f);
                var heel = from + across * width * signValue * 0.69f - axis * length * 0.067f;
                var color = tint.Darkened(Random.RandfRange(0.01f, 0.2f));
                Mesh.Triangle(from, to, barb, color, new Vector3(0.36f, 0.57f, 0.88f));
                Mesh.Triangle(heel, from, barb, color.Lerp(Shade, 0.44f), new Vector3(0.52f, 0.36f, 0.88f));
            }
        }
    }
}
