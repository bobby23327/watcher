using Godot;
using System;

[Tool]
public partial class Woodland : Node3D
{
    public enum Weather
    {
        BlueHour,
        Squall,
        DeadCalm,
    }

    public const float DuskWind = 0.29f;
    public static readonly ConcavePolygonShape3D RockCap = GD.Load<ConcavePolygonShape3D>("res://world/island/meshes/planting_caps.res");
    [Export]
    public ConcavePolygonShape3D Terrain { get; set; } = RockCap;
    [Export]
    public int BotanicalSeed { get; set; } = 81577;
    [Export(PropertyHint.Range, "0.65,1.50,0.05")]
    public float MeadowExtent { get; set; } = 1.07f;
    [Export(PropertyHint.Range, "0.5,14.0,0.25,suffix:/m²")]
    public float TuftsPerSquareMetre { get; set; } = 6.25f;
    [Export(PropertyHint.Range, "0.0,0.55,0.01,suffix:m")]
    public float StormGrassTravel { get; set; } = 0.25f;
    [Export(PropertyHint.Range, "0.0,0.25,0.01,suffix:m")]
    public float StormNeedleTravel { get; set; } = 0.087f;
    [ExportToolButton("Replant woodland")]
    public Callable ReplantAction => Callable.From(Replant);
    private Weather _weather = Weather.BlueHour;

    public override void _Ready()
    {
        Replant();
    }

    public void Replant()
    {
        if (!(Terrain != null && TuftsPerSquareMetre > 0 && MeadowExtent > 0))
            throw new InvalidOperationException("Woodland requires a rock surface, positive planting density and positive meadow extent.");
        var rock = new RockSurface(Terrain);
        var field = new MeadowField(BotanicalSeed, MeadowExtent);
        var growth = new MeadowScatter();
        growth.Build(rock, field, TuftsPerSquareMetre, BotanicalSeed);
        GetNode<MeshInstance3D>("MeadowTurf").Mesh = growth.Turf.Mesh();
        foreach (int species in Enum.GetValues<MeadowScatter.Species>())
        {
            var grasses = (MultiMeshInstance3D)GetNode<Node3D>("Grasses").GetChild(species);
            grasses.Multimesh = growth.Batch((MeadowScatter.Species)species);
        }
        PlantPines(rock, field);
        SetWeather((int)_weather);
    }

    private void PlantPines(RockSurface rock, MeadowField field)
    {
        var stand = new PineStand();
        var roots = new RootMesh();
        foreach (Marker3D marker in GetNode<Node3D>("PineSites").GetChildren())
        {
            var anchor = new Vector2(marker.Position.X, marker.Position.Z);
            var seat = stand.FindSeat(anchor, rock, field);
            var pine = marker.GetNode<Node3D>("Pine");
            var collider = pine.GetNode<CollisionShape3D>("TrunkCollision/Trunk");
            pine.Visible = seat.IsFinite();
            collider.Disabled = !pine.Visible;
            if (!pine.Visible)
            {
                GD.PushError(string.Format("No sheltered basalt beneath pine marker {0}.", marker.Name));
                continue;
            }
            pine.Position = seat - marker.Position;
            var crown = pine.GetNode<MeshInstance3D>("Crown");
            var body = pine.GetNode<StaticBody3D>("TrunkCollision");
            body.Transform = crown.Transform;
            var scale = crown.Scale.X;
            foreach (var path in stand.RootPaths(seat, rock, BotanicalSeed + marker.GetIndex(), scale))
                roots.AddToe(path, scale);
        }
        GetNode<MeshInstance3D>("ExposedRoots").Mesh = roots.Mesh();
    }

    public void SetWeather(int state)
    {
        if (!Enum.IsDefined(typeof(Weather), state))
            throw new InvalidOperationException("Unknown coastal woodland weather.");
        _weather = (Weather)state;
        var wind = state == (int)Weather.BlueHour ? DuskWind : (state == (int)Weather.Squall ? 1 : 0);
        foreach (MultiMeshInstance3D grasses in GetNode<Node3D>("Grasses").GetChildren())
        {
            grasses.SetInstanceShaderParameter("wind_travel", wind * StormGrassTravel);
        }
        foreach (var marker in GetNode<Node3D>("PineSites").GetChildren())
        {
            var crown = marker.GetNode<MeshInstance3D>("Pine/Crown");
            crown.SetInstanceShaderParameter("wind_travel", wind * StormNeedleTravel);
        }
    }
}
