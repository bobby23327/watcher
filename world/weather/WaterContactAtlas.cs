using Godot;
using System;
using System.Collections.Generic;

internal sealed class WaterContactAtlas
{
    internal const int TileSide = 64;
    private const int TilePadding = 2;
    private readonly List<MeshInstance3D> _proxies = [];
    private readonly ShaderMaterial _height;
    private readonly Camera3D _down, _up;
    private Image _domains;
    private int _drawn;
    internal int Columns { get; private set; }
    internal SubViewport Upper { get; }
    internal SubViewport Lower { get; }
    internal ImageTexture BodyDomains { get; private set; }

    internal WaterContactAtlas(Node owner)
    {
        var shader = GD.Load<Shader>("res://world/weather/water_contact_height.gdshader")
            ?? throw new InvalidOperationException("The water contact height shader is missing.");
        _height = new ShaderMaterial { Shader = shader };
        // The two cameras see only these private mesh instances. Live render layers and materials stay with the game.
        var world = new World3D { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black, TonemapMode = Godot.Environment.ToneMapper.Linear } };
        (Upper, _down) = MakeView(owner, world, "UpperContact", 1);
        (Lower, _up) = MakeView(owner, world, "LowerContact", -1);
    }

    private static (SubViewport, Camera3D) MakeView(Node owner, World3D world, string name, int sign)
    {
        var view = new SubViewport { Name = name, World3D = world, UseHdr2D = true, TransparentBg = true,
            GuiDisableInput = true, PositionalShadowAtlasSize = 0, UseDebanding = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        var camera = new Camera3D { Position = Vector3.Up * (2f * sign),
            Rotation = Vector3.Right * (-Mathf.Pi * 0.5f * sign), PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        camera.SetOrthogonal(1f, 0.1f, 4f);
        view.AddChild(camera);
        owner.AddChild(view);
        return (view, camera);
    }

    internal void Draw(List<WaterContactCapture.ContactBody> bodies)
    {
        for (int i = bodies.Count; i < _drawn; i++) _proxies[i].Mesh = null;
        _drawn = bodies.Count;
        if (_drawn == 0)
        {
            Upper.RenderTargetUpdateMode = Lower.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            return;
        }
        int columns = Mathf.CeilToInt(Mathf.Sqrt(_drawn));
        if (columns != Columns) Resize(columns);
        while (_proxies.Count < _drawn)
        {
            var proxy = new MeshInstance3D { MaterialOverride = _height, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
            Upper.AddChild(proxy);
            _proxies.Add(proxy);
        }
        for (int i = 0; i < _drawn; i++) Place(bodies[i], i);
        BodyDomains.Update(_domains);
        Upper.RenderTargetUpdateMode = Lower.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    private void Resize(int columns)
    {
        Columns = columns;
        Upper.Size = Lower.Size = Vector2I.One * (TileSide * columns);
        _down.Size = _up.Size = columns;
        _domains = Image.CreateEmpty(columns, columns, false, Image.Format.Rgbaf);
        BodyDomains = ImageTexture.CreateFromImage(_domains);
    }

    private void Place(WaterContactCapture.ContactBody body, int index)
    {
        var center = body.Bounds.GetCenter();
        var size = body.Bounds.Size;
        float width = Mathf.Max(size.X, Mathf.Max(size.Y, size.Z)) * TileSide / (TileSide - 2 * TilePadding);
        int column = index % Columns, row = index / Columns;
        _domains.SetPixel(column, row, new Color(center.X, center.Y, center.Z, width));
        var tile = new Vector3(column + 0.5f - Columns * 0.5f, 0f, row + 0.5f - Columns * 0.5f);
        var proxy = _proxies[index];
        proxy.Mesh = body.Mesh;
        proxy.Transform = new Transform3D(body.Pose.Basis.Scaled(Vector3.One / width), tile + (body.Pose.Origin - center) / width);
    }
}
