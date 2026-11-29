#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

internal static class BuoyBakeOutput
{
    internal const string LayoutPath = "res://world/voyage/north_reach_buoys.tres";
    internal const string ReviewPath = "res://.godot/north-reach-buoys";

    internal static string Revision(VoyageChart chart, BuoyBakeWater water, BuoyRoute[] routes, BakedBuoy[] marks)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write("north-reach-buoy-layout-v1");
        WritePoint(writer, chart.Bounds.Position);
        WritePoint(writer, chart.Bounds.Size);
        writer.Write(BuoyBakeWater.LowTide);
        writer.Write(BuoyBakeWater.ChannelHalfWidth);
        foreach (var coast in chart.Coasts.OrderBy(coast => coast.Id, StringComparer.Ordinal)) WriteCoast(writer, coast);
        water.WriteSoundings(writer);
        foreach (var route in routes)
        {
            writer.Write(route.Id);
            writer.Write(route.From.Id);
            writer.Write(route.To.Id);
            WritePoints(writer, route.Track);
        }
        foreach (var mark in marks) WriteMark(writer, mark);
        return "buoys-" + Convert.ToHexString(SHA256.HashData(bytes.ToArray()).AsSpan(0, 12)).ToLowerInvariant();
    }

    private static void WriteCoast(BinaryWriter writer, VoyageCoastDefinition coast)
    {
        writer.Write(coast.Id);
        WritePoint(writer, coast.Center);
        WritePoint(writer, coast.CoastalBounds.Position);
        WritePoint(writer, coast.CoastalBounds.Size);
        WritePoints(writer, coast.Shoreline);
        WritePoints(writer, coast.SecondaryShoreline);
        writer.Write(coast.Mooring.X);
        writer.Write(coast.Mooring.Y);
        writer.Write(coast.Mooring.Z);
        writer.Write(coast.Heading);
    }

    private static void WriteMark(BinaryWriter writer, BakedBuoy baked)
    {
        var mark = baked.Mark;
        writer.Write(mark.Id);
        writer.Write(mark.RouteId);
        writer.Write((int)mark.Kind);
        WritePoint(writer, mark.Anchor);
        writer.Write(mark.Heading);
        writer.Write(mark.DriftRadius);
        writer.Write(mark.Depth);
        writer.Write(baked.Radius);
    }

    internal static void WritePoints(BinaryWriter writer, Vector2[] points)
    {
        writer.Write(points.Length);
        foreach (var point in points) WritePoint(writer, point);
    }

    internal static void WritePoint(BinaryWriter writer, Vector2 point)
    {
        writer.Write(point.X);
        writer.Write(point.Y);
    }

    internal static void WriteLayout(VoyageBuoyLayout layout, bool check)
    {
        var text = new StringBuilder();
        text.AppendLine("[gd_resource type=\"Resource\" script_class=\"VoyageBuoyLayout\" format=3]");
        text.AppendLine();
        text.AppendLine("[ext_resource type=\"Script\" path=\"res://world/voyage/VoyageBuoyLayout.cs\" id=\"layout\"]");
        text.AppendLine("[ext_resource type=\"Script\" path=\"res://world/voyage/VoyageBuoyPlacement.cs\" id=\"placement\"]");
        text.AppendLine("[ext_resource type=\"Script\" path=\"res://world/voyage/VoyageBuoyRoute.cs\" id=\"route\"]");
        foreach (var route in layout.Routes) AppendRouteResource(text, route);
        foreach (var mark in layout.Placements) AppendPlacement(text, mark);
        text.AppendLine();
        text.AppendLine("[resource]");
        text.AppendLine("script = ExtResource(\"layout\")");
        text.AppendLine($"Revision = \"{layout.Revision}\"");
        var routes = layout.Routes.Select(route => Handle("route", route.Id));
        var marks = layout.Placements.Select(mark => Handle("mark", mark.Id));
        text.AppendLine($"Routes = Array[ExtResource(\"route\")]([{string.Join(", ", routes)}])");
        text.AppendLine($"Placements = Array[ExtResource(\"placement\")]([{string.Join(", ", marks)}])");
        string content = text.ToString().ReplaceLineEndings("\n");
        string path = ProjectSettings.GlobalizePath(LayoutPath);
        if (check)
        {
            if (File.ReadAllText(path, Encoding.UTF8).ReplaceLineEndings("\n") != content)
                throw new InvalidDataException($"Stale buoy layout at {LayoutPath}. Run the bake again.");
        }
        else File.WriteAllText(path, content);
    }

    private static string SubResourceId(string prefix, string id) => $"{prefix}_{id.Replace('-', '_')}";
    private static string Handle(string prefix, string id) => $"SubResource(\"{SubResourceId(prefix, id)}\")";

    private static void AppendRouteResource(StringBuilder text, VoyageBuoyRoute route)
    {
        text.AppendLine();
        text.AppendLine($"[sub_resource type=\"Resource\" id=\"{SubResourceId("route", route.Id)}\"]");
        text.AppendLine("script = ExtResource(\"route\")");
        text.AppendLine($"Id = \"{route.Id}\"");
        text.AppendLine($"DestinationId = {System.Text.Json.JsonSerializer.Serialize(route.DestinationId)}");
        var coordinates = route.Centerline.Select(point => $"{F(point.X)}, {F(point.Y)}");
        text.AppendLine($"Centerline = PackedVector2Array({string.Join(", ", coordinates)})");
    }

    private static void AppendPlacement(StringBuilder text, VoyageBuoyPlacement mark)
    {
        text.AppendLine();
        text.AppendLine($"[sub_resource type=\"Resource\" id=\"{SubResourceId("mark", mark.Id)}\"]");
        text.AppendLine("script = ExtResource(\"placement\")");
        text.AppendLine($"Id = \"{mark.Id}\"");
        text.AppendLine($"RouteId = \"{mark.RouteId}\"");
        text.AppendLine($"Kind = {(int)mark.Kind}");
        text.AppendLine($"Anchor = Vector2({F(mark.Anchor.X)}, {F(mark.Anchor.Y)})");
        text.AppendLine($"Heading = {F(mark.Heading)}");
        text.AppendLine($"DriftRadius = {F(mark.DriftRadius)}");
        text.AppendLine($"Depth = {F(mark.Depth)}");
        text.AppendLine($"VariantSeed = {mark.VariantSeed}");
        text.AppendLine($"Label = {System.Text.Json.JsonSerializer.Serialize(mark.Label)}");
        var color = mark.SignalColor;
        text.AppendLine($"SignalColor = Color({F(color.R)}, {F(color.G)}, {F(color.B)}, 1)");
        text.AppendLine($"FlashCount = {mark.FlashCount}");
        text.AppendLine($"FlashPeriod = {F(mark.FlashPeriod)}");
    }

    internal static void WriteReview(VoyageChart chart, BuoyBakeWater water, BuoyRoute[] routes, BakedBuoy[] marks, string revision)
    {
        string directory = ProjectSettings.GlobalizePath(ReviewPath);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "layout.md"), Report(water, routes, marks, revision));
        File.WriteAllText(Path.Combine(directory, "chart.svg"), ChartPreview(chart, routes, marks));
    }

    private static string Report(BuoyBakeWater water, BuoyRoute[] routes, BakedBuoy[] marks, string revision)
    {
        var text = new StringBuilder();
        text.AppendLine("# North Reach buoy layout");
        text.AppendLine();
        text.AppendLine($"Revision `{revision}`. Chart X east, Z south. Depths and distances in metres.");
        text.AppendLine();
        text.AppendLine("WATCH and LEGACY use surveyed bed rows. Kittiwake uses its radial depth profile. Offshore depth is 48 m.");
        text.AppendLine("Low water is −1.2 m. Shading on the chart shows the 24 m wide swept route and the 17 m mooring swing.");
        text.AppendLine();
        text.AppendLine("| Route | Start XZ | Outer gate XZ | Run | Least low-water depth | Longest gap between night references |");
        text.AppendLine("| --- | --- | --- | ---: | ---: | ---: |");
        foreach (var route in routes)
            text.AppendLine($"| {route.Id} | {Point(route.From.Gate)} | {Point(route.To.Gate)} | {M(route.Length)} | "
                + $"{M(route.MinimumDepth(water))} | {M(BuoyBakePlacement.LongestNightGap(route, marks))} |");
        text.AppendLine();
        text.AppendLine("| Mark | Role | Anchor XZ | Mean depth | Least low-water depth | Checked radius | Route stations |");
        text.AppendLine("| --- | --- | --- | ---: | ---: | ---: | --- |");
        foreach (var item in marks)
        {
            var mark = item.Mark;
            string station = string.Join(", ", item.Stations.Select(x => $"{x.Route.Id} {M(x.Distance)}"));
            text.AppendLine($"| {mark.Label} | {item.Role} | {Point(mark.Anchor)} | {M(mark.Depth)} | "
                + $"{M(item.MinimumLowDepth)} | {M(item.Radius)} | {station} |");
        }
        return text.ToString();
    }

    private static string ChartPreview(VoyageChart chart, BuoyRoute[] routes, BakedBuoy[] marks)
    {
        var view = BuoyBakeWater.Enclose(chart.Shorelines.SelectMany(shore => shore)
            .Concat(routes.SelectMany(route => route.Track)).Concat(marks.Select(item => item.Mark.Anchor)).ToArray()).Grow(92f);
        var text = new StringBuilder();
        text.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"{F(view.Position.X)} {F(view.Position.Y)} "
            + $"{F(view.Size.X)} {F(view.Size.Y)}\" font-family=\"sans-serif\" font-size=\"15\">");
        text.AppendLine($"<rect x=\"{F(view.Position.X)}\" y=\"{F(view.Position.Y)}\" width=\"{F(view.Size.X)}\" height=\"{F(view.Size.Y)}\" fill=\"#162a3b\"/>");
        foreach (var shore in chart.Shorelines)
            text.AppendLine($"<polygon points=\"{Points(shore)}\" fill=\"#687b72\" stroke=\"#aeb9a4\" stroke-width=\"2\"/>");
        foreach (var route in routes) AppendRoute(text, route);
        foreach (var item in marks) AppendMark(text, item);
        foreach (var coast in chart.Coasts)
            AppendText(text, coast.Center + new Vector2(16, -24), VoyageBeacon.ForCoast(coast).Callsign, "#e3eadf");
        AppendText(text, view.Position + new Vector2(25, 30), "N ↑   X east · Z south", "#aeb9ca");
        AppendText(text, view.Position + new Vector2(25, 56), "Circle light · diamond whistle · ring mooring", "#aeb9ca");
        text.AppendLine("</svg>");
        return text.ToString();
    }

    private static void AppendRoute(StringBuilder text, BuoyRoute route)
    {
        string path = Points(route.Track);
        string color = "#" + route.Signal.Rgb;
        text.AppendLine($"<polyline points=\"{path}\" fill=\"none\" stroke=\"{color}\" stroke-opacity=\"0.3\" stroke-width=\"24\" stroke-linejoin=\"round\" stroke-linecap=\"round\"/>");
        text.AppendLine($"<polyline points=\"{path}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"2\"/>");
        foreach (var port in new[] { route.From, route.To })
            text.AppendLine($"<polyline points=\"{Points([port.Gate, port.Berth])}\" fill=\"none\" stroke=\"{color}\" stroke-width=\"2\" stroke-dasharray=\"5 5\"/>");
    }

    private static void AppendMark(StringBuilder text, BakedBuoy item)
    {
        var mark = item.Mark;
        string paint = $"#{mark.SignalColor.ToHtml(includeAlpha: false)}";
        string at = $"transform=\"translate({F(mark.Anchor.X)} {F(mark.Anchor.Y)})\"";
        if (mark.Kind == VoyageBuoyKind.WhistleSpar)
            text.AppendLine($"<path {at} d=\"M 0 -9 L 9 0 L 0 9 L -9 0 Z\" fill=\"{paint}\" stroke=\"#f6e5bd\" stroke-width=\"2\"/>");
        else if (mark.Kind == VoyageBuoyKind.MooringDrum)
            text.AppendLine($"<circle {at} r=\"{F(item.Radius)}\" fill=\"none\" stroke=\"{paint}\" stroke-width=\"4\"/>");
        else text.AppendLine($"<circle {at} r=\"7\" fill=\"{paint}\" stroke=\"#f6e5bd\" stroke-width=\"2\"/>");
        if (item.Hazard is Vector2 reference)
            text.AppendLine($"<polyline points=\"{Points([mark.Anchor, reference])}\" fill=\"none\" stroke=\"{paint}\" stroke-width=\"2\" stroke-dasharray=\"2 4\"/>");
        AppendText(text, mark.Anchor + new Vector2(13, -11), mark.Label, "#faede1");
    }

    private static void AppendText(StringBuilder text, Vector2 point, string label, string color) =>
        text.AppendLine($"<text x=\"{F(point.X)}\" y=\"{F(point.Y)}\" fill=\"{color}\">{System.Security.SecurityElement.Escape(label)}</text>");

    private static string Points(IEnumerable<Vector2> points) => string.Join(" ", points.Select(point => $"{F(point.X)},{F(point.Y)}"));
    private static string Point(Vector2 point) => $"({M(point.X)}, {M(point.Y)})";
    private static string F(float value) => value.ToString("G9", CultureInfo.InvariantCulture);
    private static string M(float value) => value.ToString("0.0", CultureInfo.InvariantCulture);
}
#endif
