using Godot;
using System;
using System.Linq;

internal static class VoyageBuoyLegend
{
    private static readonly Color Ivory = new(0.88f, 0.81f, 0.66f);
    private static readonly Color Enamel = new(0.083f, 0.11f, 0.106f);

    internal static void AddTo(VoyageBuoys parent, VoyageChart chart)
    {
        var layout = chart.BuoyLayout;
        if (layout == null) return;
        var species = layout.Placements.Where(mark => mark.Kind == VoyageBuoyKind.BellLight)
            .DistinctBy(mark => mark.RouteId).OrderBy(mark => mark.RouteId, StringComparer.Ordinal).ToArray();
        var shore = chart.HomeBerth.Land;
        var outward = (chart.HomeBerth.Boat - shore) with { Y = 0f };
        outward = outward.Normalized();
        var board = new Node3D
        {
            Name = "RouteLegend",
            Position = shore - outward + Vector3.Up * 1.02f + outward.Cross(Vector3.Up) * 1.18f,
            Rotation = new(0, Mathf.Atan2(outward.X, outward.Z), 0)
        };
        parent.AddChild(board);
        float height = 0.34f + species.Length * 0.19f;
        AddPanel(board, height);
        var font = InkUiTheme.CreateWorldReadoutFont();
        AddText(board, "WATCH  航标", Ivory, height * 0.5f - 0.14f, 36, font);
        for (int index = 0; index < species.Length; index++) AddRoute(board, chart, species[index], height * 0.5f - 0.38f - index * 0.19f, font);
    }

    private static void AddPanel(Node3D board, float height)
    {
        var metal = new StandardMaterial3D { AlbedoColor = Enamel, Roughness = 0.71f, Metallic = 0.29f };
        board.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(1.63f, height, 0.065f) }, MaterialOverride = metal
        });
        var post = new BoxMesh { Size = new Vector3(0.095f, 1.28f, 0.096f) };
        for (int side = -1; side <= 1; side += 2)
            board.AddChild(new MeshInstance3D { Mesh = post, MaterialOverride = metal, Position = new Vector3(0.66f * side, -0.52f, -0.08f) });
    }

    private static void AddRoute(Node3D board, VoyageChart chart, VoyageBuoyPlacement mark, float y, Font font)
    {
        var record = chart.BuoyLayout.Routes.SingleOrDefault(route => route.Id == mark.RouteId);
        string route = record == null ? "共用航段" :
            VoyageBeacon.ForCoast(chart.Coasts.Single(coast => coast.Id == record.DestinationId)).Callsign;
        AddText(board, route + (mark.FlashCount == 2 ? "  ● ●" : "  ●"), mark.SignalColor.Lightened(0.44f), y, 32, font);
    }

    private static void AddText(Node3D board, string text, Color color, float y, int size, Font font)
    {
        board.AddChild(new Label3D
        {
            Text = text, Position = new(0f, y, 0.038f), Modulate = color, Font = font, FontSize = size,
            PixelSize = 0.0054f, OutlineSize = 0, Shaded = true, VisibilityRangeEnd = 24f
        });
    }
}
