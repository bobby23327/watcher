using Godot;

public partial class WindDirectionDial : Control
{
    [Signal]
    public delegate void BearingSelectedEventHandler(float degrees);

    private static readonly Color Brass = new(1.0f, 0.80f, 0.48f);
    private static readonly Color Graduation = new(0.56f, 0.66f, 0.65f);
    private static readonly string[] Cardinals = { "北", "东", "南", "西" };
    private const float HubRadius = 4;
    private const int LabelSize = 13;
    private float _bearing;
    private bool _dragging;
    private Vector2 Center => Size / 2;
    private float Radius => Mathf.Min(Size.X, Size.Y) / 2 - 1;

    public void SetBearing(float degrees)
    {
        if (_bearing == degrees) return;
        _bearing = degrees;
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left } click)
        {
            _dragging = click.Pressed && click.Position.DistanceTo(Center) <= Radius;
            if (_dragging) SelectBearing(click.Position);
            AcceptEvent();
        }
        else if (@event is InputEventMouseMotion motion && _dragging && motion.ButtonMask.HasFlag(MouseButtonMask.Left))
        {
            SelectBearing(motion.Position);
            AcceptEvent();
        }
    }

    private void SelectBearing(Vector2 position)
    {
        var offset = position - Center;
        if (offset.LengthSquared() <= HubRadius * HubRadius) return;
        float degrees = Mathf.RadToDeg(Mathf.Atan2(offset.X, -offset.Y));
        float bearing = Mathf.PosMod(Mathf.RoundToInt(degrees), 360);
        if (bearing != _bearing) EmitSignal(SignalName.BearingSelected, bearing);
    }

    public override void _Draw()
    {
        float rim = Radius - LabelSize - 3;
        DrawCircle(Center, Radius, new Color(0.06f, 0.10f, 0.11f), true, -1, true);
        DrawArc(Center, rim, 0, Mathf.Tau, 96, Graduation, 1, true);
        for (int degrees = 0; degrees < 360; degrees += 15)
        {
            var radial = Vector2.Up.Rotated(Mathf.DegToRad(degrees));
            float tick = degrees % 45 == 0 ? 5 : 2;
            DrawLine(Center + radial * (rim - tick), Center + radial * rim, Graduation, 1, true);
        }
        DrawCardinals(rim);
        var needle = Vector2.Up.Rotated(Mathf.DegToRad(_bearing));
        var side = needle.Orthogonal() * HubRadius;
        DrawColoredPolygon(new[] { Center + needle * (rim - 2), Center + side, Center - side }, Brass);
        DrawCircle(Center, HubRadius, Brass, true, -1, true);
    }

    private void DrawCardinals(float rim)
    {
        var font = GetThemeDefaultFont();
        for (int i = 0; i < Cardinals.Length; i++)
        {
            var position = Center + Vector2.Up.Rotated(i * Mathf.Pi / 2) * ((rim + Radius) / 2);
            float width = font.GetStringSize(Cardinals[i], fontSize: LabelSize).X;
            position += new Vector2(-width / 2, (font.GetAscent(LabelSize) - font.GetDescent(LabelSize)) / 2);
            DrawString(font, position, Cardinals[i], fontSize: LabelSize, modulate: i == 0 ? Brass : Colors.WhiteSmoke);
        }
    }
}
