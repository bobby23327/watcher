using Godot;
using System.IO;

[GlobalClass]
public partial class VoyageBuoyRoute : Resource
{
    [Export] public string Id { get; set; } = "";
    [Export] public string DestinationId { get; set; } = "";
    [Export] public Vector2[] Centerline { get; set; } = [];

    internal void Validate(Rect2 bounds)
    {
        if (!VoyageBuoyLayout.IsToken(Id) || Id == VoyageBuoyLayout.SharedRouteId
            || string.IsNullOrWhiteSpace(DestinationId) || Centerline is not { Length: > 1 })
            throw new InvalidDataException($"Invalid baked voyage route '{Id}' to '{DestinationId}'.");
        for (int i = 0; i < Centerline.Length; i++)
        {
            Vector2 point = Centerline[i];
            if (!point.IsFinite() || !bounds.HasPoint(point) || (i > 0 && point == Centerline[i - 1]))
                throw new InvalidDataException($"Invalid centerline point {i} on voyage route '{Id}'.");
        }
    }
}
