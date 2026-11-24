using Godot;

public partial class BinocularReticle : Control
{
    private static readonly Color Etching = new(0.05f, 0.07f, 0.07f, 0.76f);
    private static readonly Color Rim = new(0.8f, 0.86f, 0.83f, 0.32f);

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
    }

    internal void SetRaised(float amount)
    {
        Visible = amount > 0f;
        Modulate = new Color(1f, 1f, 1f, Mathf.SmoothStep(0.12f, 1f, amount));
    }

    public override void _Draw()
    {
        float spacing = Mathf.Max(4f, Mathf.Min(Size.X, Size.Y) * 0.011f);
        for (int sign = -1; sign <= 1; sign += 2)
        {
            var step = Vector2.Right * (sign * spacing);
            Mark(step * 0.45f, step * 4.8f);
            for (int i = 1; i <= 4; i++)
            {
                float length = i % 2 == 0 ? 0.51f : 0.29f;
                Mark(step * i, step * i + Vector2.Down * spacing * length);
            }
        }
        Mark(Vector2.Down * spacing * 0.45f, Vector2.Down * spacing * 1.7f);
    }

    private void Mark(Vector2 start, Vector2 end)
    {
        var center = Size * 0.5f;
        DrawLine(center + start + Vector2.Down, center + end + Vector2.Down, Rim, 1, true);
        DrawLine(center + start, center + end, Etching, 1, true);
    }
}
