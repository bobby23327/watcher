using Godot;
using System.Collections.Generic;
using System.Threading.Tasks;

internal sealed class VoyageIslandContacts
{
    private const float TideStepMeters = 0.25f;
    private readonly record struct Island(VoyageCoastDefinition Coast, VoyageWaterline Waterline);
    private readonly record struct Request(VoyageWaterline Waterline, float Elevation);
    internal sealed record Survey(VoyageWaterline Waterline, float Elevation, WaterlineContact[] Contacts);

    private readonly VoyageStreaming _stream;
    private readonly Island[] _islands;
    private Task<Survey> _pending;
    private Survey _published;

    internal VoyageIslandContacts(VoyageChart chart, VoyageStreaming stream)
    {
        _stream = stream;
        var islands = new List<Island>();
        foreach (var coast in chart.Coasts)
            if (coast.Id != chart.HomeBerth.Id) islands.Add(new(coast, new VoyageWaterline(coast)));
        _islands = islands.ToArray();
        Shores = islands.ConvertAll(static island => island.Waterline).ToArray();
    }

    internal VoyageWaterline[] Shores { get; }

    internal Survey ForObserver(Vector2 chart, float elevation, float range)
    {
        PublishCompleted();
        var waterline = ClosestShore(chart, range);
        if (waterline == null) return null;
        float level = Mathf.Snapped(elevation, TideStepMeters);
        if (_pending == null && (_published?.Waterline != waterline || _published.Elevation != level))
            RequestSurvey(new(waterline, level));
        return _published?.Waterline == waterline ? _published : null;
    }

    private void PublishCompleted()
    {
        if (_pending?.IsCompleted != true) return;
        _published = _pending.GetAwaiter().GetResult();
        _pending = null;
    }

    private void RequestSurvey(Request request)
    {
        var section = request.Waterline.Section;
        _pending = Task.Run(() =>
        {
            var contacts = new List<WaterlineContact>();
            section.CollectContacts(request.Elevation, contacts);
            return new Survey(request.Waterline, request.Elevation, contacts.ToArray());
        });
    }

    private VoyageWaterline ClosestShore(Vector2 chart, float range)
    {
        float closestSquared = range * range;
        VoyageWaterline closest = null;
        foreach (var (coast, waterline) in _islands)
        {
            var bounds = waterline.ChartBounds;
            if (chart.DistanceSquaredTo(chart.Clamp(bounds.Position, bounds.End)) >= closestSquared ||
                !_stream.IsWaterlineVisible(coast)) continue;
            Vector2 local = waterline.ToLocal(chart);
            float distance = Mathf.Min(ContourDistance(local, coast.Shoreline), ContourDistance(local, coast.SecondaryShoreline));
            if (distance >= closestSquared) continue;
            closestSquared = distance;
            closest = waterline;
        }
        return closest;
    }

    private static float ContourDistance(Vector2 point, Vector2[] polygon)
    {
        if (polygon.Length == 0) return float.PositiveInfinity;
        float closest = float.PositiveInfinity;
        Vector2 previous = polygon[^1];
        foreach (Vector2 next in polygon)
        {
            var edge = next - previous;
            float length = edge.LengthSquared();
            float t = length > 0f ? Mathf.Clamp((point - previous).Dot(edge) / length, 0f, 1f) : 0f;
            closest = Mathf.Min(closest, point.DistanceSquaredTo(previous + t * edge));
            previous = next;
        }
        return closest;
    }

    internal void Release()
    {
        _pending?.ContinueWith(static task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        _pending = null;
        _published = null;
    }
}
