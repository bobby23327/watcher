using Godot;

public partial class TowerCourt : RefCounted
{
    public const float DeckLevel = 21.988f;
    public const float FoundationRadius = 3.52f;
    public const float ApronRadius = 5.23f;
    public static readonly Color PavingTint = new Color(0.183f, 0.19f, 0.183f);
    public MeshBuilder Paving = new MeshBuilder();
    public MeshBuilder Collision = new MeshBuilder();

    public void Build()
    {
        AddMortarBed();
        Ring(FoundationRadius, 4.21f, 36, 0.0f);
        Ring(4.22f, 4.94f, 39, 0.42f);
        Ring(4.95f, ApronRadius, 48, 0.15f);
    }

    private void AddMortarBed()
    {
        const int joints = 144;
        var recess = Vector3.Down * 0.032f;
        var mortar = PavingTint.Darkened(0.52f);
        for (int i = 0; i < joints; i++)
        {
            const float stagger = 0.37f;
            float start = Mathf.Tau * (i + stagger) / joints;
            float end = Mathf.Tau * ((i + 1) % joints + stagger) / joints;
            var a = Radial(FoundationRadius, start) + recess;
            var b = Radial(FoundationRadius, end) + recess;
            var c = Radial(ApronRadius, end) + recess;
            var d = Radial(ApronRadius, start) + recess;
            Paving.Quad(a, b, c, d, mortar);
            Collision.Quad(a, b, c, d, Colors.White);
        }
    }

    public void Ring(float inner, float outer, int count, float phase)
    {
        var gap = 0.0026f;
        for (int i = 0; i < count; i++)
        {
            var start = Mathf.Tau * (i + phase) / count;
            var end = Mathf.Tau * (i + 1 + phase) / count;
            var a = Radial(inner, start + gap);
            var b = Radial(outer, start + gap);
            var c = Radial(outer, end - gap);
            var d = Radial(inner, end - gap);
            var tint = PavingTint * (0.89f + 0.16f * Mathf.Sin(i * 16.1f));
            Paving.Quad(a, d, c, b, tint);
            var points = new Vector3[] { a, b, c, d };
            for (int j = 0; j < points.Length; j++)
            {
                var k = (j + 1) % points.Length;
                var lower = Vector3.Down * 0.38f;
                Paving.Quad(points[j] + lower, points[j], points[k], points[k] + lower, tint.Darkened(0.27f));
            }
            Collision.Quad(Radial(inner, start), Radial(inner, end), Radial(outer, end), Radial(outer, start), Colors.White);
        }
    }

    public Vector3 Radial(float radius, float azimuth)
    {
        return new Vector3(Mathf.Cos(azimuth) * radius, DeckLevel, Mathf.Sin(azimuth) * radius);
    }
}
