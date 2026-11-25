using System;
using System.Collections.Generic;
using System.Numerics;

namespace Watcher.Domain.Routes;

public readonly record struct JunctionId
{
    public string Value { get; }

    public JunctionId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    public override string ToString() => Value;
}

public sealed class JunctionSurvey
{
    private readonly Dictionary<JunctionId, Vector3> _positions = new();
    public RailingClearance Clearance { get; }

    public JunctionSurvey(IEnumerable<KeyValuePair<JunctionId, Vector3>> positions,
        IEnumerable<ApproachBounds> approaches, float radius, float above, float below)
    {
        ArgumentNullException.ThrowIfNull(positions);
        foreach (var (id, position) in positions)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
            ValidatePoint(position);
            _positions.Add(id, position);
        }
        Clearance = new RailingClearance(_positions.Values, approaches, radius, above, below);
    }

    public Vector3 Locate(JunctionId id) => _positions.TryGetValue(id, out var point) ? point :
        throw new KeyNotFoundException($"The station survey contains no junction '{id}'.");

    internal static void ValidatePoint(Vector3 point)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z))
            throw new ArgumentOutOfRangeException(nameof(point), point, "A survey position must be finite.");
    }
}
