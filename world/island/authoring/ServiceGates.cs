using Godot;
using System.Collections.Generic;
using System.Linq;
using Watcher.Domain.Routes;
using Point = System.Numerics.Vector3;

[Tool, GlobalClass]
public partial class ServiceGates : Resource
{
    [Export] public Godot.Collections.Dictionary<StringName, Vector3> Junctions { get; set; } = new();
    [Export] public Godot.Collections.Array<Aabb> Approaches { get; set; } = new();
    [Export] public float GateRadius { get; set; } = 1.26f;
    [Export] public float ClearanceAbove { get; set; } = 1.6f;
    [Export] public float ClearanceBelow { get; set; } = 0.6f;

    internal JunctionSurvey Compile() => new(Junctions.Select(entry =>
        new KeyValuePair<JunctionId, Point>(new JunctionId(entry.Key.ToString()), PointAt(entry.Value))),
        Approaches.Select(box => new ApproachBounds(new(box.Position.X, box.Position.Z),
            new(box.End.X, box.End.Z), box.Position.Y)), GateRadius, ClearanceAbove, ClearanceBelow);

    internal static Point PointAt(Vector3 value) => new(value.X, value.Y, value.Z);
}
