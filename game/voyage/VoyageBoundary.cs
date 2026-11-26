using Godot;
using System;

internal sealed partial class VoyageBoundary : Node3D
{
    internal const float RevealMeters = 100f;
    private const float SegmentHalfWidth = 120f;
    private const float SegmentHeight = 48f;
    private const float WallThickness = 4f;
    private const float PhysicsHalfHeight = 8192f;
    private const float MinEntityClearance = 0.01f;
    private const float ContactRippleSeconds = 0.9f;
    private const float ContactPulseCooldown = 0.42f;
    private const string ShaderPath = "res://game/voyage/voyage_boundary.gdshader";
    private readonly BoundarySide[] _sides = new BoundarySide[4];
    private Rect2 _bounds;

    private sealed record BoundarySide(Vector2 Center, Vector2 Normal, float HalfLength,
        MeshInstance3D Visual, ShaderMaterial Material)
    {
        internal ulong ContactTime { get; set; }
        internal float ContactAlong { get; set; }
        internal float ContactHeight { get; set; }

        internal Vector2 Tangent => new(Normal.Y, -Normal.X);
    }

    internal void Configure(Rect2 bounds)
    {
        if (!bounds.Position.IsFinite() || !bounds.Size.IsFinite() || bounds.Size.X <= 0f || bounds.Size.Y <= 0f)
            throw new ArgumentOutOfRangeException(nameof(bounds));
        _bounds = bounds;
        Shader shader = GD.Load<Shader>(ShaderPath) ?? throw new InvalidOperationException("Voyage boundary shader is missing.");
        var center = bounds.GetCenter();
        _sides[0] = AddSide(new(bounds.Position.X, center.Y), Vector2.Right, bounds.Size.Y, shader);
        _sides[1] = AddSide(new(bounds.End.X, center.Y), Vector2.Left, bounds.Size.Y, shader);
        _sides[2] = AddSide(new(center.X, bounds.Position.Y), Vector2.Down, bounds.Size.X, shader);
        _sides[3] = AddSide(new(center.X, bounds.End.Y), Vector2.Up, bounds.Size.X, shader);
    }

    private BoundarySide AddSide(Vector2 center, Vector2 normal, float length, Shader shader)
    {
        var side = new Node3D { Position = Xz(center), Rotation = new(0f, Mathf.Atan2(normal.X, normal.Y), 0f) };
        AddChild(side);
        AddCollision(side, length);
        var material = new ShaderMaterial { Shader = shader };
        var visual = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new(SegmentHalfWidth * 2f, SegmentHeight) },
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            GIMode = GeometryInstance3D.GIModeEnum.Disabled,
            Visible = false,
        };
        side.AddChild(visual);
        return new(center, normal, length * 0.5f, visual, material);
    }

    private static void AddCollision(Node3D side, float length)
    {
        var wall = new StaticBody3D { CollisionLayer = 1, CollisionMask = 0, Position = new(0, 0, -WallThickness * 0.5f) };
        wall.AddChild(new CollisionShape3D
        {
            Shape = new BoxShape3D { Size = new(length + 2f * WallThickness, PhysicsHalfHeight * 2f, WallThickness) },
        });
        side.AddChild(wall);
    }

    internal void SetOrigin(Vector2 origin)
    {
        Position = -Xz(origin);
        ResetPhysicsInterpolation();
    }

    internal void Present(Vector2 observer, float eyeY)
    {
        foreach (var side in _sides)
        {
            Vector2 difference = observer - side.Center;
            float distance = difference.Dot(side.Normal);
            side.Visual.Visible = distance <= RevealMeters;
            if (!side.Visual.Visible) continue;
            float along = difference.Dot(side.Tangent);
            float endpoint = side.HalfLength - SegmentHalfWidth;
            float alongSegment = Mathf.Clamp(along, -endpoint, endpoint);
            side.Visual.Position = new(alongSegment, eyeY, MinEntityClearance);
            side.Material.SetShaderParameter("reveal", 1f - Mathf.SmoothStep(0f, RevealMeters, distance));
            side.Material.SetShaderParameter("observer_offset", (along - alongSegment) / SegmentHalfWidth);
            side.Material.SetShaderParameter("terminal_ends", new Vector2(alongSegment <= -endpoint ? 1f : 0f,
                alongSegment >= endpoint ? 1f : 0f));
            PresentContact(side, alongSegment, eyeY);
        }
    }

    internal void RecordContact(Vector2 point, float height, float reach, Vector2 toward)
    {
        ulong now = Time.GetTicksMsec();
        foreach (var side in _sides)
        {
            Vector2 offset = point - side.Center;
            if (offset.Dot(side.Normal) > reach || toward.Dot(side.Normal) >= 0f) continue;
            if (side.ContactTime != 0 && SecondsSince(now, side.ContactTime) < ContactPulseCooldown) continue;
            side.ContactAlong = offset.Dot(side.Tangent);
            side.ContactHeight = height;
            side.ContactTime = now;
        }
    }

    private static void PresentContact(BoundarySide side, float segmentCenter, float eyeY)
    {
        float age = side.ContactTime == 0 ? 1f : SecondsSince(Time.GetTicksMsec(), side.ContactTime) / ContactRippleSeconds;
        side.Material.SetShaderParameter("contact_age", Mathf.Clamp(age, 0f, 1f));
        if (age >= 1f) return;
        side.Material.SetShaderParameter("contact_point", new Vector2((side.ContactAlong - segmentCenter) / SegmentHalfWidth,
            (eyeY - side.ContactHeight) / (SegmentHeight * 0.5f)));
    }

    private static float SecondsSince(ulong now, ulong then) => (now - then) * 0.001f;

    internal Vector2 Constrain(Vector2 point, float clearance)
    {
        var margin = Vector2.One * Mathf.Max(clearance, MinEntityClearance);
        return point.Clamp(_bounds.Position + margin, _bounds.End - margin);
    }

    private static Vector3 Xz(Vector2 point) => new(point.X, 0, point.Y);
}
