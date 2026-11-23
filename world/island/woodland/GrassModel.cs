using Godot;

public partial class GrassModel : RefCounted
{
    public enum Habit
    {
        Fescue,
        Tussock,
        Flowering,
    }

    public static readonly Color BaseGreen = new Color(0.075f, 0.155f, 0.036f);
    public static readonly Color ReedGreen = new Color(0.24f, 0.34f, 0.096f);
    public static readonly Color Bleached = new Color(0.54f, 0.43f, 0.205f);
    private MeshBuilder _mesh = new MeshBuilder(MeshBuilder.VertexData.WindWeighted);
    private RandomNumberGenerator _random = new RandomNumberGenerator();

    public ArrayMesh Build(Habit habit, int seedValue)
    {
        _random.Seed = (ulong)seedValue;
        var blades = habit == Habit.Tussock ? 19 : 13;
        var height = habit == Habit.Tussock ? 0.61f : 0.31f;
        for (int i = 0; i < blades; i++)
        {
            var heading = _random.Randf() * Mathf.Tau;
            var direction = new Vector3(Mathf.Cos(heading), 0, Mathf.Sin(heading));
            Blade(direction, height);
        }
        if (habit == Habit.Tussock)
        {
            for (int i = 0; i < 4; i++)
            {
                SeedHead();
            }
        }
        if (habit == Habit.Flowering)
        {
            for (int i = 0; i < 5; i++)
            {
                Thrift();
            }
        }
        return _mesh.Commit();
    }

    private void Blade(Vector3 direction, float height)
    {
        var length = height * _random.RandfRange(0.64f, 1.3f);
        var foot = direction * _random.RandfRange(0.015f, 0.12f);
        var wind = new Vector3(0.5f, 0, -0.14f);
        var knee = foot + (direction * 0.18f + wind * 0.28f + Vector3.Up * 0.75f) * length;
        var tip = foot + (direction * 0.69f + wind + Vector3.Up * _random.RandfRange(0.66f, 1.1f)) * length;
        var flank = direction.Cross(Vector3.Up) * _random.RandfRange(0.011f, 0.02f);
        var tipTint = ReedGreen.Lerp(Bleached, _random.Randf() * 0.49f);
        var keel = knee + direction * 0.014f;
        _mesh.Triangle(foot - flank, keel, knee - flank * 0.7f, BaseGreen, new Vector3(0, 0.44f, 0.44f));
        _mesh.Triangle(foot - flank, foot + flank, keel, BaseGreen, new Vector3(0, 0, 0.44f));
        _mesh.Triangle(foot + flank, knee + flank * 0.7f, keel, ReedGreen, new Vector3(0, 0.44f, 0.44f));
        _mesh.Triangle(knee - flank * 0.7f, keel, tip, tipTint, new Vector3(0.44f, 0.44f, 1.0f));
        _mesh.Triangle(keel, knee + flank * 0.7f, tip, tipTint.Lightened(0.035f), new Vector3(0.44f, 0.44f, 1.0f));
    }

    private void SeedHead()
    {
        var root = new Vector3(_random.RandfRange(-0.09f, 0.09f), 0, _random.RandfRange(-0.12f, 0.12f));
        var neck = root + new Vector3(_random.RandfRange(0.15f, 0.34f), _random.RandfRange(0.51f, 0.83f), -0.08f);
        var tip = neck + new Vector3(0.14f, 0.12f, -0.04f);
        _mesh.Tube(root, neck, 0.005f, ReedGreen, 3, new Vector2(0, 0.72f));
        for (int i = 0; i < 6; i++)
        {
            var middle = neck.Lerp(tip, (float)i / 6.0f);
            var awn = new Vector3(0.036f, 0.068f, i % 2 != 0 ? -0.023f : 0.023f);
            _mesh.Triangle(middle, middle + new Vector3(0.012f, 0.013f, 0), middle + awn, Bleached, Vector3.One);
        }
    }

    private void Thrift()
    {
        var root = new Vector3(_random.RandfRange(-0.11f, 0.11f), 0, _random.RandfRange(-0.11f, 0.11f));
        var bloom = root + new Vector3(0.048f, _random.RandfRange(0.21f, 0.38f), -0.01f);
        var petalColor = new Color(0.73f, 0.51f, 0.5f);
        _mesh.Tube(root, bloom, 0.004f, ReedGreen, 3, new Vector2(0, 0.7f));
        for (int i = 0; i < 6; i++)
        {
            var angle = i * Mathf.Tau / 6.0f;
            var tip = new Vector3(Mathf.Cos(angle), 0.22f, Mathf.Sin(angle)) * 0.049f;
            var side = tip.Cross(Vector3.Up) * 0.4f;
            _mesh.Triangle(bloom + Vector3.Up * 0.027f, bloom + tip - side, bloom + tip + side, petalColor, Vector3.One);
        }
    }
}
