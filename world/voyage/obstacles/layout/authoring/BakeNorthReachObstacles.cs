#if TOOLS
using Godot;
using System;
using System.IO;
using System.Linq;

public partial class BakeNorthReachObstacles : ResourceBake
{
    private const string HomeSurvey = "res://world/weather/island_survey.tres";
    private const int FirstSeed = 1;
    private const int SeedCount = 64;

    protected override void Bake()
    {
        string[] arguments = OS.GetCmdlineUserArgs();
        bool check = arguments is ["--check"];
        if (!check && arguments.Length != 0) throw new ArgumentException("Pass --check or no arguments.");
        var navigation = ReadNavigation();
        var trials = RunSeeds(navigation);
        ObstacleBakeVerification.CompareTrials(trials, RunSeeds(navigation));
        ObstacleBakeVerification.CheckClearanceCases();
        var selected = trials.FirstOrDefault(result => result.Passed);
        string revision = selected == null ? "" : ObstacleBakeOutput.Revision(navigation.Chart.Bounds, selected);
        ObstacleBakeReview.Write(navigation, trials, selected, revision);
        if (selected == null) throw new InvalidDataException("No North Reach obstacle seed passed. See the seed report.");
        var obstacles = selected.Sites.Select(site => site.Obstacle).ToArray();
        ObstacleBakeOutput.WriteLayout(obstacles, revision, check);
        ObstacleBakeVerification.VerifyResource(navigation.Chart.Bounds, obstacles, revision);
        GD.Print($"North Reach obstacles {revision}, seed {selected.Seed}. {trials.Count(trial => trial.Passed)}/{SeedCount} seeds passed both trials; {obstacles.Length} placements verified.");
        Quit();
    }

    private static ObstacleBakeResult[] RunSeeds(ObstacleBakeNavigation navigation) =>
        Enumerable.Range(FirstSeed, SeedCount).Select(seed => RunSeed(navigation, seed)).ToArray();

    private static ObstacleBakeResult RunSeed(ObstacleBakeNavigation navigation, int seed)
    {
        var result = new ObstacleBakeTrial(navigation).Build(seed);
        if (result.Passed) ObstacleBakeVerification.VerifyLayout(navigation, result.Sites);
        return result;
    }

    private static ObstacleBakeNavigation ReadNavigation()
    {
        var definition = GD.Load<VoyageChartDefinition>(VoyageChart.ManifestPath)
            ?? throw new InvalidDataException($"Cannot read {VoyageChart.ManifestPath}.");
        var chart = new VoyageChart(new VoyageChartDefinition
        {
            Bounds = definition.Bounds, Coasts = definition.Coasts, HomeId = definition.HomeId,
            DestinationId = definition.DestinationId,
        });
        var survey = GD.Load<CoastSurveyDefinition>(HomeSurvey)
            ?? throw new InvalidDataException($"Cannot read {HomeSurvey}.");
        var water = new BuoyBakeWater(chart, survey);
        var plan = BuoyBakeRoutes.Read();
        var routes = plan.Trace(chart, water);
        var buoys = new BuoyBakePlacement(water, routes, plan.Shared).Build();
        ObstacleBakeVerification.VerifyNavigation(definition.BuoyLayout, chart, water, routes, buoys);
        return new(chart, water, routes, buoys);
    }
}
#endif
