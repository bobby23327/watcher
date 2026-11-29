using Godot;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private static readonly StringName ContactHistoryUniform = "offshore_contact_history";
    // The hull axis passes through one texel centre on both the 0.25 m and 1.25 m charts.
    private static Vector2 BuoyChart => Probe + new Vector2(1.125f, 8.125f);

    private void PlaceWarningBuoy()
    {
        var buoy = GD.Load<PackedScene>("res://world/harbour/warning_buoy.tscn").Instantiate<Buoy>();
        buoy.Position = new Vector3(BuoyChart.X, 0f, BuoyChart.Y);
        _station.AddChild(buoy);
        buoy.BindHeightSampler(_sea.SampleRenderedHeight);
    }

    private void CheckBuoyFilm()
    {
        var film = ReadContact(BuoyChart);
        Require(film.X > 0.08f && film.Y > 0.04f, $"Missing live warning buoy contact on one of the charts: {film}.");
        WriteJson("buoy-film", new { chart = Pair(BuoyChart), near_far = Pair(film) });
    }

    private async Task CheckRetainedVolume()
    {
        var owner = _sea.GetNode<OffshoreFoam>("OffshoreFoam");
        var point = new Vector2(CurrentNearDomain.X, CurrentNearDomain.Y);
        var dryPoint = point + Vector2.Right * 12f;
        var body = ContactBody(point, 0);
        var suspended = ContactBody(dryPoint, 25);
        await Advance(40);
        var occupied = ReadContact(point);
        var above = ReadContact(dryPoint);
        Require(occupied.X > 0.18f && occupied.Y > 0.18f && above.Length() < 0.003f,
            $"Both levels must foam only at the intersecting body. Immersed {occupied}, suspended {above}.");
        body.Position += new Vector3(0, 0, 9f);
        body.ResetPhysicsInterpolation();
        await Advance(6);
        var retained = ReadContact(point);
        Require(retained.X > 0.05f && retained.Y > 0.05f, $"The departing volume left no residual film: {retained}.");
        await CheckContactSwitch(owner, point, point + Vector2.Down * 9f);
        WriteJson("contact-film", new { near_far_at_contact = Pair(occupied), near_far_suspended = Pair(above),
            near_far_after_departure = Pair(retained) });
        body.Free();
        suspended.Free();
    }

    private async Task CheckContactSwitch(OffshoreFoam owner, Vector2 oldPoint, Vector2 newPoint)
    {
        owner.ConfigureLevels(OffshoreFoamCoverage.Both, false);
        await Advance(12);
        Require(!_water.GetShaderParameter("offshore_contact_active").AsBool() &&
            _water.GetShaderParameter(ContactHistoryUniform).As<Texture2D>() == null && CurrentDomain.W > 0f && CurrentNearDomain.W > 0f,
            "Disabling contact film must leave both active breaking-wave levels and release the contact field.");
        owner.ConfigureLevels(OffshoreFoamCoverage.Both, true);
        await Advance(12);
        var current = ReadContact(newPoint);
        Require(ReadContact(oldPoint).Length() < 0.008f && current.X > 0.08f && current.Y > 0.08f,
            $"Contact restart must repopulate only the current body: {current}.");
    }

    private MeshInstance3D ContactBody(Vector2 chart, float height, float thickness = 16f)
    {
        var body = new MeshInstance3D { Position = new(chart.X, height, chart.Y), Mesh = new BoxMesh { Size = new(6, thickness, 6) } };
        _station.AddChild(body);
        body.AddChild(new WaterContactVolume { Geometry = body });
        body.ResetPhysicsInterpolation();
        return body;
    }

    private Vector2 ReadContact(Vector2 point)
    {
        Require(_water.GetShaderParameter("offshore_contact_active").AsBool(), "The visible displacement body did not publish a history.");
        using var map = _water.GetShaderParameter(ContactHistoryUniform).As<Texture2D>().GetImage();
        return new(map.GetPixelv(ChartTexel(point, CurrentNearDomain, map.GetSize())).R,
            map.GetPixelv(ChartTexel(point, CurrentDomain, map.GetSize())).G);
    }

    private static Vector2I ChartTexel(Vector2 point, Vector4 domain, Vector2I size)
    {
        var uv = (point - new Vector2(domain.X, domain.Y)) * domain.Z + Vector2.One * 0.5f;
        return (Vector2I)(uv * size).Floor();
    }

    private static float[] Pair(Vector2 value) => [value.X, value.Y];
}
