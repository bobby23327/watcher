#if TOOLS
using Godot;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;

internal static class ObstacleBakeReview
{
    private const string ReviewPath = "res://.godot/north-reach-obstacles";

    internal static void Write(ObstacleBakeNavigation navigation, ObstacleBakeResult[] trials,
        ObstacleBakeResult selected, string revision)
    {
        string directory = ProjectSettings.GlobalizePath(ReviewPath);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "layout.md"), Report(navigation, trials, selected, revision));
        if (selected == null) return;
        File.WriteAllText(Path.Combine(directory, "chart.svg"), Preview(navigation, selected, false));
        File.WriteAllText(Path.Combine(directory, "approaches.svg"), Preview(navigation, selected, true));
    }

    private static string Report(ObstacleBakeNavigation navigation, ObstacleBakeResult[] trials,
        ObstacleBakeResult selected, string revision)
    {
        var text = new StringBuilder("# North Reach obstacle layout\n\n");
        text.AppendLine($"{trials.Count(trial => trial.Passed)} of {trials.Length} fixed seeds passed. Both passes reproduced placements, micro seeds and rejections.");
        if (selected != null)
        {
            text.AppendLine($"Published seed **{selected.Seed}**. Revision **{revision}**.");
            AppendRoutes(text, navigation, selected);
            AppendSites(text, selected, navigation.Chart.Bounds);
        }
        text.AppendLine("\n## Seed trials\n");
        text.AppendLine("| Seed | Placements | Verdict | Rejected site candidates |");
        text.AppendLine("| ---: | ---: | --- | --- |");
        foreach (var trial in trials)
        {
            var rejected = trial.Rejections.Select(reason => $"{reason.Key} {reason.Value}");
            text.AppendLine($"| {trial.Seed} | {trial.Sites.Length} | {trial.Failure ?? "Passed"} | {string.Join(", ", rejected)} |");
        }
        return text.ToString();
    }

    private static void AppendRoutes(StringBuilder text, ObstacleBakeNavigation navigation, ObstacleBakeResult result)
    {
        text.AppendLine("\n## Protected navigation\n");
        text.AppendLine("Both published routes retain their 24 m swept width and 1.2 m required depth at low tide. "
            + "Existing berth approaches, buoy movement and mooring approaches retain their clearance.");
        text.AppendLine();
        text.AppendLine("| Route | Minimum depth at low tide | Landmark | Nearest outline | Lookout range | Outbound bearing |");
        text.AppendLine("| --- | ---: | --- | ---: | ---: | ---: |");
        foreach (var route in navigation.Routes)
        {
            var site = Landmark(result, route);
            if (site == null)
            {
                text.AppendLine($"| {route.Id} | {M(route.MinimumDepth(navigation.Water))} | — | — | — | — |");
                continue;
            }
            var observation = navigation.Observe(site, route).Value;
            text.AppendLine($"| {route.Id} | {M(route.MinimumDepth(navigation.Water))} | {site.Obstacle.Id} | "
                + $"{M(ObstacleBakeNavigation.DistanceToTrack(site, route))} | {M(observation.Range)} | {N(observation.Bearing)}° |");
        }
    }

    private static void AppendSites(StringBuilder text, ObstacleBakeResult result, Rect2 chartBounds)
    {
        text.AppendLine("\n## Placements\n");
        text.AppendLine("The macro cells measure 2,048 m. The reef sampling cells measure 512 m. Chart X points east and Z points south.");
        text.AppendLine();
        text.AppendLine("| Site | Center XZ | Cell | Footprint protection | Effect exclusion radius | Micro seed |");
        text.AppendLine("| --- | --- | --- | ---: | ---: | ---: |");
        var macro = new ObstacleBakeGrid(chartBounds, ObstacleBakeTrial.MacroCellMeters);
        var meso = new ObstacleBakeGrid(chartBounds, ObstacleBakeTrial.ReefCellMeters);
        foreach (var site in result.Sites)
        {
            var obstacle = site.Obstacle;
            var cell = (obstacle.IsMegastructure ? macro : meso).Cell(obstacle.Center);
            text.AppendLine($"| {obstacle.Id} | ({N(obstacle.Center.X)}, {N(obstacle.Center.Y)}) | ({cell.X}, {cell.Y}) | "
                + $"{M(site.Protection)} | {M(site.Influence)} | {obstacle.Seed} |");
        }
    }

    private static ObstacleBakeSite Landmark(ObstacleBakeResult result, BuoyRoute route) =>
        result.Sites.SingleOrDefault(site => ObstacleBakeTrial.LandmarkRoute(site.Obstacle.Kind, site.Obstacle.Variant) == route.Id);

    private static string Preview(ObstacleBakeNavigation navigation, ObstacleBakeResult result, bool approaches)
    {
        var chart = navigation.Chart;
        Rect2 view = approaches ? ApproachBounds(navigation, result) : chart.Bounds;
        float scale = view.Size.X / 1024f;
        var text = new StringBuilder();
        text.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"{Pair(view.Position)} {Pair(view.Size)}\" "
            + $"font-family=\"sans-serif\" font-size=\"{F(13f * scale)}\">");
        Polygon(text, ObstacleBakeGeometry.Outline(view), "#1c3447");
        if (!approaches)
            foreach (var cell in new ObstacleBakeGrid(view, ObstacleBakeTrial.MacroCellMeters).Cells())
                Polygon(text, ObstacleBakeGeometry.Outline(cell), "none", "#49788b", scale);
        foreach (var shore in chart.Shorelines) Polygon(text, shore, "#92aa91", "#cae3b5", scale);
        foreach (var route in navigation.Routes) AppendRoute(text, navigation, result, route, scale);
        foreach (var item in navigation.Buoys) Circle(text, item.Mark.Anchor, item.Radius + scale, "#f9d576", 0.85f);
        foreach (var site in result.Sites.Where(site => site.Envelope.Intersects(view))) AppendSite(text, site, scale);
        foreach (var coast in chart.Coasts)
            Label(text, coast.Center + new Vector2(12f, -16f) * scale, VoyageBeacon.ForCoast(coast).Callsign);
        Label(text, view.Position + new Vector2(14f, 24f) * scale, "N ↑   X east · Z south");
        text.AppendLine("</svg>");
        return text.ToString();
    }

    private static Rect2 ApproachBounds(ObstacleBakeNavigation navigation, ObstacleBakeResult result)
    {
        var points = navigation.Chart.Shorelines.SelectMany(shore => shore)
            .Concat(navigation.Routes.SelectMany(route => route.Track))
            .Concat(result.Sites.Where(site => ObstacleBakeTrial.LandmarkRoute(site.Obstacle.Kind, site.Obstacle.Variant) != null)
                .SelectMany(site => site.Outline));
        return BuoyBakeWater.Enclose(points.ToArray()).Grow(200f);
    }

    private static void AppendRoute(StringBuilder text, ObstacleBakeNavigation navigation, ObstacleBakeResult result,
        BuoyRoute route, float scale)
    {
        string color = "#" + route.Signal.Rgb;
        Line(text, route.Track, color, BuoyBakeWater.ChannelHalfWidth * 2f, 0.6f);
        Line(text, route.Track, "#eee6c1", scale, 0.7f);
        foreach (var port in new[] { route.From, route.To }) Line(text, [port.Gate, port.Berth], color, scale, 1f);
        var landmark = Landmark(result, route);
        if (landmark == null) return;
        var observation = navigation.Observe(landmark, route).Value;
        Line(text, [observation.Station, landmark.Obstacle.Center], color, 1.2f * scale, 1f, 5f * scale);
    }

    private static void AppendSite(StringBuilder text, ObstacleBakeSite site, float scale)
    {
        var obstacle = site.Obstacle;
        string color = obstacle.IsMegastructure ? "#e9aa63" : "#76cbb5";
        if (site.Protection > 0f) Polygon(text, site.Outline, "none", color, site.Protection * 2f, 0.14f);
        if (site.Influence > 0f) Circle(text, obstacle.Center, site.Influence, "#eb766c", 0.38f);
        Polygon(text, site.Outline, color, "#fff1db", scale, 0.85f);
        Label(text, obstacle.Center + new Vector2(8f, -9f) * scale, obstacle.Id);
    }

    private static void Polygon(StringBuilder text, Vector2[] points, string fill, string stroke = "none",
        float weight = 0f, float opacity = 1f) =>
        text.AppendLine($"<polygon points=\"{string.Join(" ", points.Select(Pair))}\" fill=\"{fill}\" "
            + $"stroke=\"{stroke}\" stroke-width=\"{F(weight)}\" opacity=\"{F(opacity)}\" stroke-linejoin=\"round\"/>");

    private static void Line(StringBuilder text, Vector2[] points, string color, float weight, float opacity, float dash = 0f) =>
        text.AppendLine($"<polyline points=\"{string.Join(" ", points.Select(Pair))}\" fill=\"none\" stroke=\"{color}\" "
            + $"stroke-width=\"{F(weight)}\" opacity=\"{F(opacity)}\" stroke-linejoin=\"round\" stroke-linecap=\"round\" "
            + $"stroke-dasharray=\"{F(dash)}\"/>");

    private static void Circle(StringBuilder text, Vector2 center, float radius, string fill, float opacity) =>
        text.AppendLine($"<circle cx=\"{F(center.X)}\" cy=\"{F(center.Y)}\" r=\"{F(radius)}\" fill=\"{fill}\" opacity=\"{F(opacity)}\"/>");

    private static void Label(StringBuilder text, Vector2 point, string label) =>
        text.AppendLine($"<text x=\"{F(point.X)}\" y=\"{F(point.Y)}\" fill=\"#f4efdf\">{SecurityElement.Escape(label)}</text>");

    private static string Pair(Vector2 value) => $"{F(value.X)} {F(value.Y)}";
    private static string F(float value) => ObstacleBakeOutput.F(value);
    private static string N(float value) => value.ToString("0.0", CultureInfo.InvariantCulture);
    private static string M(float value) => N(value) + " m";
}
#endif
