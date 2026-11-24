using Godot;
using System;
using SeaState = WatchStation.SeaState;

[Tool]
public partial class Woodland : Node3D, IWindReceiver
{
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
    private HorizontalWind _wind = HorizontalWind.SeaBreeze;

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
        foreach (var tuft in Enum.GetValues<MeadowScatter.Tuft>())
        {
            var grasses = GetNode<MultiMeshInstance3D>($"Grasses/{tuft}");
            grasses.Multimesh = growth.Batch(tuft);
        }
        PlantPines(rock, field);
        SetWind(_wind);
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

    public void SetWeather(SeaState state) => SetWind(state.DefaultWind());

    public void SetWind(HorizontalWind wind)
    {
        _wind = wind;
        foreach (MultiMeshInstance3D grasses in GetNode<Node3D>("Grasses").GetChildren())
        {
            wind.Bend(grasses, StormGrassTravel);
        }
        foreach (var marker in GetNode<Node3D>("PineSites").GetChildren())
        {
            var crown = marker.GetNode<MeshInstance3D>("Pine/Crown");
            wind.Bend(crown, StormNeedleTravel);
        }
    }
}
