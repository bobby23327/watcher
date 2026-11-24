using Godot;
using System;
using LeafVertex = MeshBuilder.ShadedVertex;

public partial class GrassModel : RefCounted
{
    public enum Habit
    {
        Fescue,
        Tussock,
        Flowering,
        SweptFescue,
        OpenFescue,
        BankStraw,
    }

    public static readonly Color BaseGreen = new Color(0.075f, 0.155f, 0.036f);
    public static readonly Color ReedGreen = new Color(0.24f, 0.34f, 0.096f);
    public static readonly Color Bleached = new Color(0.54f, 0.43f, 0.205f);
    private const float StemFlex = 0.72f;
    private const float FullBladeTravelLength = 0.43f;
    private readonly MeshBuilder _mesh = new(MeshBuilder.VertexData.TexturedFoliage);
    private readonly RandomNumberGenerator _random = new();
    private readonly record struct Shape(int Blades, float Height, float Spread, float Lean, float InnerRadius, float Dryness = 0);
    private static Shape Silhouette(Habit habit) => habit switch
    {
        Habit.Fescue => new(13, 0.29f, 0.63f, 0.22f, 0.013f),
        Habit.SweptFescue => new(12, 0.24f, 0.50f, 1.27f, 0.018f),
        Habit.OpenFescue => new(11, 0.21f, 1.15f, 0.34f, 0.10f),
        Habit.Tussock => new(17, 0.58f, 0.73f, 0.47f, 0.025f),
        Habit.Flowering => new(13, 0.11f, 1.35f, 0.23f, 0.014f),
        Habit.BankStraw => new(5, 0.075f, 0.48f, 2.25f, 0.004f, 0.83f),
        _ => throw new ArgumentOutOfRangeException(nameof(habit))
    };

    public ArrayMesh Build(Habit habit, int seedValue)
    {
        _random.Seed = (ulong)seedValue;
        var shape = Silhouette(habit);
        for (int i = 0; i < shape.Blades; i++)
        {
            var heading = _random.Randf() * Mathf.Tau;
            var direction = new Vector3(Mathf.Cos(heading), 0, Mathf.Sin(heading));
            Blade(direction, shape);
        }
        if (habit == Habit.Tussock)
        {
            for (int i = 0; i < 3; i++)
            {
                SeedHead();
            }
        }
        if (habit == Habit.Flowering)
        {
            for (int i = 0; i < 3; i++)
            {
                Thrift();
            }
        }
        return _mesh.Commit();
    }

    private void Blade(Vector3 direction, Shape shape)
    {
        float length = shape.Height * _random.RandfRange(0.63f, 1.27f);
        var foot = direction * (shape.InnerRadius + _random.RandfRange(0, 0.061f));
        var sweep = direction * shape.Spread + new Vector3(0.96f, 0, -0.28f) * shape.Lean;
        float tipHeight = _random.RandfRange(0.67f, 1.10f) - shape.Dryness * 1.23f;
        var halfWidth = _random.RandfRange(0.009f, 0.017f);
        float dry = Mathf.Max(shape.Dryness, Mathf.Pow(_random.Randf(), 3) * 0.78f);
        var start = BaseGreen.Lerp(Bleached, shape.Dryness * 0.48f);
        var end = ReedGreen.Lerp(Bleached, dry);
        var tip = foot + length * (sweep + Vector3.Up * tipHeight);
        var curve = new GrassBlade(foot, foot + Vector3.Up * (length * 0.76f), tip, halfWidth * (1 - 0.61f * shape.Dryness),
            start, end, Mathf.Min(1, length / FullBladeTravelLength));
        int spans = length * sweep.Length() > 0.26f || shape.Dryness > 0 ? 5 : 3;
        curve.Append(_mesh, spans);
    }

    private void SeedHead()
    {
        var root = new Vector3(_random.RandfRange(-0.09f, 0.09f), 0, _random.RandfRange(-0.12f, 0.12f));
        var neck = root + new Vector3(_random.RandfRange(0.15f, 0.34f), _random.RandfRange(0.51f, 0.83f), -0.08f);
        var tip = neck + new Vector3(0.14f, 0.12f, -0.04f);
        _mesh.Tube(root, neck, 0.005f, ReedGreen, 3, new Vector2(0, StemFlex));
        _mesh.Tube(neck, tip, 0.003f, Bleached, 3, new Vector2(StemFlex, 1));
        for (int i = 0; i < 6; i++)
        {
            var t = i / 6.0f;
            var middle = neck.Lerp(tip, t);
            var flex = Mathf.Lerp(StemFlex, 1f, t);
            var awn = new Vector3(0.036f, 0.068f, i % 2 != 0 ? -0.023f : 0.023f);
            _mesh.Triangle(middle, middle + new Vector3(0.012f, 0.013f, 0), middle + awn, Bleached, new Vector3(flex, flex, 1));
        }
    }

    private void Thrift()
    {
        var root = new Vector3(_random.RandfRange(-0.11f, 0.11f), 0, _random.RandfRange(-0.11f, 0.11f));
        var bloom = root + new Vector3(0.048f, _random.RandfRange(0.21f, 0.38f), -0.01f);
        _mesh.Tube(root, bloom, 0.004f, ReedGreen, 3, new Vector2(0, StemFlex));
        const int petals = 9;
        var bottom = new LeafVertex(bloom, Vector3.Down, new Color(0.39f, 0.28f, 0.23f), StemFlex);
        var top = new LeafVertex(bloom + Vector3.Up * 0.051f, Vector3.Up, new Color(0.77f, 0.54f, 0.57f), 1);
        for (int i = 0; i < petals; i++)
        {
            var a = FlowerRim(bloom, i, petals, false);
            var b = FlowerRim(bloom, (i + 1) % petals, petals, false);
            var c = FlowerRim(bloom, i, petals, true);
            var d = FlowerRim(bloom, (i + 1) % petals, petals, true);
            _mesh.Triangle(bottom, a, b);
            _mesh.Triangle(a, c, b);
            _mesh.Triangle(c, d, b);
            _mesh.Triangle(top, d, c);
        }
    }

    private static LeafVertex FlowerRim(Vector3 basePoint, int i, int count, bool upper)
    {
        var heading = Vector2.FromAngle((i + (upper ? 0.35f : 0)) * Mathf.Tau / count);
        var side = new Vector3(heading.X, 0, heading.Y);
        var pos = basePoint + side * (upper ? 0.029f : 0.034f) + Vector3.Up * (upper ? 0.039f : 0.016f);
        var normal = (side + Vector3.Up * (upper ? 0.67f : -0.30f)).Normalized();
        var tint = upper ? new Color(0.76f, 0.49f, 0.55f) : new Color(0.60f, 0.34f, 0.41f);
        return new LeafVertex(pos, normal, tint, upper ? 0.94f : 0.81f);
    }
}
