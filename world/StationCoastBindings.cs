using Godot;
using System;

[GlobalClass]
public partial class StationCoastBindings : Node
{
    [Export] public Weather WeatherSystem { get; set; }
    [Export] public ExposureField ExposureField { get; set; }
    [Export] public TowerShelter PrimaryShelter { get; set; }
    [Export] public StationIsland Island { get; set; }
    [Export] public Strandline Strandline { get; set; }
    [Export] public MeshInstance3D Shelf { get; set; }
    [Export] public OffshoreFlotsam Flotsam { get; set; }
    [Export] public Node3D OvertoppingJetty { get; set; }
    [Export] public MeshInstance3D LanternGlass { get; set; }
    [Export] public Harbour Harbour { get; set; }
    [Export] public Soundscape Soundscape { get; set; }
    [Export] public ShipsClock ClockDial { get; set; }
    [Export] public Node3D WindObstacle { get; set; }
    [Export] public Node3D[] MovingRainOccluders { get; set; } = [];
    [Export] public Node3D[] LitterSources { get; set; } = [];
    [Export] public Node3D[] SurveyRoots { get; set; } = [];
    [Export] public WindSurveyDefinition WindSurvey { get; set; }
    [Export] public StringName BellFixture { get; set; }
    [Export] public StringName EngineFixture { get; set; }
    [Export] public StringName BeaconFixture { get; set; }

    internal void Validate(WatchStation station)
    {
        Require(station, WeatherSystem);
        Require(station, ExposureField);
        Require(station, Island);
        Require(station, Strandline);
        Require(station, Shelf);
        Require(station, Flotsam);
        Require(station, Harbour);
        Require(station, OvertoppingJetty);
        Require(station, Soundscape);
        if (WindObstacle != null) Require(station, WindObstacle);
        foreach (var roof in MovingRainOccluders) Require(station, roof);
        foreach (var source in LitterSources) Require(station, source);
        foreach (var root in SurveyRoots) Require(station, root);
        ArgumentNullException.ThrowIfNull(WindSurvey);
        WindSurvey.Validate();
    }

    internal void ValidateSummit(WatchStation station)
    {
        Require(station, PrimaryShelter);
        Require(station, LanternGlass);
        foreach (var roof in MovingRainOccluders) Require(station, roof);
    }

    internal void ValidateClock(WatchStation station) => Require(station, ClockDial);

    private static void Require(WatchStation station, Node node,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(node))] string field = "")
    {
        if (node == null || node == station || !ScopedSceneNodes.Contains(station, node))
            throw new InvalidOperationException($"{station.Name}: {field} must refer to a node in this station.");
    }

    internal void BindSea(WatchStation station, Ocean sea)
    {
        var shelf = Shelf.MaterialOverride as ShaderMaterial
            ?? throw new InvalidOperationException($"{Shelf.Name} requires a shelf shader material.");
        sea.BindWaveBarriers(station);
        Strandline.BindOcean(sea);
        Flotsam.BindOcean(sea);
        sea.BindShelf(shelf);
        sea.AttachPoolSurface(Shelf, WindowShelf.SurveyGeometry(Shelf), WeatherSystem.Rain);
        Harbour.ConfigureOcean(station.Ocean);
        var spray = sea.GetNode<Spindrift>("Spindrift");
        station.Ocean.Wind.BindAirflowMaterial(spray.SpumeMaterial);
        sea.GetNode<Surf>("Surf").BindOvertopping(OvertoppingJetty, sea);
        station.Ocean.BindSunlight(station);
        Island.BindStoneReflections(sea.TerrainSurvey);
    }
}
