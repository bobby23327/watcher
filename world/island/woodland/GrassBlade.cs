using Godot;
using LeafVertex = MeshBuilder.ShadedVertex;

internal readonly record struct GrassBlade(Vector3 Foot, Vector3 Control, Vector3 Tip, float HalfWidth,
    Color BaseTint, Color TipTint, float TipTravel)
{
    public void Append(MeshBuilder mesh, int spans)
    {
        var across = (Tip - Foot).Cross(Vector3.Up).Normalized();
        var previous = Section(0, across);
        for (int i = 1; i < spans; i++)
        {
            var next = Section((float)i / spans, across);
            mesh.Triangle(previous.Left, previous.Right, next.Left);
            mesh.Triangle(previous.Right, next.Right, next.Left);
            previous = next;
        }
        var tip = new LeafVertex(Tip, across.Cross(Tip - Control).Normalized(), TipTint, TipTravel, new Vector2(0.5f, 1));
        mesh.Triangle(previous.Left, previous.Right, tip);
    }

    private (LeafVertex Left, LeafVertex Right) Section(float t, Vector3 across)
    {
        var lower = Foot.Lerp(Control, t);
        var upper = Control.Lerp(Tip, t);
        var centre = lower.Lerp(upper, t);
        var normal = across.Cross(upper - lower).Normalized();
        float width = HalfWidth * (1 - t * t) * (0.72f + 0.28f * Mathf.Sin(Mathf.Pi * t));
        var tint = BaseTint.Lerp(TipTint, Mathf.SmoothStep(0, 0.94f, t));
        float flex = TipTravel * t * t;
        var left = new LeafVertex(centre - across * width, (normal - across * 0.19f).Normalized(), tint, flex, new Vector2(0, t));
        var right = new LeafVertex(centre + across * width, (normal + across * 0.19f).Normalized(), tint, flex, new Vector2(1, t));
        return (left, right);
    }
}
