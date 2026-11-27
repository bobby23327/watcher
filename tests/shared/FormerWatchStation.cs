using Godot;

internal static class FormerWatchStation
{
    private const string StationScene = "res://tests/shared/former_watch/station.tscn";
    private const string MarineSurvey = "res://tests/shared/former_watch/survey.tres";
    internal const string Landing = "FormerQuay/BerthLanding";

    internal static Main Patrol()
    {
        var visit = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        var station = Install(visit);
        var quay = GD.Load<PackedScene>("res://world/voyage/legacy_watch/landing.tscn").Instantiate<Node3D>();
        quay.Name = "FormerQuay";
        station.AddChild(quay);
        visit.EnableVoyage = false;
        visit.SuspendOnFocusLoss = false;
        visit.GetNode<Marker3D>("PlayerStart").Position = station.GetNode<Marker3D>(Landing).Position;
        var settings = visit.GetNode<SettingsPanel>("SettingsPanel");
        settings.Shore = station.GetNode<Surf>("Weather/Sea/Surf");
        settings.Beacon = station.GetNode<LighthouseBeacon>("LighthouseSite/Lighthouse/Beacon");
        return visit;
    }

    internal static Survey Survey()
    {
        var visit = GD.Load<PackedScene>("res://survey/island_survey.tscn").Instantiate<Survey>();
        Install(visit);
        var views = visit.GetNode<Node3D>("SurveyModule/Viewpoints");
        foreach (var point in views.GetChildren()) point.Free();
        views.AddChild(new ObservationPoint
        {
            Name = "BridgeCrossing", Title = "西南悬索木桥", Position = Vector3.Up * 1.62f,
            Facility = "BasaltIsland/RopeBridge/MainLanding", TargetMarker = "../OuterLanding",
            FieldOfView = 69f, WalkFromEye = true,
        });
        return visit;
    }

    private static WatchStation Install(IslandVisit visit)
    {
        var discarded = visit.GetNode<WatchStation>("WatchStation");
        int index = discarded.GetIndex();
        discarded.Free();
        var station = Create();
        visit.AddChild(station);
        visit.MoveChild(station, index);
        return station;
    }

    internal static WatchStation Create()
    {
        var station = GD.Load<PackedScene>(StationScene).Instantiate<WatchStation>();
        station.GetNode<Ocean>("Weather/Sea").Survey = GD.Load<CoastSurveyDefinition>(MarineSurvey);
        return station;
    }
}
