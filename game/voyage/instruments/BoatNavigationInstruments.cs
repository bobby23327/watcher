using Godot;
using System;

public partial class BoatNavigationInstruments : Node3D
{
    private const float RefreshSeconds = 0.1f;
    private const float CompassRadius = 0.044f;
    private const float CompassResponseSeconds = 0.16f;
    private static readonly Vector2 ScreenMeters = new(0.320f, 0.180f);
    private static readonly Vector2I ScreenPixels = new(384, 216);
    private static readonly Vector3 CompassCenter = new(0.168f, 0, 0.010f);
    private BoatChartDisplay _display;
    private SubViewport _viewport;
    private Node3D _compassCard;
    private float _untilRefresh;
    private bool _compassActive;

    public void Configure(Rect2 bounds, Vector2[][] shorelines, Vector2[] berths)
    {
        if (_display != null) throw new InvalidOperationException("The boat instruments are already configured.");
        _display = new BoatChartDisplay();
        _display.Configure(bounds, shorelines, berths);
        if (IsNodeReady()) Build();
    }

    public override void _Ready()
    {
        if (_display != null) Build();
    }

    public void Present(Vector2 boatGlobal, float boatYaw, bool near, float delta)
    {
        if (_viewport == null) throw new InvalidOperationException("The boat instruments are not ready.");
        if (!boatGlobal.IsFinite()) throw new ArgumentOutOfRangeException(nameof(boatGlobal));
        if (!float.IsFinite(boatYaw)) throw new ArgumentOutOfRangeException(nameof(boatYaw));
        if (!float.IsFinite(delta) || delta < 0) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!near)
        {
            _untilRefresh = 0;
            _compassActive = false;
            if (_viewport.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled)
                _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            return;
        }
        AdvanceCompass(boatYaw, delta);
        _untilRefresh -= delta;
        if (_untilRefresh > 0) return;
        _untilRefresh = RefreshSeconds;
        _display.UpdateBoat(boatGlobal, boatYaw);
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    private void AdvanceCompass(float boatYaw, float delta)
    {
        float response = _compassActive ? 1 - Mathf.Exp(-delta / CompassResponseSeconds) : 1;
        float angle = Mathf.LerpAngle(_compassCard.Rotation.Z, -boatYaw, response);
        _compassCard.Rotation = new Vector3(0, 0, angle);
        _compassActive = true;
    }

    private void Build()
    {
        _viewport = new SubViewport
        {
            Name = "ChartDisplay",
            Size = ScreenPixels,
            Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
        };
        AddChild(_viewport);
        _viewport.AddChild(_display);
        AddScreen();
        AddCompass();
    }

    private void AddScreen()
    {
        var shell = Material(new Color(0.041f, 0.047f, 0.048f), metallic: 0.35f);
        AddPart(new BoxMesh { Size = new Vector3(0.444f, 0.194f, 0.071f) },
            shell, new Vector3(0, 0, -0.038f));
        var emissive = new StandardMaterial3D
        {
            AlbedoTexture = _viewport.GetTexture(),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        };
        var chart = AddPart(new QuadMesh { Size = ScreenMeters }, emissive, new Vector3(-0.049f, 0, 0));
        chart.Name = "SeaChart";
    }

    private void AddCompass()
    {
        var ring = Material(new Color(0.41f, 0.36f, 0.24f), metallic: 0.62f);
        var dial = Material(new Color(0.065f, 0.088f, 0.084f), unshaded: true);
        AddDisk(CompassRadius + 0.002f, 0.021f, ring, CompassCenter);
        AddDisk(CompassRadius, 0.003f, dial, CompassCenter + Vector3.Back * 0.011f);
        AddPart(new BoxMesh { Size = new Vector3(0.003f, 0.006f, 0.003f) }, ring,
            CompassCenter + Vector3.Up * CompassRadius + Vector3.Back * 0.014f);
        _compassCard = new Node3D { Position = CompassCenter + Vector3.Back * 0.015f };
        AddChild(_compassCard);
        AddCardinal("N", Vector2.Up);
        AddCardinal("E", Vector2.Right);
        AddCardinal("S", Vector2.Down);
        AddCardinal("W", Vector2.Left);
        AddCompassHand(1, new Color(0.88f, 0.31f, 0.21f));
        AddCompassHand(-1, new Color(0.75f, 0.75f, 0.67f));
    }

    private void AddCardinal(string letter, Vector2 direction)
    {
        const float MarkRadius = 0.033f;
        _compassCard.AddChild(new Label3D
        {
            Text = letter,
            Position = new Vector3(direction.X, -direction.Y, 0) * MarkRadius,
            PixelSize = 0.0008f,
            FontSize = 16,
            OutlineSize = 0,
            Modulate = new Color(0.84f, 0.83f, 0.70f),
        });
    }

    private void AddCompassHand(float direction, Color color)
    {
        const float NeedleHalfLength = 0.026f;
        var mesh = new BoxMesh { Size = new Vector3(0.003f, NeedleHalfLength, 0.001f) };
        _compassCard.AddChild(new MeshInstance3D
        {
            Mesh = mesh,
            MaterialOverride = Material(color, unshaded: true),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = Vector3.Up * (direction * NeedleHalfLength * 0.5f),
        });
    }

    private void AddDisk(float radius, float height, Material material, Vector3 position)
    {
        var mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = height, RadialSegments = 24 };
        var part = AddPart(mesh, material, position);
        part.RotationDegrees = new Vector3(90, 0, 0);
    }

    private MeshInstance3D AddPart(Mesh mesh, Material material, Vector3 position)
    {
        var part = new MeshInstance3D
        {
            Mesh = mesh,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = position,
        };
        AddChild(part);
        return part;
    }

    private static StandardMaterial3D Material(Color color, float metallic = 0, bool unshaded = false) => new()
    {
        AlbedoColor = color,
        Roughness = 0.52f,
        Metallic = metallic,
        ShadingMode = unshaded ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel,
    };
}
