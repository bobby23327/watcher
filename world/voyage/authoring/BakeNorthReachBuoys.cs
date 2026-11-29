#if TOOLS
using Godot;
using System;
using System.IO;
using System.Linq;

public partial class BakeNorthReachBuoys : ResourceBake
{
    private const string HomeSurvey = "res://world/weather/island_survey.tres";

    protected override void Bake()
    {
        string[] arguments = OS.GetCmdlineUserArgs();
        bool check = arguments is ["--check"];
        if (!check && arguments.Length != 0) throw new ArgumentException("Pass --check or no arguments.");
        var definition = GD.Load<VoyageChartDefinition>(VoyageChart.ManifestPath)
            ?? throw new InvalidDataException($"Cannot read {VoyageChart.ManifestPath}.");
        var chart = new VoyageChart(new VoyageChartDefinition
        {
            Bounds = definition.Bounds, Coasts = definition.Coasts, HomeId = definition.HomeId,
            DestinationId = definition.DestinationId
        });
        var survey = GD.Load<CoastSurveyDefinition>(HomeSurvey)
            ?? throw new InvalidDataException($"Cannot read {HomeSurvey}.");
        var water = new BuoyBakeWater(chart, survey);
        var plan = BuoyBakeRoutes.Read();
        var routes = plan.Trace(chart, water);
        var marks = new BuoyBakePlacement(water, routes, plan.Shared).Build();
        string revision = BuoyBakeOutput.Revision(chart, water, routes, marks);
        var layout = new VoyageBuoyLayout
        {
            Revision = revision,
            Placements = marks.Select(snapshot => snapshot.Mark).ToArray(),
            Routes = routes.Select(route => new VoyageBuoyRoute
                { Id = route.Id, DestinationId = route.To.Coast, Centerline = route.Track }).ToArray(),
        };
        layout.Validate(chart.Bounds);
        BuoyBakeOutput.WriteLayout(layout, check);
        BuoyBakeOutput.WriteReview(chart, water, routes, marks, revision);
        if (check) BuoyBakeVerification.Run(water, routes, marks, revision);
        GD.Print($"North Reach buoy layout {revision} validated. {routes.Length} spokes, {marks.Length} marks.");
        Quit();
    }
}
#endif
